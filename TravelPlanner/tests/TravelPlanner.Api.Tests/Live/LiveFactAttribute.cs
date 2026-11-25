namespace TravelPlanner.Api.Tests.Live;

// Live tests call real third-party APIs, so they're skipped unless explicitly enabled.
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RUN_LIVE_TESTS") != "1")
        {
            Skip = "Calls real APIs. Set RUN_LIVE_TESTS=1 to run.";
        }
    }
}
