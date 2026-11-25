using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TravelPlanner.Api.Data;

namespace TravelPlanner.Api.Conversations;

// Data minimisation: conversations nobody has touched for Conversations:RetentionDays are deleted.
// Memories and trips are kept, because users see and manage them directly.
public sealed class ConversationRetention(AppDbContext db, TimeProvider timeProvider, IOptions<ConversationOptions> options)
{
    private const int BatchSize = 500;

    public async Task<int> DeleteInactiveAsync(CancellationToken cancellationToken)
    {
        if (options.Value.RetentionDays <= 0)
        {
            return 0;
        }

        var cutoff = timeProvider.GetUtcNow().AddDays(-options.Value.RetentionDays);
        var deleted = 0;
        while (true)
        {
            var threads = await db.Threads
                .Where(t => t.UpdatedAt < cutoff)
                .OrderBy(t => t.UpdatedAt)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (threads.Count == 0)
            {
                return deleted;
            }

            var ids = threads.Select(t => t.Id).ToList();
            db.Messages.RemoveRange(await db.Messages.Where(m => ids.Contains(m.ThreadId)).ToListAsync(cancellationToken));
            db.Threads.RemoveRange(threads);
            await db.SaveChangesAsync(cancellationToken);
            deleted += threads.Count;
        }
    }
}

public sealed class ConversationRetentionService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<ConversationRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(24), timeProvider);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<ConversationRetention>().DeleteInactiveAsync(stoppingToken);
                if (deleted > 0)
                {
                    logger.LogInformation("Retention deleted {Count} inactive conversations", deleted);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Conversation retention run failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
