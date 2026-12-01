using System.Globalization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using TravelPlanner.Api.Agents;
using TravelPlanner.Api.Planning;
using TravelPlanner.Api.Tests.Fakes;
using TravelPlanner.Api.Tools;

namespace TravelPlanner.Api.Tests.Agents;

public class PlanningTeamTests
{
    private const string ResearchKey = "research agent";
    private const string LogisticsKey = "logistics agent";
    private const string WriterKey = "itinerary writer";
    private const string ReviewerKey = "reviewer in";

    private const string WikiAmberFort = """{"query":{"pages":[{"title":"Amber Fort","description":"Hilltop fort in Jaipur"}]}}""";

    private const string Research = """
        {"places":[{"name":"Amber Fort","note":"Hilltop fort"}],"guideNotes":[],"weather":["Day 1 (2026-11-20): Clear sky, 29/19°C, 0% rain"]}
        """;

    // The planning tests' fake HTTP has no Overpass route, so the hotel tool falls back to its deterministic demo hotels.
    private static readonly HotelOption Hotel = TestTools.Hotels(new FakeHttpMessageHandler())
        .SearchHotels("Jaipur", "INR").GetAwaiter().GetResult().Hotels[0];

    private static readonly string HotelPrice = Hotel.PricePerNight.ToString("0", CultureInfo.InvariantCulture);

    private static readonly string Logistics = LogisticsWithPrice(HotelPrice);

    private static readonly string Draft = DraftWithStayCost(HotelPrice);

    private const string Approved = """{"approved":true,"issues":[]}""";

    private static readonly PlanRequest Request = new("Jaipur", Days: 1, Travellers: 2, Budget: 20000, StartDate: new DateOnly(2026, 11, 20));

    private static string LogisticsWithPrice(string price) => $$"""
        {"hotel":{"name":"{{Hotel.Name}}","area":"{{Hotel.Area}}","pricePerNight":{{price}},"reason":"Heritage"},"flights":[]}
        """;

    private static string DraftWithStayCost(string cost) => $$"""
        {"summary":"A day in Jaipur.","tips":["Carry water"],"usedMemories":[],"days":[
          {"day":1,"title":"Forts","weather":"Clear sky, 29/19°C, 0% rain","activities":[
            {"time":"09:00","name":"Amber Fort","description":"Explore the fort.","category":"sightseeing","estimatedCost":1000},
            {"time":"13:00","name":"Lunch","description":"Thali.","category":"food","estimatedCost":800},
            {"time":"20:00","name":"{{Hotel.Name}}","description":"Stay.","category":"stay","estimatedCost":{{cost}}}
          ]}
        ]}
        """;

    // Specialists call their tools first, so the grounding guardrail can check their briefs against real results.
    private static ChatResponse[] ResearchTurns(string brief = Research) =>
    [
        ScriptedChatClient.ToolCall("FindAttractions", new() { ["place"] = "Jaipur" }),
        Text(brief),
    ];

    private static ChatResponse[] LogisticsTurns(string? brief = null) =>
    [
        ScriptedChatClient.ToolCall("SearchHotels", new() { ["place"] = "Jaipur", ["currency"] = "INR" }),
        Text(brief ?? Logistics),
    ];

    private static PlanningTeam Team(AgentScriptedChatClient model)
    {
        var http = new FakeHttpMessageHandler()
            .Respond("/v1/search", TestTools.JaipurGeocoding)
            .Respond("/v1/forecast", TestTools.TwoDayForecast)
            .Respond("/w/api.php", WikiAmberFort);
        var knowledge = new TestKnowledge();
        return new PlanningTeam(new FunctionInvokingChatClient(model), TestTools.All(http, knowledge), knowledge.Citations,
            knowledge.Queue, TestTools.Clock(), NullLogger<PlanningTeam>.Instance);
    }

    private static ChatResponse Text(string json) => ScriptedChatClient.Text(json);

    // Progress<T> posts to a thread pool; this records synchronously so assertions see every report.
    private sealed class RecordingProgress : IProgress<PlanProgress>
    {
        private readonly Lock gate = new();

