using System.Diagnostics;
using System.Threading.Channels;
using TravelPlanner.Api.Memories;
using TravelPlanner.Api.Observability;

namespace TravelPlanner.Api.Conversations;

// Work done after the reply has been sent (summaries, memory extraction), so the user never waits for it.
public sealed class ConversationJobQueue
{
    private readonly Channel<Guid> channel = Channel.CreateBounded<Guid>(
        new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    // Best effort: if the queue is full, the next message in the thread will request it again.
    public void Enqueue(Guid threadId) => channel.Writer.TryWrite(threadId);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken cancellationToken) =>
        channel.Reader.ReadAllAsync(cancellationToken);
}

public sealed class ConversationJobService(
    ConversationJobQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<ConversationJobService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var threadId in queue.ReadAllAsync(stoppingToken))
        {
            // Both jobs track their own progress on the thread, so a failure is retried after the next message.
            await RunAsync("summarize", threadId, (sp, ct) => sp.GetRequiredService<ConversationSummarizer>().SummarizeIfNeededAsync(threadId, ct), stoppingToken);
            await RunAsync("extract_memories", threadId, (sp, ct) => sp.GetRequiredService<MemoryExtractor>().ExtractAsync(threadId, ct), stoppingToken);
        }
    }

    private async Task RunAsync<T>(
        string jobName,
        Guid threadId,
        Func<IServiceProvider, CancellationToken, Task<T>> job,
        CancellationToken stoppingToken)
    {
        try
        {
            // Background work has no incoming request, so each job starts its own trace.
            using var activity = Telemetry.Source.StartActivity($"job {jobName}", ActivityKind.Internal, parentContext: default)
                ?.SetTag("travelplanner.thread.id", threadId.ToString());
            // DbContext is scoped, so each job gets its own scope.
            await using var scope = scopeFactory.CreateAsyncScope();
            await job(scope.ServiceProvider, stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Job {Job} for thread {ThreadId} failed", jobName, threadId);
        }
    }
}
