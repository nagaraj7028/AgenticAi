using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;

namespace TravelPlanner.Api.Tools;

public sealed record DailyWeather(string Date, string Conditions, double MaxTempC, double MinTempC, int RainChancePercent);

public sealed record WeatherForecastResult(string Location, IReadOnlyList<DailyWeather> Days, string? Note = null);

public sealed class WeatherTool(
    GeocodingService geocoding,
    IHttpClientFactory httpClientFactory,
    TimeProvider timeProvider,
    ILogger<WeatherTool> logger)
{
    // Open-Meteo counts its 16-day window from today's UTC date, not the server's local date.
    private const int ForecastHorizonDays = 16;

    public bool CanForecast(DateOnly startDate) => startDate >= LocalToday() && startDate <= LastForecastDay();

    private DateOnly LocalToday() => DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);

    private DateOnly LastForecastDay() => DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime).AddDays(ForecastHorizonDays - 1);

    [Description("Get the daily weather forecast for a place. Forecasts exist only for the next 16 days.")]
    public async Task<WeatherForecastResult> GetWeatherForecast(
        [Description("City or town name, optionally with country, e.g. 'Jaipur' or 'Calangute, India'")] string place,
        [Description("First day of the forecast")] DateOnly startDate,
        [Description("Number of days, 1-14")] int days,
        CancellationToken cancellationToken = default)
    {
        if (days is < 1 or > 14)
        {
            throw new ArgumentOutOfRangeException(nameof(days), "days must be between 1 and 14.");
        }

        var today = LocalToday();
        if (startDate < today)
        {
            throw new ArgumentException($"startDate {startDate:yyyy-MM-dd} is in the past; today is {today:yyyy-MM-dd}.", nameof(startDate));
        }

        var lastForecastDay = LastForecastDay();
        if (startDate > lastForecastDay)
        {
            return new WeatherForecastResult(place, [],
                "Forecast not available yet: the dates are more than 16 days away. Use typical seasonal weather and label it as an estimate.");
        }

        try
        {
            var location = await geocoding.FindAsync(place, cancellationToken);
            if (location is null)
            {
                return new WeatherForecastResult(place, [], GeocodingService.UnknownPlaceNote(place));
            }

            var endDate = startDate.AddDays(days - 1);
            if (endDate > lastForecastDay)
            {
                endDate = lastForecastDay;
            }

            var url = string.Create(CultureInfo.InvariantCulture,
                $"v1/forecast?latitude={location.Latitude}&longitude={location.Longitude}" +
                $"&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max" +
                $"&timezone=auto&start_date={startDate:yyyy-MM-dd}&end_date={endDate:yyyy-MM-dd}");

            var client = httpClientFactory.CreateClient(ToolHttpClients.Weather);
            var response = await client.GetFromJsonAsync<ForecastResponse>(url, cancellationToken);
            var daily = response?.Daily;
            if (daily is null)
            {
                return new WeatherForecastResult(location.Name, [], "Weather service returned no data.");
            }

            var forecast = daily.Time
                .Select((date, i) => new DailyWeather(
                    date,
                    DescribeWeatherCode(daily.WeatherCode[i]),
                    daily.MaxTemp[i],
                    daily.MinTemp[i],
                    daily.RainChance[i] ?? 0))
                .ToList();

            var note = forecast.Count < days ? $"Only {forecast.Count} of {days} days are within the forecast range." : null;
            return new WeatherForecastResult(location.DisplayName, forecast, note);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Weather lookup failed for {Place}", place);
            return new WeatherForecastResult(place, [], "Weather service is unavailable right now.");
        }
    }

    // WMO weather interpretation codes used by Open-Meteo.
    internal static string DescribeWeatherCode(int code) => code switch
    {
        0 => "Clear sky",
        1 or 2 => "Partly cloudy",
        3 => "Overcast",
        45 or 48 => "Fog",
        >= 51 and <= 57 => "Drizzle",
        >= 61 and <= 67 => "Rain",
        >= 71 and <= 77 => "Snow",
        >= 80 and <= 82 => "Rain showers",
        85 or 86 => "Snow showers",
        >= 95 => "Thunderstorm",
        _ => "Unknown",
    };

    private sealed record ForecastResponse(ForecastDaily? Daily);

    private sealed record ForecastDaily(
        List<string> Time,
        [property: JsonPropertyName("weather_code")] List<int> WeatherCode,
        [property: JsonPropertyName("temperature_2m_max")] List<double> MaxTemp,
        [property: JsonPropertyName("temperature_2m_min")] List<double> MinTemp,
        [property: JsonPropertyName("precipitation_probability_max")] List<int?> RainChance);
}