        public List<PlanProgress> Reports { get; } = [];

        public void Report(PlanProgress value)
        {
            lock (gate)
            {
                Reports.Add(value);
            }
        }
    }

    [Fact]
    public async Task Specialists_hand_briefs_to_the_writer_and_the_reviewer_approves()
    {
        var model = new AgentScriptedChatClient()
            .Route(ResearchKey,
                ScriptedChatClient.ToolCall("FindAttractions", new() { ["place"] = "Jaipur" }),
                ScriptedChatClient.ToolCall("GetWeatherForecast", new() { ["place"] = "Jaipur", ["startDate"] = "2026-11-20", ["days"] = 1 }),
                Text(Research))
            .Route(LogisticsKey, LogisticsTurns())
            .Route(WriterKey, Text(Draft))
            .Route(ReviewerKey, Text(Approved));

        var progress = new RecordingProgress();
        var itinerary = await Team(model).CreatePlanAsync(Request, ["Is vegetarian"], progress, CancellationToken.None);

        // Specialists run in parallel, so only check what each agent reported, in order.
        foreach (var agent in new[] { "Researcher", "Logistics", "Writer", "Reviewer" })
        {
            Assert.Equal(["started", "done"], progress.Reports.Where(p => p.Agent == agent).Select(p => p.Status));
        }

        Assert.Equal("Approved", progress.Reports[^1].Summary);

        Assert.Equal(["Researcher", "Logistics", "Writer", "Reviewer"], itinerary.AgentSteps.Select(s => s.Agent));
        Assert.Equal(["FindAttractions", "GetWeatherForecast", "SearchHotels"], itinerary.ToolCalls.Select(c => c.Name));
        Assert.Equal("Clear sky, 29/19°C, 0% rain", itinerary.Days[0].Weather);

        // Each agent only gets its own tools; writer and reviewer get none.
        Assert.Equal(["FindAttractions", "GetWeatherForecast"], model.CallsTo(ResearchKey)[0].Options!.Tools!.Select(t => t.Name));
        Assert.Equal(["SearchHotels"], model.CallsTo(LogisticsKey)[0].Options!.Tools!.Select(t => t.Name));
        Assert.Null(model.CallsTo(WriterKey)[0].Options!.Tools);

        // The writer receives both briefs, the remembered facts and the budget calculated in code.
        var writerInput = model.CallsTo(WriterKey)[0].Messages[^1].Text;
        Assert.Contains("Amber Fort", writerInput);
        Assert.Contains(Hotel.Name, writerInput);
        Assert.Contains("1. Is vegetarian", writerInput);
        Assert.Contains($"Left for activities, food and local transport: {20000 - Hotel.PricePerNight:0} INR", writerInput);
    }

    [Fact]
    public async Task Grounding_guardrail_corrects_prices_and_drops_what_the_tools_never_returned()
    {
        var inventedPlace = Research.Replace("[{\"name\":\"Amber Fort\"", "[{\"name\":\"Sky Palace\",\"note\":\"x\"},{\"name\":\"Amber Fort\"");
        var model = new AgentScriptedChatClient()
            .Route(ResearchKey, ResearchTurns(inventedPlace))
            .Route(LogisticsKey, LogisticsTurns(LogisticsWithPrice("1")))
            .Route(WriterKey, Text(Draft))
            .Route(ReviewerKey, Text(Approved));

        var itinerary = await Team(model).CreatePlanAsync(Request, [], null, CancellationToken.None);

        var writerInput = model.CallsTo(WriterKey)[0].Messages[^1].Text;
        Assert.DoesNotContain("Sky Palace", writerInput);
        Assert.Contains($"costing exactly {HotelPrice} each", writerInput);
        Assert.Contains("guardrail: dropped 1 place(s)", itinerary.AgentSteps[0].Summary);
        Assert.Contains($"guardrail: corrected {Hotel.Name} price 1 -> {HotelPrice}", itinerary.AgentSteps[1].Summary);
    }

