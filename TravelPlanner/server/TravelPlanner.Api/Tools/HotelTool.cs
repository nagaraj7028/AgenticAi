using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;
using TravelPlanner.Api.Guardrails;

namespace TravelPlanner.Api.Tools;

// Rating is null for OpenStreetMap hotels: OSM has no guest ratings, and inventing one would be made up.
public sealed record HotelOption(string Name, string Area, string Tier, int Stars, decimal PricePerNight, double? Rating);

public sealed record HotelSearchResult(string Place, string Currency, IReadOnlyList<HotelOption> Hotels, string Note);

// Real hotel names and locations from OpenStreetMap (Overpass API), with prices estimated by tier because OSM has no rates.
// The public Overpass servers are often slow (10-40s) or briefly down, so a lookup runs in the background: a request waits
// a bounded time for it, falls back to labelled demo hotels if it isn't ready, and later requests use the cached result.
public sealed class HotelTool(
    GeocodingService geocoding,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    CurrencyTool currencyTool,
    TimeProvider timeProvider,
    ILogger<HotelTool> logger)
{
    public const int MaxResults = 6;
    private const int SearchRadiusMetres = 5000;

    // How long a request waits for a lookup that isn't cached yet; the lookup itself carries on afterwards.
    internal static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan SuccessCacheDuration = TimeSpan.FromHours(24);

    // Don't stall every request while OSM is down, but try again reasonably soon.
    private static readonly TimeSpan FailureCacheDuration = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, Lazy<Task<OsmLookup>>> inFlight = new();

    // Public Overpass instances from the OSM wiki, tried in order: the shared servers are often busy or briefly down.
    // Only the destination's coordinates are sent, never user data.
    internal static readonly string[] OverpassEndpoints =
    [
        "https://overpass-api.de/api/interpreter",
        "https://maps.mail.ru/osm/tools/overpass/api/interpreter",
    ];

    // Estimated nightly price ranges per tier, in INR (converted to the trip currency like the demo data).
    private static readonly Dictionary<string, (int Min, int Max)> TierPrices = new()
    {
        ["budget"] = (900, 3000),
        ["mid-range"] = (3200, 8000),
        ["luxury"] = (11000, 26000),
    };

    private static readonly string[] TierOrder = ["budget", "mid-range", "luxury"];

    private static readonly (string Template, string Tier, int Stars, int MinPrice, int MaxPrice)[] DemoTemplates =
    [
        ("{0} Backpackers Hostel", "budget", 2, 900, 1600),
        ("Hotel {0} Residency", "budget", 3, 1800, 3000),
        ("{0} Courtyard Inn", "mid-range", 3, 3200, 5000),
        ("The {0} Grand", "mid-range", 4, 5000, 8000),
        ("{0} Heritage Palace", "luxury", 5, 11000, 18000),
        ("{0} Lakeside Resort & Spa", "luxury", 5, 15000, 26000),
    ];

    private static readonly string[] DemoAreas = ["City Centre", "Old City", "Near Railway Station", "Lakeside", "Market Area", "Airport Road"];

    [Description("List real hotels in a place from OpenStreetMap across budget, mid-range and luxury tiers, with ESTIMATED prices " +
        "per room per night in the requested currency (not live rates or availability). Call once per place and pick from the list.")]
    public async Task<HotelSearchResult> SearchHotels(
        [Description("City or town name, optionally with country, e.g. 'Jaipur' or 'Calangute, India'")] string place,
        [Description("3-letter currency code for prices, e.g. INR or USD")] string currency = "INR",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(place))
        {
            throw new ArgumentException("place is required.", nameof(place));
        }

        var (rate, priceCurrency) = await DemoPricing.ResolveAsync(currencyTool, currency, cancellationToken);
        var name = place.Trim();
        var (found, fallbackReason) = await GetOsmHotelsAsync(name, cancellationToken);

        if (found is { Count: > 0 })
        {
            var hotels = found
                .Select(h => h with { PricePerNight = DemoPricing.Convert(EstimatePrice(h.Name, h.Tier), rate) })
                .ToList();
            var note = "Hotel names and locations are real, from OpenStreetMap (© OpenStreetMap contributors, ODbL). " +
                "Prices are estimates by hotel tier, not live rates or availability." + CurrencyNote(currency, priceCurrency);
            return new HotelSearchResult(name, priceCurrency, hotels, note);
        }

        return new HotelSearchResult(name, priceCurrency, DemoHotels(name, rate),
            $"{fallbackReason} {DemoPricing.Note(currency, priceCurrency)}");
    }

    private sealed record OsmLookup(IReadOnlyList<HotelOption>? Hotels, string FallbackReason);

    // Cached result if there is one; otherwise starts (or joins) the background lookup and waits for it up to MaxWait.
    private async Task<OsmLookup> GetOsmHotelsAsync(string place, CancellationToken cancellationToken)
    {
        var key = $"osm-hotels:{place.ToLowerInvariant()}";
        if (cache.TryGetValue(key, out OsmLookup? cached) && cached is not null)
        {
            return cached;
        }

        var lookup = inFlight.GetOrAdd(key, k => new Lazy<Task<OsmLookup>>(() => RunLookupAsync(k, place))).Value;
        var finished = await Task.WhenAny(lookup, Task.Delay(MaxWait, timeProvider, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        if (finished == lookup)
        {
            return await lookup;
        }

        logger.LogInformation("OpenStreetMap hotel lookup for {Place} is still running; using demo hotels for now", place);
        return new OsmLookup(null,
            "OpenStreetMap is slow to respond right now, so these are demo hotels. Real hotels for this place will be used once loaded.");
    }

    // Not tied to the request: it keeps going after the request stops waiting, so the next request finds the result cached.
    private async Task<OsmLookup> RunLookupAsync(string key, string place)
    {
        try
        {
            var result = await FindOsmHotelsAsync(place);
            cache.Set(key, result, result.Hotels is null ? FailureCacheDuration : SuccessCacheDuration);
            return result;
        }
        finally
        {
            inFlight.TryRemove(key, out _);
        }
    }

    private async Task<OsmLookup> FindOsmHotelsAsync(string place)
    {
        try
        {
            var location = await geocoding.FindAsync(place, CancellationToken.None);
            if (location is null)
            {
                return new(null, $"Unknown city '{place}', so these are demo hotels.");
            }

            var query = string.Create(CultureInfo.InvariantCulture,
                $"""
                [out:json][timeout:25];
                (
                  nwr["tourism"~"^(hotel|guest_house|hostel)$"]["name"](around:{SearchRadiusMetres},{location.Latitude},{location.Longitude});
                );
                out center tags 100;
                """);

            var body = await QueryOverpassAsync(query);
            if (body is null)
            {
                return new(null, "OpenStreetMap hotel search is unavailable right now, so these are demo hotels.");
            }

            var hotels = SelectHotels(body.Elements ?? [], location.Latitude, location.Longitude);
            return hotels.Count == 0
                ? new(null, $"OpenStreetMap lists no hotels near {location.DisplayName}, so these are demo hotels.")
                : new(hotels, "");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "OpenStreetMap hotel lookup failed for {Place}; using demo hotels", place);
            return new(null, "OpenStreetMap hotel search is unavailable right now, so these are demo hotels.");
        }
    }

    // Tries each instance in turn; null when none answered with valid data.
    private async Task<OverpassResponse?> QueryOverpassAsync(string query)
    {
        var client = httpClientFactory.CreateClient(ToolHttpClients.Overpass);
        foreach (var endpoint in OverpassEndpoints)
        {
            try
            {
                using var response = await client.PostAsync(endpoint, new FormUrlEncodedContent([new("data", query)]));
                response.EnsureSuccessStatusCode();
                if (await response.Content.ReadFromJsonAsync<OverpassResponse>() is { Elements: not null } body)
                {
                    return body;
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning("Overpass instance {Endpoint} failed: {Error}", endpoint, ex.Message);
            }
        }

        return null;
    }

    // Nearest hotels first, spread across tiers so the agent can match the budget; then fill up with the next nearest.
    internal static IReadOnlyList<HotelOption> SelectHotels(IEnumerable<OverpassElement> elements, double latitude, double longitude)
    {
        var candidates = elements
            .Select(e => (Element: e, Name: e.Tags?.GetValueOrDefault("name")?.Trim(), Position: e.Position))
            .Where(c => !string.IsNullOrEmpty(c.Name) && c.Name.Length <= 100 && c.Position is not null)
            // OSM text is public input: skip names that try to instruct the model.
            .Where(c => !PromptInjectionGuard.LooksLikeInjection(c.Name))
            .Select(c =>
            {
                var tags = c.Element.Tags!;
                var stars = ParseStars(tags.GetValueOrDefault("stars"));
                var tier = Tier(tags.GetValueOrDefault("tourism"), stars);
                var km = DistanceKm(latitude, longitude, c.Position!.Value.Lat, c.Position.Value.Lon);
                var area = tags.GetValueOrDefault("addr:suburb") ?? tags.GetValueOrDefault("addr:neighbourhood")
                    ?? tags.GetValueOrDefault("addr:street") ?? $"{km:0.0} km from centre";
                return (Hotel: new HotelOption(c.Name!, area, tier, stars ?? DefaultStars(tier), 0, null), Km: km);
            })
            .DistinctBy(c => c.Hotel.Name, StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c.Km)
            .ToList();

        var selected = TierOrder
            .SelectMany(tier => candidates.Where(c => c.Hotel.Tier == tier).Take(2))
            .ToList();
        selected.AddRange(candidates.Except(selected).Take(MaxResults - selected.Count));

        return [.. selected.Take(MaxResults).OrderBy(c => Array.IndexOf(TierOrder, c.Hotel.Tier)).ThenBy(c => c.Km).Select(c => c.Hotel)];
    }

    private static string Tier(string? tourism, int? stars) => (tourism, stars) switch
    {
        ("hostel" or "guest_house", _) => "budget",
        (_, >= 5) => "luxury",
        (_, <= 2) => "budget",
        _ => "mid-range",
    };

    private static int DefaultStars(string tier) => tier switch
    {
        "budget" => 2,
        "luxury" => 5,
        _ => 3,
    };

    // OSM "stars" is free text, e.g. "4", "3S" or "5.5"; keep the leading digit when it's a valid rating.
    private static int? ParseStars(string? value) =>
        value is { Length: > 0 } && char.IsAsciiDigit(value[0]) && value[0] - '0' is >= 1 and <= 5 and var stars ? stars : null;

    // Stable per hotel, so the same hotel always gets the same estimate (and grounding can compare prices).
    private static int EstimatePrice(string name, string tier)
    {
        var (min, max) = TierPrices[tier];
        return StableHash.Pick(StableHash.Of(name), 7, min / 100, max / 100) * 100;
    }

    private static List<HotelOption> DemoHotels(string place, decimal rate)
    {
        var hash = StableHash.Of(place);
        return [.. DemoTemplates.Select((t, i) => new HotelOption(
            string.Format(CultureInfo.InvariantCulture, t.Template, place),
            DemoAreas[StableHash.Pick(hash, i, 0, DemoAreas.Length - 1)],
            t.Tier,
            t.Stars,
            DemoPricing.Convert(StableHash.Pick(hash, i + 10, t.MinPrice / 100, t.MaxPrice / 100) * 100, rate),
            StableHash.Pick(hash, i + 20, 36, 49) / 10.0))];
    }

    private static string CurrencyNote(string requested, string actual) =>
        string.Equals(requested.Trim(), actual, StringComparison.OrdinalIgnoreCase)
            ? ""
            : $" Prices are in {actual} because conversion to {requested} is unavailable.";

    private static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double EarthRadiusKm = 6371;
        var dLat = double.DegreesToRadians(lat2 - lat1);
        var dLon = double.DegreesToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
            Math.Cos(double.DegreesToRadians(lat1)) * Math.Cos(double.DegreesToRadians(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return EarthRadiusKm * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    internal sealed record OverpassResponse(List<OverpassElement>? Elements);

    // Nodes have lat/lon; ways and relations have a "center" because the query asks for "out center".
    internal sealed record OverpassElement(
        double? Lat,
        double? Lon,
        OverpassCenter? Center,
        Dictionary<string, string>? Tags)
    {
        [JsonIgnore]
        public (double Lat, double Lon)? Position =>
            Lat is { } lat && Lon is { } lon ? (lat, lon) : Center is { } c ? (c.Lat, c.Lon) : null;
    }

    internal sealed record OverpassCenter(double Lat, double Lon);
}
