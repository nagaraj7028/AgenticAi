using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;
using Microsoft.SemanticKernel.Connectors.InMemory;
using TravelPlanner.Api.Knowledge;

namespace TravelPlanner.Api.Tests.Fakes;

// Real ingestion/search/citation code over an in-memory store, with fake Wikivoyage HTTP and a fake embedder.
public sealed class TestKnowledge
{
    public const string JaipurGuide = """
        Jaipur is the capital of Rajasthan, known as the Pink City for its painted old town and grand forts.

        == Get around ==

        === By metro ===
        The Jaipur Metro Pink Line runs from Mansarovar to Badi Chaupar in the walled city. Fares range between 5 and 25 rupees.

        === By autorickshaw ===
        Autorickshaws are the most common way to get around. Agree the fare before the ride or use the prepaid booth at the station.

        == Stay safe ==

        === The gem scam ===
        Beware of the gem scam: friendly touts offer to help you export gemstones for profit. Never agree to carry gems.

        == Go next ==
        Ajmer and Pushkar are a short bus ride away and make a pleasant day trip from Jaipur.
        """;

    public TestKnowledge()
    {
        Collection = new InMemoryVectorStore().GetCollection<string, GuideChunk>("test-guides");
        Collection.EnsureCollectionExistsAsync().GetAwaiter().GetResult();

        Ingestion = new GuideIngestionService(
            new WikivoyageClient(new FakeHttpClientFactory(Http)),
            Embedder,
            Collection,
            TestTools.Clock(),
            NullLogger<GuideIngestionService>.Instance);

        // Bag-of-words scores are lower than real embeddings, so the relevance threshold is relaxed.
        Search = new GuideSearchTool(Embedder, Collection, Options.Create(new KnowledgeOptions { MinRelevanceScore = 0.1 }),
            NullLogger<GuideSearchTool>.Instance);

        Citations = new GuideCitations(Collection);
        Queue = new GuideIngestionQueue(TestTools.Clock());
    }

    public FakeHttpMessageHandler Http { get; } = new();

    public FakeEmbeddingGenerator Embedder { get; } = new();

    public VectorStoreCollection<string, GuideChunk> Collection { get; }

    public GuideIngestionService Ingestion { get; }

    public GuideSearchTool Search { get; }

    public GuideCitations Citations { get; }

    public GuideIngestionQueue Queue { get; }

    public async Task<IngestionResult> IngestAsync(string title = "Jaipur", string text = JaipurGuide, long revision = 1, bool force = false)
    {
        Http.Respond("/w/api.php", WikiPage(title, text, revision));
        return (await Ingestion.IngestAsync(title, CancellationToken.None, force))!;
    }

    public static string WikiPage(string title, string extract, long revision = 1) => JsonSerializer.Serialize(new
    {
        query = new { pages = new[] { new { title, fullurl = $"https://en.wikivoyage.org/wiki/{title}", extract, lastrevid = revision, missing = false } } },
    });
}
