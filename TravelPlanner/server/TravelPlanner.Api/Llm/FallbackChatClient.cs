using System.ClientModel;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using TravelPlanner.Api.Observability;

namespace TravelPlanner.Api.Llm;

// Switches to a second model when the primary is overloaded (503) or rate limited (429).
public sealed class FallbackChatClient(IChatClient primary, IChatClient fallback, ILogger<FallbackChatClient> logger)
    : DelegatingChatClient(primary)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception ex) when (IsTransient(ex))
        {
            logger.LogWarning("Primary model failed with {Error}; using fallback model", ex.Message);
            Telemetry.ModelFallbacks.Add(1);
            return await fallback.GetResponseAsync(messages, options, cancellationToken);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var useFallback = false;

        await using (var updates = base.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken))
        {
            bool hasUpdate;
            try
            {
                hasUpdate = await updates.MoveNextAsync();
            }
            catch (Exception ex) when (IsTransient(ex))
            {
                // Safe to switch only before anything has been streamed to the caller.
                logger.LogWarning("Primary model failed with {Error}; using fallback model", ex.Message);
                Telemetry.ModelFallbacks.Add(1);
                useFallback = true;
                hasUpdate = false;
            }

            while (hasUpdate)
            {
                yield return updates.Current;
                hasUpdate = await updates.MoveNextAsync();
            }
        }

        if (useFallback)
        {
            await foreach (var update in fallback.GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                yield return update;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            fallback.Dispose();
        }

        base.Dispose(disposing);
    }

    private static bool IsTransient(Exception ex) => (ex switch
    {
        ClientResultException e => e.Status,
        Google.GenAI.ApiException e => e.StatusCode,
        _ => 0,
    }) is 429 or 500 or 502 or 503 or 504;
}
