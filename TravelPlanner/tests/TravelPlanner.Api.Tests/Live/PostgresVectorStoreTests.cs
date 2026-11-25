using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;
using Microsoft.SemanticKernel.Connectors.PgVector;
using TravelPlanner.Api.Knowledge;
using TravelPlanner.Api.Tests.Fakes;

namespace TravelPlanner.Api.Tests.Live;

public sealed class PostgresFactAttribute : FactAttribute
{
    public const string ConnectionStringVariable = "TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionStringVariable)))
        {
            Skip = $"Needs Postgres + pgvector. Run 'docker compose up -d' and set {ConnectionStringVariable} to its connection string.";
        }
    }
}

// Same ingestion/search code as production, against a real pgvector database (fake embeddings, fake Wikivoyage).
public sealed class PostgresVectorStoreTests : IAsyncLifetime
{
    private readonly PostgresVectorStore _store = new(Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionStringVariable) ?? "");
    private readonly VectorStoreCollection<string, GuideChunk> _collection;

    public PostgresVectorStoreTests()
    {
        // Unique table per run so tests never touch the app's real guides.
        _collection = _store.GetCollection<string, GuideChunk>($"test_guides_{Guid.NewGuid():N}");
    }

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionStringVariable) is not null)
        {
            await _collection.EnsureCollectionExistsAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (Environment.GetEnvironmentVariable(PostgresFactAttribute.ConnectionStringVariable) is not null)
        {
            await _collection.EnsureCollectionDeletedAsync();
        }

        _store.Dispose();
    }

    [PostgresFact]
    public async Task Ingests_searches_and_skips_unchanged_revisions_in_pgvector()
    {
        var http = new FakeHttpMessageHandler().Respond("/w/api.php", TestKnowledge.WikiPage("Jaipur", TestKnowledge.JaipurGuide, revision: 42));
        var embedder = new FakeEmbeddingGenerator();
        var ingestion = new GuideIngestionService(new WikivoyageClient(new FakeHttpClientFactory(http)), embedder, _collection,
            TimeProvider.System, NullLogger<GuideIngestionService>.Instance);
        var search = new GuideSearchTool(embedder, _collection, Options.Create(new KnowledgeOptions { MinRelevanceScore = 0.1 }),
            NullLogger<GuideSearchTool>.Instance);

        var first = await ingestion.IngestAsync("Jaipur", CancellationToken.None);
        var second = await ingestion.IngestAsync("Jaipur", CancellationToken.None);
        var result = await search.SearchTravelGuides("Jaipur", "autorickshaws fare prepaid booth");

        Assert.Equal((4, 4), (first!.Chunks, first.Embedded));
        Assert.True(second!.UpToDate);
        Assert.Equal("Get around > By autorickshaw", result.Snippets[0].Section);
        Assert.Equal(["jaipur"], await ingestion.GetStoredDestinationsAsync(CancellationToken.None));
    }
}
