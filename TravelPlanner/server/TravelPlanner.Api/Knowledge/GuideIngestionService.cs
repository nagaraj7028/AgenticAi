using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using TravelPlanner.Api.Guardrails;

namespace TravelPlanner.Api.Knowledge;

public sealed record IngestionResult(
    string Destination,
    string Title,
    string SourceUrl,
    long RevisionId,
    int Chunks,
    int Embedded,
    int Unchanged,
    int Removed,
    bool UpToDate = false);

// Load -> chunk -> embed -> store. Idempotent at two levels: an unedited guide (same revision) is skipped
// without downloading it, and within an edited guide only new or changed chunks are embedded.
public sealed class GuideIngestionService(
    WikivoyageClient source,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    VectorStoreCollection<string, GuideChunk> collection,
    TimeProvider timeProvider,
    ILogger<GuideIngestionService> logger)
{
    private const int EmbeddingBatchSize = 20;
    private const int MaxEmbeddingAttempts = 4;

    // Gemini's free tier counts every text as a request (100/minute), so wait out the window on 429.
    private static readonly TimeSpan RateLimitDelay = TimeSpan.FromSeconds(60);

    public async Task<IngestionResult?> IngestAsync(string destination, CancellationToken cancellationToken, bool force = false)
    {
        var key = GuideChunk.NormalizeDestination(destination);
        var stored = await LoadAsync(key, includeVectors: false, cancellationToken);

        if (!force && stored.Count > 0)
        {
            var revision = await source.GetRevisionAsync(destination, cancellationToken);
            var first = stored.Values.First();
            if (revision is not null && stored.Values.All(c => c.RevisionId == revision))
            {
                logger.LogInformation("Guide for {Destination} is up to date (revision {Revision})", key, revision);
                return new IngestionResult(key, first.Title, first.SourceUrl.Split('#')[0], revision.Value, stored.Count, 0, stored.Count, 0, UpToDate: true);
            }
        }

        var document = await source.GetAsync(destination, cancellationToken);
        if (document is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        var drafts = GuideChunker.Split(document.Text).ToList();
        // Indirect prompt injection: guide text is written by the public, so drop chunks that try to instruct the model.
        var unsafeDrafts = drafts.RemoveAll(d => PromptInjectionGuard.LooksLikeInjection(d.Text));
        if (unsafeDrafts > 0)
        {
            logger.LogWarning("Skipped {Count} guide chunk(s) for {Destination} that look like prompt injection", unsafeDrafts, key);
        }

        var chunks = drafts
            .Select(draft => new GuideChunk
            {
                Id = $"{key}-{ShortHash($"{draft.Section}\n{draft.Text}")}",
                Destination = key,
                Title = document.Title,
                Section = draft.Section,
                Text = draft.Text,
                SourceUrl = $"{document.Url}#{TopLevelAnchor(draft.Section)}",
                RevisionId = document.RevisionId,
                RetrievedAt = now,
            })
            .DistinctBy(c => c.Id)
            .ToList();

        // Unchanged text keeps its id, so reuse its stored vector instead of paying to embed it again.
        var storedWithVectors = await LoadAsync(key, includeVectors: true, cancellationToken);
        var toEmbed = new List<GuideChunk>();
        foreach (var chunk in chunks)
        {
            if (storedWithVectors.TryGetValue(chunk.Id, out var existing) && !existing.Embedding.IsEmpty)
            {
                chunk.Embedding = existing.Embedding;
            }
            else
            {
                toEmbed.Add(chunk);
            }
        }

        foreach (var batch in toEmbed.Chunk(EmbeddingBatchSize))
        {
            var embeddings = await EmbedWithBackoffAsync(batch.Select(c => c.EmbeddingText), cancellationToken);
            for (var i = 0; i < batch.Length; i++)
            {
                batch[i].Embedding = embeddings[i].Vector;
            }
        }

        // Upsert everything so every chunk carries the new revision and retrieval time.
        await collection.UpsertAsync(chunks, cancellationToken);

        var stale = storedWithVectors.Keys.Except(chunks.Select(c => c.Id)).ToList();
        if (stale.Count > 0)
        {
            await collection.DeleteAsync(stale, cancellationToken);
        }

        var result = new IngestionResult(key, document.Title, document.Url, document.RevisionId,
            chunks.Count, toEmbed.Count, chunks.Count - toEmbed.Count, stale.Count);
        logger.LogInformation("Ingested guide {@Result}", result);
        return result;
    }

    public async Task<IReadOnlyList<string>> GetStoredDestinationsAsync(CancellationToken cancellationToken)
    {
        var destinations = new HashSet<string>();
        await foreach (var chunk in collection.GetAsync(c => c.Destination != "", top: 100_000, cancellationToken: cancellationToken))
        {
            destinations.Add(chunk.Destination);
        }

        return [.. destinations];
    }

    private async Task<Dictionary<string, GuideChunk>> LoadAsync(string key, bool includeVectors, CancellationToken cancellationToken)
    {
        var chunks = new Dictionary<string, GuideChunk>();
        var options = new FilteredRecordRetrievalOptions<GuideChunk> { IncludeVectors = includeVectors };
        await foreach (var chunk in collection.GetAsync(c => c.Destination == key, top: 10_000, options, cancellationToken))
        {
            chunks[chunk.Id] = chunk;
        }

        return chunks;
    }

    private async Task<GeneratedEmbeddings<Embedding<float>>> EmbedWithBackoffAsync(
        IEnumerable<string> texts,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await embedder.GenerateAsync(texts, cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (attempt < MaxEmbeddingAttempts && IsRateLimited(ex))
            {
                logger.LogInformation("Embedding rate limit reached; retrying in {Seconds}s", RateLimitDelay.TotalSeconds);
                await Task.Delay(RateLimitDelay, timeProvider, cancellationToken);
            }
        }
    }

    // Per-minute limits clear after a short wait; a daily quota does not, so retrying would only waste time.
    private static bool IsRateLimited(Exception ex) => ex switch
    {
        Google.GenAI.ApiException e => e.StatusCode == 429 && !e.Message.Contains("per day", StringComparison.OrdinalIgnoreCase),
        System.ClientModel.ClientResultException e => e.Status == 429,
        _ => false,
    };

    private static string ShortHash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..10];

    // Wikivoyage section anchors use underscores, e.g. #Get_around.
    private static string TopLevelAnchor(string section) =>
        Uri.EscapeDataString(section.Split(" > ")[0].Replace(' ', '_'));
}
