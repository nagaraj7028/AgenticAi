using System.Collections.Concurrent;
using System.Threading.Channels;

namespace TravelPlanner.Api.Knowledge;

// Hands ingestion work to the background worker so requests never wait for it.
public sealed class GuideIngestionQueue(TimeProvider timeProvider)
{
    // Stops a stream of requests for the same (or non-existent) destination from hammering Wikivoyage.
    private static readonly TimeSpan OnDemandCooldown = TimeSpan.FromHours(1);

    private readonly Channel<string> _channel = Channel.CreateBounded<string>(
        new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropWrite });

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastRequested = new();

    // For guides missing at request time: ingested in the background, available on the next request.
    public bool TryEnqueueOnDemand(string destination)
    {
        var key = GuideChunk.NormalizeDestination(destination);
        var now = timeProvider.GetUtcNow();
        if (_lastRequested.TryGetValue(key, out var last) && now - last < OnDemandCooldown)
        {
            return false;
        }

        _lastRequested[key] = now;
        return _channel.Writer.TryWrite(destination);
    }

    public void EnqueueRefresh(string destination) => _channel.Writer.TryWrite(destination);

    public IAsyncEnumerable<string> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}
