using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TravelPlanner.Api.Observability;

// The app's own spans and metrics. Model calls get theirs from Microsoft.Extensions.AI (GenAiSourceName),
// HTTP and database calls from the OpenTelemetry instrumentations; together they form one trace per request.
public static class Telemetry
{
    public const string Name = "TravelPlanner";

    // Spans and metrics that follow the OpenTelemetry GenAI semantic conventions (gen_ai.*).
    public const string GenAiSourceName = "TravelPlanner.GenAI";

    public static readonly ActivitySource Source = new(Name);

    private static readonly Meter Meter = new(Name);

    public static readonly Counter<long> Plans =
        Meter.CreateCounter<long>("travelplanner.plans", description: "Plans requested, by mode and outcome");

    public static readonly Histogram<double> PlanDuration =
        Meter.CreateHistogram<double>("travelplanner.plan.duration", unit: "s", description: "Time to create a plan");

    public static readonly Counter<long> GuardrailEvents =
        Meter.CreateCounter<long>("travelplanner.guardrail.events", description: "Inputs blocked and outputs corrected by guardrails");

    public static readonly Counter<long> ModelFallbacks =
        Meter.CreateCounter<long>("travelplanner.llm.fallbacks", description: "Requests moved to the fallback model");

    public static readonly Counter<long> Tokens =
        Meter.CreateCounter<long>("travelplanner.llm.tokens", unit: "{token}", description: "Tokens used, by model and type");

    public static readonly Counter<double> Cost =
        Meter.CreateCounter<double>("travelplanner.llm.cost", unit: "USD", description: "Estimated model cost from configured prices");

    public static readonly Counter<long> RateLimitRejections =
        Meter.CreateCounter<long>("travelplanner.ratelimit.rejections", description: "Requests rejected with 429");

    public static readonly Counter<long> MemoryChanges =
        Meter.CreateCounter<long>("travelplanner.memory.changes", description: "Long-term memories added, updated or deleted");

    // One span per agent run; model and tool spans nest under it automatically.
    public static Activity? StartAgent(string agent) =>
        Source.StartActivity($"invoke_agent {agent}")
            ?.SetTag("gen_ai.operation.name", "invoke_agent")
            .SetTag("gen_ai.agent.name", agent);

    public static void RecordGuardrail(string guardrail, string category)
    {
        GuardrailEvents.Add(1, new("guardrail", guardrail), new("category", category));
        Activity.Current?.AddEvent(new ActivityEvent("guardrail", tags: new ActivityTagsCollection
        {
            ["guardrail"] = guardrail,
            ["category"] = category,
        }));
    }
}
