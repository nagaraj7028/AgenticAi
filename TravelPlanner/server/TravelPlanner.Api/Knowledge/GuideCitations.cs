using System.Text.RegularExpressions;
using Microsoft.Extensions.VectorData;

namespace TravelPlanner.Api.Knowledge;

public sealed record GuideSource(string Id, string Section, string Url);

// The model cites guide snippets inline as "[jaipur-3fa2c1d9e0]". Never trust those ids:
// keep only ids that exist in the store for this destination, and strip the rest.
public sealed partial class GuideCitations(VectorStoreCollection<string, GuideChunk> collection)
{
    public async Task<IReadOnlyDictionary<string, GuideSource>> ResolveAsync(
        string destination,
        IEnumerable<string> texts,
        CancellationToken cancellationToken)
    {
        var cited = texts
            .SelectMany(t => Marker().Matches(t))
            .SelectMany(Ids)
            .Distinct()
            .ToList();

        var key = GuideChunk.NormalizeDestination(destination);
        var sources = new Dictionary<string, GuideSource>();
        if (cited.Count == 0)
        {
            return sources;
        }

        await foreach (var chunk in collection.GetAsync(cited, cancellationToken: cancellationToken))
        {
            if (chunk.Destination == key)
            {
                sources[chunk.Id] = new GuideSource(chunk.Id, chunk.Section, chunk.SourceUrl);
            }
        }

        return sources;
    }

    // Also normalizes "[a, b]" into "[a][b]" so each citation renders as its own reference.
    public static string RemoveInvalid(string text, IReadOnlyDictionary<string, GuideSource> valid) =>
        Marker().Replace(text, m =>
        {
            var kept = Ids(m).Where(valid.ContainsKey).ToList();
            return kept.Count == 0 ? "" : " " + string.Concat(kept.Select(id => $"[{id}]"));
        }).Trim();

    private static IEnumerable<string> Ids(Match marker) =>
        marker.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    // One or more comma-separated ids in a bracket, e.g. "[jaipur-3fa2c1d9e0]" or "[jaipur-..., jaipur-...]".
    [GeneratedRegex(@"\s*\[([a-z0-9][a-z0-9 ._'-]*?-[0-9a-f]{10}(?:\s*,\s*[a-z0-9][a-z0-9 ._'-]*?-[0-9a-f]{10})*)\]")]
    private static partial Regex Marker();
}
