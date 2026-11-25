using System.Diagnostics;
using Microsoft.Extensions.AI;
using TravelPlanner.Api.Observability;
using TravelPlanner.Api.Tests.Fakes;

namespace TravelPlanner.Api.Tests.Observability;

public class TelemetryTests
{
    private static readonly ModelPrice Price = new() { InputPerMillionTokens = 0.10m, OutputPerMillionTokens = 0.40m };

    [Fact]
    public async Task Usage_from_every_call_in_the_scope_is_added_up_including_parallel_branches()
    {
        var usage = LlmUsageScope.Start();
        var client = new UsageTrackingChatClient(new ScriptedChatClient(WithUsage(1000, 200), WithUsage(3000, 800)), "m", Price);

        // Two branches running in parallel, like the researcher and logistics agents.
        await Task.WhenAll(
            Task.Run(() => client.GetResponseAsync("a")),
            Task.Run(() => client.GetResponseAsync("b")));

        // (4000 x 0.10 + 1000 x 0.40) / 1M = 0.0008
        Assert.Equal(new PlanUsage(2, 4000, 1000, 0.0008m), usage.Snapshot());
    }

    [Fact]
    public async Task Streaming_usage_is_read_from_the_final_usage_content()
    {
        var usage = LlmUsageScope.Start();
        var client = new UsageTrackingChatClient(new StreamingClient(), "m", Price);

        await foreach (var _ in client.GetStreamingResponseAsync("hi"))
        {
        }

        Assert.Equal(new PlanUsage(1, 500, 100, 0.00009m), usage.Snapshot());
    }

    [Fact]
    public async Task Unknown_model_prices_count_tokens_without_cost()
    {
        var usage = LlmUsageScope.Start();

        await new UsageTrackingChatClient(new ScriptedChatClient(WithUsage(10, 5)), "m", price: null).GetResponseAsync("a");

        Assert.Equal(new PlanUsage(1, 10, 5, 0m), usage.Snapshot());
    }

    [Fact]
    public void Agent_spans_follow_the_GenAI_conventions_and_nest_under_the_current_span()
    {
        using var test = new ActivitySource("test");
        var recorded = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is Telemetry.Name or "test",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = recorded.Add,
        };
        ActivitySource.AddActivityListener(listener);

        using (var root = test.StartActivity("request"))
        using (Telemetry.StartAgent("Researcher"))
        {
            Telemetry.RecordGuardrail("grounding", "Researcher");
        }

        var span = Assert.Single(recorded, a => a.Source.Name == Telemetry.Name);
        Assert.Equal("invoke_agent Researcher", span.DisplayName);
        Assert.Equal("invoke_agent", span.GetTagItem("gen_ai.operation.name"));
        Assert.Equal("Researcher", span.GetTagItem("gen_ai.agent.name"));
        Assert.Equal("request", span.Parent?.DisplayName);
        Assert.Equal("guardrail", Assert.Single(span.Events).Name);
    }

    private static ChatResponse WithUsage(long input, long output) =>
        new(new ChatMessage(ChatRole.Assistant, "ok")) { Usage = new UsageDetails { InputTokenCount = input, OutputTokenCount = output } };

    private sealed class StreamingClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Hel");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "lo");
            yield return new ChatResponseUpdate { Contents = [new UsageContent(new UsageDetails { InputTokenCount = 500, OutputTokenCount = 100 })] };
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
