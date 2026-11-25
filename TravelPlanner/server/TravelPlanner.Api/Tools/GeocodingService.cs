using System.Text.Json.Serialization;
using Microsoft.Extensions.Caching.Memory;

namespace TravelPlanner.Api.Tools;

public sealed record GeoLocation(string Name, string? Region, string Country, double Latitude, double Longitude)
{
    public string DisplayName => string.Join(", ", new[] { Name, Region, Country }.Where(s => !string.IsNullOrEmpty(s)));
}

public sealed class GeocodingService(IHttpClientFactory httpClientFactory, IMemoryCache cache)
{
    public static string UnknownPlaceNote(string place) =>
        $"Unknown city '{place}'. Use a well-known city or town name; for a region or state, try one of its main tourist towns.";

    // Accepts "City" or "City, Country". Returns null rather than guessing when nothing matches,
    // so the model can retry with a more specific place instead of silently using the wrong one.
    public async Task<GeoLocation?> FindAsync(string place, CancellationToken cancellationToken)
    {
        var parts = place.Split(',', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        var name = parts[0];
        var country = parts.Length > 1 ? parts[1] : null;

        var key = $"geo:{name.ToLowerInvariant()}|{country?.ToLowerInvariant()}";
        if (cache.TryGetValue(key, out GeoLocation? cached))
        {
            return cached;
        }

        var client = httpClientFactory.CreateClient(ToolHttpClients.Geocoding);
        var response = await client.GetFromJsonAsync<GeocodingResponse>(
            $"v1/search?name={Uri.EscapeDataString(name)}&count=10&language=en&format=json",
            cancellationToken);

        var candidates = (response?.Results ?? [])
            .Where(r => country is null
                || string.Equals(r.Country, country, StringComparison.OrdinalIgnoreCase)
                || string.Equals(r.CountryCode, country, StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Results are fuzzy-matched; require an exact name so "Goa" can't silently become "Genoa".
        var match = candidates.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        var location = match is null
            ? null
            : new GeoLocation(match.Name, match.Admin1, match.Country ?? "", match.Latitude, match.Longitude);

        cache.Set(key, location, TimeSpan.FromHours(24));
        return location;
    }

    private sealed record GeocodingResponse(List<GeocodingResult>? Results);

    private sealed record GeocodingResult(
        string Name,
        string? Country,
        [property: JsonPropertyName("country_code")] string? CountryCode,
        string? Admin1,
        double Latitude,
        double Longitude);
}
