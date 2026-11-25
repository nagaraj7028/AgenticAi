using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.HttpResults;
using TravelPlanner.Api.Agents;
using TravelPlanner.Api.Http;
using TravelPlanner.Api.Memories;
using TravelPlanner.Api.Observability;
using TravelPlanner.Api.Trips;
using TravelPlanner.Api.Users;

namespace TravelPlanner.Api.Planning;

public static class PlanEndpoints
{
    private const string FailureMessage = "Could not create an itinerary right now. Please try again.";

    public static IEndpointRouteBuilder MapPlanEndpoints(this IEndpointRouteBuilder app)
    {
        var plans = app.MapGroup("/api/plan").WithTags("Planning").RequireRateLimiting(RateLimiting.AiPolicy);
        plans.MapPost("/", CreatePlanAsync)
            .WithSummary("Create an itinerary and save it as a trip");
        plans.MapPost("/stream", StreamPlan)
            .WithSummary("Create an itinerary, streaming agent progress as server-sent events (progress, then result or error)");
        return app;
    }

    // Services both endpoints need, bound from DI.
    public sealed record PlanServices(
        PlannerService Planner,
        PlanningTeam Team,
        MemoryStore Memories,
        TripStore Trips,
        ILogger<PlannerService> Logger);

    // ?mode=Single runs the original one-agent planner, to compare it with the team.
    private static async Task<Results<Ok<Itinerary>, ProblemHttpResult>> CreatePlanAsync(
        PlanRequest request,
        UserId user,
        [AsParameters] PlanServices services,
        CancellationToken cancellationToken,
        PlannerMode mode = PlannerMode.Team)
    {
        try
        {
            return TypedResults.Ok(await PlanAndSaveAsync(request, user, mode, services, progress: null, cancellationToken));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            services.Logger.LogError(ex, "Itinerary generation failed for {Destination}", request.Destination);
            return TypedResults.Problem(detail: FailureMessage, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    // Validation errors still return a normal 400 before the stream starts.
    private static ServerSentEventsResult<PlanStreamEvent> StreamPlan(
        PlanRequest request,
        UserId user,
        [AsParameters] PlanServices services,
        CancellationToken cancellationToken,
        PlannerMode mode = PlannerMode.Team) =>
        TypedResults.ServerSentEvents(StreamEventsAsync(request, user, mode, services, cancellationToken));

    private static async IAsyncEnumerable<SseItem<PlanStreamEvent>> StreamEventsAsync(
        PlanRequest request,
        UserId user,
        PlannerMode mode,
        PlanServices services,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The planner reports progress into a channel while it runs; this loop forwards each report to the browser.
        var progress = Channel.CreateUnbounded<PlanProgress>(new UnboundedChannelOptions { SingleReader = true });
        var planning = RunAsync();

        await foreach (var update in progress.Reader.ReadAllAsync(cancellationToken))
        {
            yield return new SseItem<PlanStreamEvent>(new PlanStreamEvent(Progress: update), "progress");
        }

        var itinerary = await planning;
        yield return itinerary is null
            ? new SseItem<PlanStreamEvent>(new PlanStreamEvent(Error: FailureMessage), "error")
            : new SseItem<PlanStreamEvent>(new PlanStreamEvent(Itinerary: itinerary), "result");

        async Task<Itinerary?> RunAsync()
        {
            try
            {
                return await PlanAndSaveAsync(request, user, mode, services, new ChannelProgress(progress.Writer), cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                services.Logger.LogError(ex, "Itinerary generation failed for {Destination}", request.Destination);
                return null;
            }
            finally
            {
                progress.Writer.Complete();
            }
        }
    }

    private static async Task<Itinerary> PlanAndSaveAsync(
        PlanRequest request,
        UserId user,
        PlannerMode mode,
        PlanServices services,
        IProgress<PlanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var memory = await services.Memories.GetContextAsync(user, cancellationToken);
        var usage = LlmUsageScope.Start();
        var started = Stopwatch.GetTimestamp();
        var modeTag = new KeyValuePair<string, object?>("mode", mode.ToString());
        // Fully qualified: Planning has its own Activity type (itinerary activities).
        System.Diagnostics.Activity.Current?.SetTag("travelplanner.plan.mode", mode.ToString());

        Itinerary itinerary;
        try
        {
            if (mode == PlannerMode.Single)
            {
                progress?.Report(new PlanProgress("Planner", "started"));
                itinerary = await services.Planner.CreatePlanAsync(request, memory.Facts, cancellationToken);
                progress?.Report(new PlanProgress("Planner", "done", $"Planned {itinerary.Days.Count} days with {itinerary.ToolCalls.Count} tool calls"));
            }
            else
            {
                itinerary = await services.Team.CreatePlanAsync(request, memory.Facts, progress, cancellationToken);
            }
        }
        catch
        {
            Telemetry.Plans.Add(1, modeTag, new("outcome", "failure"));
            throw;
        }

        Telemetry.Plans.Add(1, modeTag, new("outcome", "success"));
        Telemetry.PlanDuration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, modeTag);

        var tripId = await services.Trips.SaveAsync(user, itinerary, request.StartDate, cancellationToken);
        return itinerary with { TripId = tripId, Usage = usage.Snapshot() };
    }

    private sealed class ChannelProgress(ChannelWriter<PlanProgress> writer) : IProgress<PlanProgress>
    {
        public void Report(PlanProgress value) => writer.TryWrite(value);
    }
}
