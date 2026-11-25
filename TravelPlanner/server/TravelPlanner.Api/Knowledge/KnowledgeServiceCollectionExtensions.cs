using Microsoft.Extensions.Options;
using Microsoft.Extensions.VectorData;
using Microsoft.SemanticKernel.Connectors.InMemory;
using Microsoft.SemanticKernel.Connectors.PgVector;
using TravelPlanner.Api.Data;
using TravelPlanner.Api.Tools;

namespace TravelPlanner.Api.Knowledge;

public sealed class KnowledgeOptions
{
    public const string SectionName = "Knowledge";

    // Checked at startup and on every refresh; cheap when nothing changed (revision check only).
    public string[] PreloadDestinations { get; set; } = [];

    // How often stored guides are re-checked against Wikivoyage.
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromHours(24);

    // Below this cosine similarity a chunk is usually off-topic. Measured with RetrievalEvaluationTests
    // (gemini-embedding-001): the lowest correct top hit scored 0.53.
    [System.ComponentModel.DataAnnotations.Range(0.0, 1.0)]
    public double MinRelevanceScore { get; set; } = 0.50;
}

public static class KnowledgeServiceCollectionExtensions
{
    public const string CollectionName = "travel_guides";

    public static IServiceCollection AddKnowledge(this IServiceCollection services)
    {
        services.AddOptions<KnowledgeOptions>()
            .BindConfiguration(KnowledgeOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => o.RefreshInterval >= TimeSpan.FromMinutes(1), "Knowledge:RefreshInterval must be at least 1 minute.")
            .ValidateOnStart();

        services.AddHttpClient(WikivoyageClient.HttpClientName, c =>
            {
                c.BaseAddress = new Uri("https://en.wikivoyage.org/");
                c.DefaultRequestHeaders.UserAgent.ParseAdd("TravelPlannerAgent/0.1 (learning project)");
            })
            .AddStandardResilienceHandler(ToolHttpClients.ConfigureResilience);

        // Postgres + pgvector when a connection string is configured, otherwise in-memory (lost on restart).
        // Callers only see VectorStore, so nothing else changes between the two.
        services.AddSingleton<VectorStore>(sp =>
        {
            var connectionString = sp.GetRequiredService<IConfiguration>()
                .GetConnectionString(DataServiceCollectionExtensions.ConnectionStringName);
            return string.IsNullOrWhiteSpace(connectionString)
                ? new InMemoryVectorStore()
                : new PostgresVectorStore(connectionString);
        });
        services.AddSingleton(sp => sp.GetRequiredService<VectorStore>().GetCollection<string, GuideChunk>(CollectionName));

        services.AddSingleton<WikivoyageClient>();
        services.AddSingleton<GuideIngestionService>();
        services.AddSingleton<GuideIngestionQueue>();
        services.AddSingleton<GuideSearchTool>();
        services.AddSingleton<GuideCitations>();
        services.AddHostedService<GuideRefreshService>();

        return services;
    }

    public static async Task InitializeKnowledgeAsync(this IServiceProvider services)
    {
        var store = services.GetRequiredService<VectorStore>();
        var logger = services.GetRequiredService<ILogger<GuideChunk>>();
        try
        {
            await services.GetRequiredService<VectorStoreCollection<string, GuideChunk>>().EnsureCollectionExistsAsync();
            logger.LogInformation("Guide vector store: {Store}", store.GetType().Name);
        }
        catch (Exception ex) when (store is PostgresVectorStore)
        {
            throw new InvalidOperationException(
                "Cannot reach the Postgres vector store. Start it with 'docker compose up -d', or remove " +
                $"ConnectionStrings:{DataServiceCollectionExtensions.ConnectionStringName} to use the in-memory store.", ex);
        }
    }
}

// Runs all ingestion one at a time: startup preload, scheduled refresh, and guides requested on first use.
public sealed class GuideRefreshService(
    GuideIngestionService ingestion,
    GuideIngestionQueue queue,
    IOptions<KnowledgeOptions> options,
    TimeProvider timeProvider,
    ILogger<GuideRefreshService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var schedule = ScheduleRefreshesAsync(stoppingToken);

        await foreach (var destination in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                if (await ingestion.IngestAsync(destination, stoppingToken) is null)
                {
                    logger.LogWarning("No Wikivoyage guide found for {Destination}", destination);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Ingesting guide for {Destination} failed", destination);
            }
        }

        await schedule;
    }

    private async Task ScheduleRefreshesAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.RefreshInterval, timeProvider);
        do
        {
            try
            {
                var stored = await ingestion.GetStoredDestinationsAsync(stoppingToken);
                foreach (var destination in options.Value.PreloadDestinations.Concat(stored).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    queue.EnqueueRefresh(destination);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Scheduling guide refresh failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
