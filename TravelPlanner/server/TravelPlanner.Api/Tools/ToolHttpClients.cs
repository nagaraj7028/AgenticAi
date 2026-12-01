using Microsoft.Extensions.Http.Resilience;

namespace TravelPlanner.Api.Tools;

public static class ToolHttpClients
{
    public const string Geocoding = "open-meteo-geocoding";
    public const string Weather = "open-meteo-forecast";
    public const string Wikipedia = "wikipedia";
    public const string Currency = "frankfurter";
    public const string Overpass = "openstreetmap-overpass";

    public static IServiceCollection AddTravelTools(this IServiceCollection services)
    {
        services.AddMemoryCache();

        services.AddHttpClient(Geocoding, c => c.BaseAddress = new Uri("https://geocoding-api.open-meteo.com/"))
            .AddStandardResilienceHandler(ConfigureResilience);
        services.AddHttpClient(Weather, c => c.BaseAddress = new Uri("https://api.open-meteo.com/"))
            .AddStandardResilienceHandler(ConfigureResilience);
        services.AddHttpClient(Currency, c => c.BaseAddress = new Uri("https://api.frankfurter.dev/"))
            .AddStandardResilienceHandler(ConfigureResilience);
        services.AddHttpClient(Wikipedia, c =>
            {
                c.BaseAddress = new Uri("https://en.wikipedia.org/");
                // Wikipedia's API policy requires a descriptive User-Agent.
                c.DefaultRequestHeaders.UserAgent.ParseAdd("TravelPlannerAgent/0.1 (learning project)");
            })
            .AddStandardResilienceHandler(ConfigureResilience);
        services.AddHttpClient(Overpass, c =>
            {
                // No base address: HotelTool posts to several public instances in turn.
                // The public Overpass servers ask clients to identify themselves.
                c.DefaultRequestHeaders.UserAgent.ParseAdd("TravelPlannerAgent/0.1 (learning project)");
            })
            .AddStandardResilienceHandler(options =>
            {
                // Lookups run in the background (HotelTool), so a slow but working instance is worth waiting for.
                // Failing over to the next instance beats retrying a busy one, so each gets one retry for a brief 502.
                ConfigureResilience(options);
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(35);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(40);
                options.Retry.MaxRetryAttempts = 1;
                // The circuit breaker must sample for at least twice the attempt timeout.
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(80);
            });

        services.AddSingleton<GeocodingService>();
        services.AddSingleton<WeatherTool>();
        services.AddSingleton<AttractionsTool>();
        services.AddSingleton<CurrencyTool>();
        services.AddSingleton<HotelTool>();
        services.AddSingleton<FlightTool>();
        services.AddSingleton<TravelTools>();

        return services;
    }

    // Keep tool calls fast: a slow API must not stall the whole agent loop.
    internal static void ConfigureResilience(HttpStandardResilienceOptions options)
    {
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(5);
        options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(15);
        options.Retry.MaxRetryAttempts = 2;
    }
}
