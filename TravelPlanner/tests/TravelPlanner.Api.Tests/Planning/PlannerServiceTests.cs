using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using TravelPlanner.Api.Planning;
using TravelPlanner.Api.Tests.Fakes;

namespace TravelPlanner.Api.Tests.Planning;

public class PlannerServiceTests
{
    private const string OneDayDraft = """
        {"summary":"A day in Jaipur.","tips":["Carry water"],"days":[
          {"day":1,"title":"Forts","weather":"Clear sky, 29/19°C, 0% rain","activities":[
            {"time":"09:00","name":"Amber Fort","description":"Explore the fort.","category":"sightseeing","estimatedCost":1000},
            {"time":"13:00","name":"Lunch","description":"Rajasthani thali.","category":"food","estimatedCost":800}
          ]}
        ]}
        """;

    private static readonly PlanRequest Request = new("Jaipur", Days: 1, Travellers: 2, Budget: 5000, StartDate: new DateOnly(2026, 11, 20));

    private static (PlannerService Planner, ScriptedChatClient Model, FakeHttpMessageHandler Http) Create(params ChatResponse[] script) =>
        Create(new TestKnowledge(), script);

    private static (PlannerService Planner, ScriptedChatClient Model, FakeHttpMessageHandler Http) Create(
        TestKnowledge knowledge,
        params ChatResponse[] script)
    {
        var http = new FakeHttpMessageHandler()
            .Respond("/v1/search", TestTools.JaipurGeocoding)
            .Respond("/v1/forecast", TestTools.TwoDayForecast);

        var model = new ScriptedChatClient(script);
        // Same pipeline as production: the function-invoking client runs the tool loop around the model.
        var chatClient = new FunctionInvokingChatClient(model);
        var planner = new PlannerService(chatClient, TestTools.All(http, knowledge), knowledge.Citations, knowledge.Queue,
            TestTools.Clock(), NullLogger<PlannerService>.Instance);

        return (planner, model, http);
    }

    [Fact]
    public async Task Runs_the_tool_the_model_asks_for_and_sends_back_the_result()
    {
        var (planner, model, http) = Create(
            ScriptedChatClient.ToolCall("GetWeatherForecast", new() { ["place"] = "Jaipur", ["startDate"] = "2026-11-20", ["days"] = 1 }),
            ScriptedChatClient.Text(OneDayDraft));

        var itinerary = await planner.CreatePlanAsync(Request, [], CancellationToken.None);

        Assert.Contains(http.Requests, u => u.AbsolutePath.StartsWith("/v1/forecast"));
        Assert.Contains(model.Calls[1].SelectMany(m => m.Contents), c => c is FunctionResultContent);
        Assert.Equal("GetWeatherForecast", Assert.Single(itinerary.ToolCalls).Name);
        Assert.Equal("Clear sky, 29/19°C, 0% rain", itinerary.Days[0].Weather);
    }

    [Fact]
    public async Task Calculates_totals_in_code()
    {
        var (planner, _, _) = Create(ScriptedChatClient.Text(OneDayDraft));

        var itinerary = await planner.CreatePlanAsync(Request, [], CancellationToken.None);

        Assert.Equal(1800m, itinerary.TotalEstimatedCost);
        Assert.True(itinerary.IsWithinBudget);
    }

    [Fact]
    public async Task Asks_the_model_to_fix_an_invalid_itinerary()
    {
        var outOfOrder = OneDayDraft.Replace("\"09:00\"", "\"15:00\"");
        var (planner, model, _) = Create(ScriptedChatClient.Text(outOfOrder), ScriptedChatClient.Text(OneDayDraft));

        var itinerary = await planner.CreatePlanAsync(Request, [], CancellationToken.None);

        Assert.Equal(2, model.Calls.Count);
        Assert.Contains("chronological", model.Calls[1].Last().Text);
        Assert.Equal("09:00", itinerary.Days[0].Activities[0].Time);
    }

    [Fact]
    public async Task Retry_blocks_tool_calls_so_tools_are_not_fetched_again()
    {
        var outOfOrder = OneDayDraft.Replace("\"09:00\"", "\"15:00\"");
        var (planner, model, _) = Create(ScriptedChatClient.Text(outOfOrder), ScriptedChatClient.Text(OneDayDraft));

        await planner.CreatePlanAsync(Request, [], CancellationToken.None);

        Assert.NotEqual(ChatToolMode.None, model.Options[0]!.ToolMode);
        Assert.Equal(ChatToolMode.None, model.Options[1]!.ToolMode);
    }