    [Fact]
    public async Task Grounding_guardrail_drops_a_hotel_the_tool_never_returned()
    {
        var model = new AgentScriptedChatClient()
            .Route(ResearchKey, ResearchTurns())
            .Route(LogisticsKey, LogisticsTurns(Logistics.Replace(Hotel.Name, "Imaginary Palace")))
            .Route(WriterKey, Text(Draft))
            .Route(ReviewerKey, Text(Approved));

        await Team(model).CreatePlanAsync(Request, [], null, CancellationToken.None);

        Assert.Contains("no hotel was chosen", model.CallsTo(WriterKey)[0].Messages[^1].Text);
    }

    [Fact]
    public async Task Reviewer_feedback_triggers_one_revision()
    {
        var model = new AgentScriptedChatClient()
            .Route(ResearchKey, ResearchTurns())
            .Route(LogisticsKey, LogisticsTurns())
            .Route(WriterKey, Text(Draft), Text(Draft.Replace("Thali.", "Vegetarian thali.")))
            .Route(ReviewerKey, Text("""{"approved":false,"issues":["Make lunch vegetarian"]}"""));

        var itinerary = await Team(model).CreatePlanAsync(Request, [], null, CancellationToken.None);

        Assert.Contains("- Make lunch vegetarian", model.CallsTo(WriterKey)[1].Messages[^1].Text);
        Assert.Single(model.CallsTo(ReviewerKey));
        Assert.Equal("Vegetarian thali.", itinerary.Days[0].Activities[1].Description);
        Assert.Equal(["Researcher", "Logistics", "Writer", "Reviewer", "Writer"], itinerary.AgentSteps.Select(s => s.Agent));
        Assert.Contains(itinerary.Warnings!, w => w.Contains("may remain unresolved") && w.Contains("Make lunch vegetarian"));
        Assert.DoesNotContain("issue(s) fixed", itinerary.AgentSteps.Last().Summary);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Budget_warnings_reflect_the_final_plan_after_reviewer_feedback(bool reduced)
    {
        var sightseeingCost = (24800m - Hotel.PricePerNight - 800m).ToString("0", CultureInfo.InvariantCulture);
        var overBudgetDraft = Draft.Replace("\"estimatedCost\":1000", $"\"estimatedCost\":{sightseeingCost}");
        var model = new AgentScriptedChatClient()
            .Route(ResearchKey, ResearchTurns())
            .Route(LogisticsKey, LogisticsTurns())
            .Route(WriterKey, Text(overBudgetDraft), Text(reduced ? Draft : overBudgetDraft))
            .Route(ReviewerKey, Text("""{"approved":false,"issues":["Reduce the total cost to fit within the 20000 INR budget"]}"""));
        var progress = new RecordingProgress();

        var itinerary = await Team(model).CreatePlanAsync(Request, [], progress, CancellationToken.None);

        Assert.Equal(reduced, itinerary.IsWithinBudget);
        Assert.Single(model.CallsTo(ReviewerKey));
        Assert.Contains(itinerary.Warnings!, w => w.Contains("Reviewer feedback has not been re-verified"));
        if (reduced)
        {
            Assert.DoesNotContain(itinerary.Warnings!, w => w.Contains("over budget"));
        }
        else
        {
            Assert.Equal(24800m, itinerary.TotalEstimatedCost);
            Assert.Contains(itinerary.Warnings!, w => w.Contains("over budget by 4800.00 INR"));
        }
        Assert.DoesNotContain(progress.Reports, p => p.Summary?.Contains("issue(s) fixed") == true);
    }

    [Fact]
    public async Task Code_checks_run_before_the_reviewer()
    {
        var outOfOrder = Draft.Replace("\"09:00\"", "\"15:00\"");
        var model = new AgentScriptedChatClient()
            .Route(ResearchKey, ResearchTurns())
            .Route(LogisticsKey, LogisticsTurns())
            .Route(WriterKey, Text(outOfOrder), Text(Draft))
            .Route(ReviewerKey, Text(Approved));

        await Team(model).CreatePlanAsync(Request, [], null, CancellationToken.None);

        Assert.Contains("chronological", model.CallsTo(WriterKey)[1].Messages[^1].Text);
        Assert.DoesNotContain("15:00", model.CallsTo(ReviewerKey).Single().Messages[^1].Text);
    }

    [Fact]
    public async Task Keeps_the_reviewed_valid_draft_when_the_revision_breaks_it()
    {
        var model = new AgentScriptedChatClient()
            .Route(ResearchKey, ResearchTurns())
            .Route(LogisticsKey, LogisticsTurns())
            .Route(WriterKey, Text(Draft), Text("not json"))
            .Route(ReviewerKey, Text("""{"approved":false,"issues":["Add more detail"]}"""));

        var itinerary = await Team(model).CreatePlanAsync(Request, [], null, CancellationToken.None);

        Assert.Equal("Amber Fort", itinerary.Days[0].Activities[0].Name);
        Assert.Contains(itinerary.Warnings!, w => w.Contains("showing the previous valid draft"));
        Assert.Contains(itinerary.Warnings!, w => w.Contains("may remain unresolved") && w.Contains("Add more detail"));
    }

    [Fact]
    public async Task A_failed_specialist_does_not_stop_the_plan()
    {
        var model = new AgentScriptedChatClient()
            .Route(ResearchKey, ResearchTurns())
            .Fail(LogisticsKey)
            .Route(WriterKey, Text(Draft))
            .Route(ReviewerKey, Text(Approved));

        var itinerary = await Team(model).CreatePlanAsync(Request, [], null, CancellationToken.None);

        Assert.StartsWith("Failed", itinerary.AgentSteps.Single(s => s.Agent == "Logistics").Summary);
        Assert.Contains("no hotel was chosen", model.CallsTo(WriterKey)[0].Messages[^1].Text);
    }

    [Fact]
    public void Budget_plan_counts_rooms_nights_and_flights_for_all_travellers()
    {
        var logistics = new LogisticsBrief(
            new HotelChoice("Haveli Inn", "Old City", 3000, "Heritage"),
            [new FlightChoice("outbound", "2026-11-20", "6E 123", "08:00", "10:00", 4000),
             new FlightChoice("return", "2026-11-22", "6E 456", "18:00", "20:00", 4500)]);

        var input = PlanningTeam.BuildWriterInput("", Request with { Days = 3, Travellers = 3, Budget = 60000 }, null, logistics);

        // 3 travellers -> 2 rooms; 3 days -> 2 nights: 2 x 6000 = 12000. Flights: (4000 + 4500) x 3 = 25500.
        Assert.Contains("evening of days 1-2, costing exactly 6000 each (2 room(s))", input);
        Assert.Contains("on day 3, costing exactly 13500", input);
        Assert.Contains("Left for activities, food and local transport: 22500 INR", input);
    }

    [Fact]
    public async Task Rejects_a_revision_that_cuts_a_fixed_hotel_price()
    {
        var model = new AgentScriptedChatClient()
            .Route(ResearchKey, ResearchTurns())
            .Route(LogisticsKey, LogisticsTurns())
            .Route(WriterKey, Text(DraftWithStayCost("1")), Text(Draft))
            .Route(ReviewerKey, Text(Approved));

        var itinerary = await Team(model).CreatePlanAsync(Request, [], null, CancellationToken.None);

        Assert.Contains($"'{Hotel.Name}' stay must cost exactly {HotelPrice}", model.CallsTo(WriterKey)[1].Messages[^1].Text);
        Assert.Equal(Hotel.PricePerNight, itinerary.Days[0].Activities[2].EstimatedCost);
    }

    [Fact]
    public void Logistics_agent_gets_a_hotel_price_cap_calculated_in_code()
    {
        var instructions = PlanningTeam.BuildLogisticsInstructions(Request with { Days = 3, Travellers = 3, Budget = 60000 });

        // 60000 x 40% over 2 nights and 2 rooms.
        Assert.Contains("6000 per room per night", instructions);
    }
}
