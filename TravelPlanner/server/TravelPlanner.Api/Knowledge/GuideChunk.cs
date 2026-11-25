using Microsoft.Extensions.VectorData;
using TravelPlanner.Api.Llm;

namespace TravelPlanner.Api.Knowledge;

// One searchable piece of a travel guide. Attributes define the vector store schema.
public sealed class GuideChunk
{
    // Content-addressed ("jaipur-3fa2c1d9e0"): unchanged text keeps its id, so re-ingestion skips it.
    [VectorStoreKey]
    public string Id { get; set; } = "";

    [VectorStoreData(IsIndexed = true)]
    public string Destination { get; set; } = "";

    [VectorStoreData]
    public string Title { get; set; } = "";

    // Heading path, e.g. "Get around > By metro".
    [VectorStoreData]
    public string Section { get; set; } = "";

    [VectorStoreData]
    public string Text { get; set; } = "";

    [VectorStoreData]
    public string SourceUrl { get; set; } = "";

    // Source revision the chunk was ingested from; unchanged revision means the guide needs no work.
    [VectorStoreData]
    public long RevisionId { get; set; }

    [VectorStoreData]
    public DateTimeOffset RetrievedAt { get; set; }

    [VectorStoreVector(LlmOptions.EmbeddingDimensions, DistanceFunction = DistanceFunction.CosineSimilarity)]
    public ReadOnlyMemory<float> Embedding { get; set; }

    public static string NormalizeDestination(string destination) => destination.Trim().ToLowerInvariant();

    // Title and section are embedded with the text so a chunk like "Fares range between ₹5 and ₹25"
    // still matches "how do I get around Jaipur".
    public string EmbeddingText => $"{Title} - {Section}\n{Text}";
}
