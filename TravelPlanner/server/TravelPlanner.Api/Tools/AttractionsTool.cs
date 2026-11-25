using System.ComponentModel;
using System.Globalization;
using TravelPlanner.Api.Guardrails;

namespace TravelPlanner.Api.Tools;

public sealed record Attraction(string Name, string Description);

public sealed record AttractionsResult(string Location, IReadOnlyList<Attraction> Attractions, string? Note = null);

public sealed class AttractionsTool(
    GeocodingService geocoding,
    IHttpClientFactory httpClientFactory,
    ILogger<AttractionsTool> logger)
{
    private const int MaxResults = 15;

    // Wikipedia's nearby search also returns villages, schools, stations, etc.; keep places worth visiting.
    private static readonly string[] AttractionKeywords =
    [
        "fort", "palace", "museum", "temple", "mosque", "church", "cathedral", "gurdwara", "monastery", "shrine",
        "monument", "memorial", "tomb", "mausoleum", "garden", "park", "lake", "beach", "waterfall", "market",
        "bazaar", "observatory", "gate", "gallery", "zoo", "castle", "haveli", "stepwell", "heritage", "landmark",
        "tourist", "historic", "archaeological", "square", "viewpoint", "island",
    ];

    [Description("Find real tourist attractions near a place, using Wikipedia. Returns names with short descriptions.")]
    public async Task<AttractionsResult> FindAttractions(
        [Description("City or town name, optionally with country, e.g. 'Jaipur' or 'Calangute, India'")] string place,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var location = await geocoding.FindAsync(place, cancellationToken);
            if (location is null)
            {
                return new AttractionsResult(place, [], GeocodingService.UnknownPlaceNote(place));
            }

            var url = string.Create(CultureInfo.InvariantCulture,
                $"w/api.php?action=query&generator=geosearch&ggscoord={location.Latitude}|{location.Longitude}" +
                $"&ggsradius=10000&ggslimit=100&prop=description&format=json&formatversion=2");

            var client = httpClientFactory.CreateClient(ToolHttpClients.Wikipedia);
            var response = await client.GetFromJsonAsync<WikiResponse>(url, cancellationToken);

            var attractions = (response?.Query?.Pages ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p.Description) && IsAttraction(p.Title, p.Description!))
                // Wikipedia text is public input: skip entries that try to instruct the model.
                .Where(p => !PromptInjectionGuard.LooksLikeInjection($"{p.Title} {p.Description}"))
                .Take(MaxResults)
                .Select(p => new Attraction(p.Title, p.Description!))
                .ToList();

            var note = attractions.Count == 0 ? "No notable attractions found nearby on Wikipedia." : null;
            return new AttractionsResult(location.DisplayName, attractions, note);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Attractions lookup failed for {Place}", place);
            return new AttractionsResult(place, [], "Attractions service is unavailable right now.");
        }
    }

    internal static bool IsAttraction(string title, string description)
    {
        var text = $"{title} {description}";
        return AttractionKeywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record WikiResponse(WikiQuery? Query);

    private sealed record WikiQuery(List<WikiPage>? Pages);

    private sealed record WikiPage(string Title, string? Description);
}
