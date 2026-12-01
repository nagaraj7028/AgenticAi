using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using TravelPlanner.Api.Guardrails;
using TravelPlanner.Api.Knowledge;
using TravelPlanner.Api.Observability;

namespace TravelPlanner.Api.Planning;

// ---- Input from the user ----

public sealed partial record PlanRequest(
    [Required, StringLength(100, MinimumLength = 2)] string Destination,
    [Range(1, 14)] int Days,
    [Range(1, 20)] int Travellers,
    [Range(typeof(decimal), "1", "100000000")] decimal Budget,
    [Required, RegularExpression("^[A-Z]{3}$", ErrorMessage = "Currency must be a 3-letter ISO code, e.g. INR.")]
    string Currency = "INR",
    DateOnly? StartDate = null,
    [MaxLength(10)] IReadOnlyList<string>? Interests = null,
    [StringLength(100, MinimumLength = 2)] string? Origin = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Interests?.Any(i => string.IsNullOrWhiteSpace(i) || i.Length > 50) == true)
        {
            yield return new ValidationResult("Each interest must be 1-50 characters.", [nameof(Interests)]);
        }

        // Input guardrail: these fields go into prompts, so allow only characters that place names and interests need.
        foreach (var (field, value) in FreeTextFields())
        {
            if (!string.IsNullOrEmpty(value) && (!AllowedText().IsMatch(value) || PromptInjectionGuard.LooksLikeInjection(value)))
            {
                yield return new ValidationResult(
                    $"{field} may only contain letters, numbers, spaces and basic punctuation.", [field]);
            }
        }
    }

    private IEnumerable<(string Field, string? Value)> FreeTextFields() =>
        [(nameof(Destination), Destination), (nameof(Origin), Origin), .. (Interests ?? []).Select(i => (nameof(Interests), (string?)i))];

    [GeneratedRegex(@"^[\p{L}\p{M}\p{N} .,'&()/-]+$")]
    private static partial Regex AllowedText();
}

// ---- Shape the AI must fill in (descriptions become part of the JSON schema sent to the model) ----

public sealed record ItineraryDraft(
    [property: Description("One or two sentence overview of the trip")] string Summary,
    [property: Description("Exactly one entry per trip day, in order")] IReadOnlyList<DayPlanDraft> Days,
    [property: Description("3-6 practical tips: local transport, safety, packing, customs. End with [sourceId] when based on a guide snippet.")] IReadOnlyList<string> Tips,
    [property: Description("Numbers of the remembered traveller facts that shaped this plan; empty if none were given or used")] IReadOnlyList<int> UsedMemories);

public sealed record DayPlanDraft(
    [property: Description("Day number starting at 1")] int Day,
    [property: Description("Short theme for the day, e.g. 'North Goa beaches'")] string Title,
    [property: Description("Forecast from GetWeatherForecast, e.g. 'Clear sky, 29/19°C, 0% rain', or 'Not available'")] string Weather,
    [property: Description("3-6 activities in chronological order")] IReadOnlyList<Activity> Activities);

public sealed record Activity(
    [property: Description("Start time, 24-hour HH:mm")] string Time,
    [property: Description("Place or activity name")] string Name,
    [property: Description("One sentence on what to do and why. End with [sourceId] when based on a guide snippet.")] string Description,
    [property: Description("One of: sightseeing, food, transport, stay, activity, shopping")] string Category,
    [property: Description("Estimated cost for the whole group in the trip currency; 0 if free")] decimal EstimatedCost);

// ---- What the API returns (totals are calculated in code, not trusted from the AI) ----

public sealed record Itinerary(
    string Destination,
    string Summary,
    int Travellers,
    string Currency,
    decimal Budget,
    IReadOnlyList<DayPlan> Days,
    IReadOnlyList<string> Tips,
    decimal TotalEstimatedCost,
    bool IsWithinBudget,
    IReadOnlyList<ToolCallInfo> ToolCalls,
    // Only citations verified against the vector store; invented ids are stripped from the text.
    IReadOnlyList<GuideSource> Sources,
    // Remembered facts about the user that the model says it used.
    IReadOnlyList<string> PersonalizedWith,
    // Which agents worked on the plan (empty for the single-agent planner).
    IReadOnlyList<AgentStep> AgentSteps,
    Guid? TripId = null,
    // Model calls, tokens and estimated cost of making this plan.
    PlanUsage? Usage = null,
    IReadOnlyList<string>? Warnings = null);

public sealed record DayPlan(int Day, string Title, string Weather, IReadOnlyList<Activity> Activities, decimal DayTotal);

// Which tools the agent used, so the UI can show how the plan was made.
public sealed record ToolCallInfo(string Name, string Arguments);

public sealed record AgentStep(string Agent, string Summary, IReadOnlyList<ToolCallInfo> ToolCalls, long DurationMs);

// Live progress while a plan is being made: Status is started, done or failed.
public sealed record PlanProgress(string Agent, string Status, string? Summary = null);

// One server-sent event of POST /api/plan/stream; exactly one property is set, matching the event type.
public sealed record PlanStreamEvent(PlanProgress? Progress = null, Itinerary? Itinerary = null, string? Error = null);

public enum PlannerMode
{
    Team,
    Single,
}
