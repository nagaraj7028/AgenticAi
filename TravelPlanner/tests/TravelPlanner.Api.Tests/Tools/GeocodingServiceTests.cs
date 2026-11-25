using TravelPlanner.Api.Tests.Fakes;

namespace TravelPlanner.Api.Tests.Tools;

public class GeocodingServiceTests
{
    // Real Open-Meteo response shape for "Goa": fuzzy matches, none of them Goa in India.
    private const string GoaFuzzyResults = """
        {"results":[
          {"name":"Genoa","country":"Italy","country_code":"IT","admin1":"Liguria","latitude":44.4,"longitude":8.9},
          {"name":"Goa","country":"Philippines","country_code":"PH","admin1":"Bicol Region","latitude":13.7,"longitude":123.5}
        ]}
        """;

    [Fact]
    public async Task Does_not_fall_back_to_a_similar_name()
    {
        var http = new FakeHttpMessageHandler().Respond("/v1/search", GoaFuzzyResults);

        var location = await TestTools.Geocoding(http).FindAsync("Goa, India", CancellationToken.None);

        Assert.Null(location);
    }

    [Fact]
    public async Task Filters_by_country_when_given()
    {
        var http = new FakeHttpMessageHandler().Respond("/v1/search", GoaFuzzyResults);

        var location = await TestTools.Geocoding(http).FindAsync("Goa, Philippines", CancellationToken.None);

        Assert.Equal("Goa, Bicol Region, Philippines", location?.DisplayName);
    }

    [Fact]
    public async Task Caches_lookups()
    {
        var http = new FakeHttpMessageHandler().Respond("/v1/search", TestTools.JaipurGeocoding);
        var geocoding = TestTools.Geocoding(http);

        await geocoding.FindAsync("Jaipur", CancellationToken.None);
        await geocoding.FindAsync("jaipur", CancellationToken.None);

        Assert.Single(http.Requests);
    }
}
