using System.Net;
using TravelPlanner.Api.Tests.Fakes;
using TravelPlanner.Api.Tools;

namespace TravelPlanner.Api.Tests.Tools;

public class WeatherToolTests
{
    [Fact]
    public async Task Returns_daily_forecast_for_upcoming_dates()
    {
        var http = new FakeHttpMessageHandler()
            .Respond("/v1/search", TestTools.JaipurGeocoding)
            .Respond("/v1/forecast", TestTools.TwoDayForecast);

        var result = await TestTools.Weather(http).GetWeatherForecast("Jaipur", new DateOnly(2026, 11, 20), 2);

        Assert.Equal("Jaipur, Rajasthan, India", result.Location);
        Assert.Collection(result.Days,
            d => Assert.Equal(("Clear sky", 29.4, 0), (d.Conditions, d.MaxTempC, d.RainChancePercent)),
            d => Assert.Equal(("Rain", 27.0, 80), (d.Conditions, d.MaxTempC, d.RainChancePercent)));
        Assert.Null(result.Note);
    }

    [Fact]
    public async Task Returns_note_without_calling_api_when_dates_are_beyond_forecast_range()
    {
        var http = new FakeHttpMessageHandler();

        var result = await TestTools.Weather(http).GetWeatherForecast("Jaipur", new DateOnly(2026, 12, 30), 3);

        Assert.Empty(result.Days);
        Assert.Contains("16 days", result.Note);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task Uses_utc_date_for_forecast_range_so_it_matches_open_meteo()
    {
        // 01:30 on 13 Nov in India is still 12 Nov in UTC, so 28 Nov is outside Open-Meteo's window.
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 20, 0, 0, TimeSpan.Zero));
        clock.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST"));
        var http = new FakeHttpMessageHandler();
        var tool = new WeatherTool(TestTools.Geocoding(http), new FakeHttpClientFactory(http), clock,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<WeatherTool>.Instance);

        var result = await tool.GetWeatherForecast("Jaipur", new DateOnly(2026, 11, 28), 1);

        Assert.Contains("16 days", result.Note);
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    public async Task Rejects_invalid_day_count_so_the_model_can_correct_it(int days)
    {
        var tool = TestTools.Weather(new FakeHttpMessageHandler());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => tool.GetWeatherForecast("Jaipur", new DateOnly(2026, 11, 20), days));
    }

    [Fact]
    public async Task Returns_unavailable_note_instead_of_throwing_when_service_fails()
    {
        var http = new FakeHttpMessageHandler()
            .Respond("/v1/search", TestTools.JaipurGeocoding)
            .Respond("/v1/forecast", "{}", HttpStatusCode.InternalServerError);

        var result = await TestTools.Weather(http).GetWeatherForecast("Jaipur", new DateOnly(2026, 11, 20), 2);

        Assert.Empty(result.Days);
        Assert.Contains("unavailable", result.Note);
    }
}
