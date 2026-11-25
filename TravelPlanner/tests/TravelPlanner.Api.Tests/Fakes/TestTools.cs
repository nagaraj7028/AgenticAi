using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using TravelPlanner.Api.Tools;

namespace TravelPlanner.Api.Tests.Fakes;

public static class TestTools
{
    public static readonly DateTimeOffset Now = new(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);

    public const string JaipurGeocoding = """
        {"results":[{"name":"Jaipur","country":"India","country_code":"IN","admin1":"Rajasthan","latitude":26.92,"longitude":75.79}]}
        """;

    public const string TwoDayForecast = """
        {"daily":{"time":["2026-11-20","2026-11-21"],"weather_code":[0,61],
         "temperature_2m_max":[29.4,27.0],"temperature_2m_min":[19.0,18.2],"precipitation_probability_max":[0,80]}}
        """;

    public static FakeTimeProvider Clock() => new(Now);

    public static GeocodingService Geocoding(FakeHttpMessageHandler http) =>
        new(new FakeHttpClientFactory(http), new MemoryCache(new MemoryCacheOptions()));

    public static WeatherTool Weather(FakeHttpMessageHandler http) =>
        new(Geocoding(http), new FakeHttpClientFactory(http), Clock(), NullLogger<WeatherTool>.Instance);

    public static CurrencyTool Currency(FakeHttpMessageHandler http) =>
        new(new FakeHttpClientFactory(http), new MemoryCache(new MemoryCacheOptions()), NullLogger<CurrencyTool>.Instance);

    public static TravelTools All(FakeHttpMessageHandler http, TestKnowledge? knowledge = null)
    {
        var factory = new FakeHttpClientFactory(http);
        var cache = new MemoryCache(new MemoryCacheOptions());
        var geocoding = new GeocodingService(factory, cache);
        var currency = new CurrencyTool(factory, cache, NullLogger<CurrencyTool>.Instance);

        return new TravelTools(
            new WeatherTool(geocoding, factory, Clock(), NullLogger<WeatherTool>.Instance),
            new AttractionsTool(geocoding, factory, NullLogger<AttractionsTool>.Instance),
            currency,
            new HotelTool(currency),
            new FlightTool(currency, Clock()),
            (knowledge ?? new TestKnowledge()).Search);
    }
}
