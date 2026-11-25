using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using TravelPlanner.Api.Tests.Fakes;
using TravelPlanner.Api.Tools;

namespace TravelPlanner.Api.Tests.Tools;

public class CurrencyToolTests
{
    private static CurrencyTool Create(FakeHttpMessageHandler http) =>
        new(new FakeHttpClientFactory(http), new MemoryCache(new MemoryCacheOptions()), NullLogger<CurrencyTool>.Instance);

    [Fact]
    public async Task Converts_using_latest_rate()
    {
        var http = new FakeHttpMessageHandler().Respond("/v1/latest", """{"amount":1.0,"base":"USD","date":"2026-11-12","rates":{"INR":94.04}}""");

        var result = await Create(http).ConvertCurrency(250, "usd", "inr");

        Assert.Equal(23510m, result.ConvertedAmount);
        Assert.Equal("2026-11-12", result.RateDate);
    }

    [Fact]
    public async Task Same_currency_needs_no_api_call()
    {
        var http = new FakeHttpMessageHandler();

        var result = await Create(http).ConvertCurrency(500, "INR", "INR");

        Assert.Equal(500m, result.ConvertedAmount);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task Rejects_invalid_currency_codes()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Create(new FakeHttpMessageHandler()).ConvertCurrency(1, "RUPEES", "USD"));
    }
}

public class AttractionsToolTests
{
    [Theory]
    [InlineData("Amber Fort", "Fort in Rajasthan, India", true)]
    [InlineData("Amrapali Museum", "Museum in Jaipur, India", true)]
    [InlineData("Hirnoda", "Village in Rajasthan, India", false)]
    [InlineData("Railway Cricket Ground, Jaipur", "Multi purpose stadium in Jaipur, Rajasthan, India", false)]
    public void Keeps_only_places_worth_visiting(string title, string description, bool expected)
    {
        Assert.Equal(expected, AttractionsTool.IsAttraction(title, description));
    }
}

public class HotelToolTests
{
    [Fact]
    public async Task Demo_data_is_stable_across_calls()
    {
        var http = new FakeHttpMessageHandler();
        var tool = new HotelTool(TestTools.Currency(http));

        var first = await tool.SearchHotels("Jaipur");
        var second = await tool.SearchHotels(" jaipur ");

        Assert.Equal(6, first.Hotels.Count);
        Assert.Equal("INR", first.Currency);
        Assert.Equal(first.Hotels.Select(h => h.PricePerNight), second.Hotels.Select(h => h.PricePerNight));
        Assert.Contains("Demo data", first.Note);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task Prices_are_converted_to_the_requested_currency()
    {
        var http = new FakeHttpMessageHandler().Respond("/v1/latest", """{"date":"2026-11-12","rates":{"USD":0.01}}""");
        var tool = new HotelTool(TestTools.Currency(http));

        var inr = await new HotelTool(TestTools.Currency(new FakeHttpMessageHandler())).SearchHotels("Jaipur");
        var usd = await tool.SearchHotels("Jaipur", "usd");

        Assert.Equal("USD", usd.Currency);
        Assert.Equal(inr.Hotels.Select(h => h.PricePerNight * 0.01m), usd.Hotels.Select(h => h.PricePerNight));
    }

    [Fact]
    public async Task Falls_back_to_inr_and_says_so_when_conversion_fails()
    {
        var http = new FakeHttpMessageHandler().Respond("/v1/latest", "{}", System.Net.HttpStatusCode.InternalServerError);

        var result = await new HotelTool(TestTools.Currency(http)).SearchHotels("Jaipur", "USD");

        Assert.Equal("INR", result.Currency);
        Assert.Contains("Prices are in INR", result.Note);
    }
}
