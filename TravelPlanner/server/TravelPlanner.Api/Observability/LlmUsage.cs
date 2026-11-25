using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace TravelPlanner.Api.Observability;

public sealed class ModelPrice
{
    public decimal InputPerMillionTokens { get; set; }

    public decimal OutputPerMillionTokens { get; set; }
}

public sealed record PlanUsage(int ModelCalls, long InputTokens, long OutputTokens, decimal EstimatedCostUsd);

// Adds up model usage for one unit of work (e.g. one plan) across every agent and parallel branch.
public sealed class LlmUsageCollector
{
    private readonly Lock gate = new();
    private int calls;
    private long input;
    private long output;
    private decimal cost;

    public void Add(long inputTokens, long outputTokens, decimal estimatedCost)
    {
        lock (gate)
        {
            calls++;
            input += inputTokens;
            output += outputTokens;
            cost += estimatedCost;
        }
    }

    public PlanUsage Snapshot()
    {
        lock (gate)
        {
            return new PlanUsage(calls, input, output, decimal.Round(cost, 6));
        }
    }
}

// AsyncLocal flows into every awaited call and Task started below Start(), including parallel agents.
public static class LlmUsageScope
{
    private static readonly AsyncLocal<LlmUsageCollector?> current = new();

    public static LlmUsageCollector? Current => current.Value;

    public static LlmUsageCollector Start() => current.Value = new LlmUsageCollector();
}

// Sits next to the provider, so it sees every single model call (including each round of a tool loop).
public sealed class UsageTrackingChatClient(IChatClient inner, string model, ModelPrice? price) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken);
        Record(response.Usage);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        UsageDetails? usage = null;
        try
        {
            await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                // Streaming providers report usage in a final UsageContent item.
                foreach (var content in update.Contents.OfType<UsageContent>())
                {
                    usage = content.Details;
                }

                yield return update;
            }
        }
        finally
        {
            Record(usage);
        }
    }

    private void Record(UsageDetails? usage)
    {
        var inputTokens = usage?.InputTokenCount ?? 0;
        var outputTokens = usage?.OutputTokenCount ?? 0;
        var cost = price is null
            ? 0m
            : (inputTokens * price.InputPerMillionTokens + outputTokens * price.OutputPerMillionTokens) / 1_000_000m;

        Telemetry.Tokens.Add(inputTokens, new("model", model), new("type", "input"));
        Telemetry.Tokens.Add(outputTokens, new("model", model), new("type", "output"));
        Telemetry.Cost.Add((double)cost, new KeyValuePair<string, object?>("model", model));
        LlmUsageScope.Current?.Add(inputTokens, outputTokens, cost);
    }
}