    [Fact]
    public async Task Without_start_date_weather_tool_is_not_offered_and_weather_is_not_trusted()
    {
        var (planner, model, _) = Create(ScriptedChatClient.Text(OneDayDraft));

        var itinerary = await planner.CreatePlanAsync(Request with { StartDate = null }, [], CancellationToken.None);

        Assert.Equal(["FindAttractions", "SearchHotels"], OfferedTools(model));
        Assert.Equal("Not available", itinerary.Days[0].Weather);
    }

    [Fact]
    public async Task Start_date_beyond_forecast_range_does_not_offer_weather_tool()
    {
        var (planner, model, _) = Create(ScriptedChatClient.Text(OneDayDraft));

        await planner.CreatePlanAsync(Request with { StartDate = new DateOnly(2026, 12, 30) }, [], CancellationToken.None);

        Assert.DoesNotContain("GetWeatherForecast", OfferedTools(model));
    }

    [Fact]
    public async Task Offers_weather_and_flights_only_when_the_request_needs_them_and_never_currency()
    {
        var (planner, model, _) = Create(ScriptedChatClient.Text(OneDayDraft));

        await planner.CreatePlanAsync(Request with { Origin = "Pune", Currency = "USD" }, [], CancellationToken.None);

        Assert.Equal(["FindAttractions", "SearchHotels", "GetWeatherForecast", "SearchFlights"], OfferedTools(model));
    }

    private static string[] OfferedTools(ScriptedChatClient model) =>
        [.. model.Options[0]!.Tools!.Select(t => t.Name)];

    [Fact]
    public async Task Offers_guide_search_only_when_the_destination_has_a_guide()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync();

        var (jaipurPlanner, jaipurModel, _) = Create(knowledge, ScriptedChatClient.Text(OneDayDraft));
        await jaipurPlanner.CreatePlanAsync(Request, [], CancellationToken.None);
        var (goaPlanner, goaModel, _) = Create(knowledge, ScriptedChatClient.Text(OneDayDraft));
        await goaPlanner.CreatePlanAsync(Request with { Destination = "Goa" }, [], CancellationToken.None);

        Assert.Contains("SearchTravelGuides", OfferedTools(jaipurModel));
        Assert.DoesNotContain("SearchTravelGuides", OfferedTools(goaModel));
    }

    [Fact]
    public async Task Missing_guide_is_queued_for_background_ingestion_without_blocking_the_plan()
    {
        var knowledge = new TestKnowledge();
        var (planner, _, _) = Create(knowledge, ScriptedChatClient.Text(OneDayDraft));

        await planner.CreatePlanAsync(Request with { Destination = "Udaipur" }, [], CancellationToken.None);

        Assert.False(knowledge.Queue.TryEnqueueOnDemand("udaipur"), "Udaipur should already be queued.");
    }

    [Fact]
    public async Task Returns_only_verified_sources_and_strips_invented_citations()
    {
        var knowledge = new TestKnowledge();
        await knowledge.IngestAsync();
        var realId = (await knowledge.Search.SearchTravelGuides("Jaipur", "gem scam touts")).Snippets[0].SourceId;
        var draft = OneDayDraft.Replace(
            "\"tips\":[\"Carry water\"]",
            $"\"tips\":[\"Avoid gem touts [{realId}]\",\"Metro is free on Sundays [jaipur-ffffffffff]\"]");
        var (planner, _, _) = Create(knowledge, ScriptedChatClient.Text(draft));

        var itinerary = await planner.CreatePlanAsync(Request, [], CancellationToken.None);

        var source = Assert.Single(itinerary.Sources);
        Assert.Equal((realId, "Stay safe > The gem scam"), (source.Id, source.Section));
        Assert.Equal([$"Avoid gem touts [{realId}]", "Metro is free on Sundays"], itinerary.Tips);
    }

    [Fact]
    public async Task Sends_remembered_facts_and_reports_only_the_valid_ones_the_model_used()
    {
        var draft = OneDayDraft.Replace("\"tips\":", "\"usedMemories\":[2,2,7,0],\"tips\":");
        var (planner, model, _) = Create(ScriptedChatClient.Text(draft));

        var itinerary = await planner.CreatePlanAsync(Request, ["Lives in Pune", "Is vegetarian"], CancellationToken.None);

        var prompt = model.Calls[0][1].Text;
        Assert.Contains("1. Lives in Pune", prompt);
        Assert.Contains("2. Is vegetarian", prompt);
        Assert.Equal(["Is vegetarian"], itinerary.PersonalizedWith);
    }

    [Fact]
    public async Task Without_remembered_facts_the_prompt_has_no_memory_section()
    {
        var (planner, model, _) = Create(ScriptedChatClient.Text(OneDayDraft));

        var itinerary = await planner.CreatePlanAsync(Request, [], CancellationToken.None);

        Assert.DoesNotContain("Remembered", model.Calls[0][1].Text);
        Assert.Empty(itinerary.PersonalizedWith);
    }
}
