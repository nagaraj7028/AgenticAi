using System.ComponentModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;

namespace TravelPlanner.Api.Knowledge;

public sealed record GuideSnippet(string SourceId, string Section, string Text, double Score);

public sealed record GuideSearchResult(string Destination, IReadOnlyList<GuideSnippet> Snippets, string? Note = null);

public sealed class GuideSearchTool(
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    VectorStoreCollection<string, GuideChunk> collection,
    IOptions<KnowledgeOptions> options,
    ILogger<GuideSearchTool> logger)
{
    public const int TopK = 5;

    [Description("Search trusted travel guides (Wikivoyage) for practical info: getting around, areas to stay, food, " +
        "customs, scams and safety. Ask one focused question per call. Each snippet has a sourceId to cite.")]
    public async Task<GuideSearchResult> SearchTravelGuides(
        [Description("Destination the guide is about, e.g. Jaipur")] string destination,
        [Description("Focused question, e.g. 'how to get from the airport to the old city'")] string question,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            throw new ArgumentException("question is required.", nameof(question));
        }

        var key = GuideChunk.NormalizeDestination(destination);
        try
        {
            var vector = await embedder.GenerateVectorAsync(question, cancellationToken: cancellationToken);
            var snippets = new List<GuideSnippet>();

            // Filter by destination first so a Goa question can never return a Jaipur chunk.
            var searchOptions = new VectorSearchOptions<GuideChunk> { Filter = c => c.Destination == key };
            await foreach (var match in collection.SearchAsync(vector, TopK, searchOptions, cancellationToken))
            {
                if (match.Score >= options.Value.MinRelevanceScore)
                {
                    snippets.Add(new GuideSnippet(match.Record.Id, match.Record.Section, match.Record.Text, Math.Round(match.Score ?? 0, 3)));
                }
            }

            return snippets.Count > 0
                ? new GuideSearchResult(key, snippets)
                : new GuideSearchResult(key, [], $"No relevant guide content found for '{destination}'.");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Guide search failed for {Destination}", destination);
            return new GuideSearchResult(key, [], "Travel guide search is unavailable right now.");
        }
    }

    public async Task<bool> HasGuideAsync(string destination, CancellationToken cancellationToken)
    {
        var key = GuideChunk.NormalizeDestination(destination);
        await foreach (var _ in collection.GetAsync(c => c.Destination == key, top: 1, cancellationToken: cancellationToken))
        {
            return true;
        }

        return false;
    }
}
