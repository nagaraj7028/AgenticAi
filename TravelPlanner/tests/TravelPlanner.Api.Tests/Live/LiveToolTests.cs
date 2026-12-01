using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TravelPlanner.Api.Tools;
using Xunit.Abstractions;

namespace TravelPlanner.Api.Tests.Live;

// Smoke tests against the real endpoints, using the same DI setup (HTTP clients, timeouts, retries) as the API.
public sealed class LiveToolTests(ITestOutputHelper output) : IDisposable
{
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    private readonly ServiceProvider _services = new ServiceCollection()
        .AddLogging()
        .AddSingleton(TimeProvider.System)
        .AddTravelTools()
        .BuildServiceProvider();

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    [LiveFact]
    public async Task Weather_returns_real_forecast()
    {
        var result = await _services.GetRequiredService<WeatherTool>().GetWeatherForecast("Jaipur", Today.AddDays(2), 3);
        Log(result);

        Assert.Null(result.Note);
        Assert.Equal(3, result.Days.Count);
        Assert.Contains("India", result.Location);
    }

    [LiveFact]
    public async Task Attractions_returns_real_places()
    {
        var result = await _services.GetRequiredService<AttractionsTool>().FindAttractions("Jaipur");
        Log(result);

        Assert.Null(result.Note);
        Assert.NotEmpty(result.Attractions);
    }

    [LiveFact]
    public async Task Attractions_works_for_a_beach_town()
    {
        var result = await _services.GetRequiredService<AttractionsTool>().FindAttractions("Calangute, India");
        Log(result);

        Assert.NotEmpty(result.Attractions);
    }

    [LiveFact]
    public async Task Currency_returns_real_exchange_rate()
    {
        var result = await _services.GetRequiredService<CurrencyTool>().ConvertCurrency(100, "USD", "INR");
        Log(result);

        Assert.Null(result.Note);
        Assert.InRange(result.Rate!.Value, 50m, 200m);
        Assert.NotNull(result.RateDate);
    }

    [LiveFact]
    public async Task Currency_reports_unsupported_currency()
    {
        var result = await _services.GetRequiredService<CurrencyTool>().ConvertCurrency(100, "INR", "XYZ");
        Log(result);

        Assert.Null(result.ConvertedAmount);
        Assert.NotNull(result.Note);
    }

    [LiveFact]
    public async Task Hotels_come_from_openstreetmap()
    {
        // Public Overpass servers can take longer than the tool waits; the lookup continues in the background, so poll.
        var tool = _services.GetRequiredService<HotelTool>();
        var result = await tool.SearchHotels("Jaipur");
        for (var i = 0; i < 12 && result.Note.Contains("slow to respond", StringComparison.Ordinal); i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(10));
            result = await tool.SearchHotels("Jaipur");
        }

        Log(result);

        Assert.DoesNotContain("demo", result.Note, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(result.Hotels);
        Assert.All(result.Hotels, h => Assert.Null(h.Rating));
        Assert.All(result.Hotels, h => Assert.True(h.PricePerNight > 0));
    }

    [LiveFact]
    public async Task Geocoding_rejects_regions_and_finds_towns()
    {
        var geocoding = _services.GetRequiredService<GeocodingService>();

        var goa = await geocoding.FindAsync("Goa, India", CancellationToken.None);
        var calangute = await geocoding.FindAsync("Calangute, India", CancellationToken.None);
        Log(new { goa, calangute });

        Assert.Null(goa);
        Assert.Equal("Calangute, Goa, India", calangute?.DisplayName);
    }

    private void Log(object value) => output.WriteLine(JsonSerializer.Serialize(value, Pretty));

    public void Dispose() => _services.Dispose();
}
