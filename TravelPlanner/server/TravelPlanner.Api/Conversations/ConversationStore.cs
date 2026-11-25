using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using TravelPlanner.Api.Data;
using TravelPlanner.Api.Users;

namespace TravelPlanner.Api.Conversations;

public sealed record ConversationContext(string? Summary, List<ChatMessage> Messages);

// Every read is filtered by the owner, so one user can never load another user's thread.
public sealed class ConversationStore(AppDbContext db, TimeProvider timeProvider, IOptions<ConversationOptions> options)
{
    public const int MaxTitleLength = 60;

    public Task<ConversationThread?> FindAsync(UserId user, Guid threadId, CancellationToken cancellationToken) =>
        db.Threads.FirstOrDefaultAsync(t => t.Id == threadId && t.UserId == user.Value, cancellationToken);

    // Not saved until the first message is added, so failed first requests leave no empty threads behind.
    public ConversationThread StartThread(UserId user, string firstMessage)
    {
        var now = timeProvider.GetUtcNow();
        var title = firstMessage.ReplaceLineEndings(" ").Trim();
        return new ConversationThread
        {
            Id = Guid.NewGuid(),
            UserId = user.Value,
            Title = title.Length > MaxTitleLength ? title[..(MaxTitleLength - 1)] + "…" : title,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public async Task<ConversationContext> GetContextAsync(ConversationThread thread, CancellationToken cancellationToken)
    {
        var messages = await db.Messages
            .Where(m => m.ThreadId == thread.Id)
            .OrderBy(m => m.Id)
            .Skip(thread.SummarizedMessageCount)
            .Select(m => new { m.Role, m.Content })
            .ToListAsync(cancellationToken);

        return new ConversationContext(
            thread.Summary,
            [.. messages.TakeLast(options.Value.MaxContextMessages).Select(m => new ChatMessage(ToChatRole(m.Role), m.Content))]);
    }

    public async Task AddMessageAsync(ConversationThread thread, string role, string content, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        if (db.Entry(thread).State == EntityState.Detached)
        {
            db.Threads.Add(thread);
        }

        thread.UpdatedAt = now;
        db.Messages.Add(new ConversationMessage { ThreadId = thread.Id, Role = role, Content = content, CreatedAt = now });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ThreadSummaryDto>> ListAsync(UserId user, CancellationToken cancellationToken) =>
        await db.Threads
            .Where(t => t.UserId == user.Value)
            .OrderByDescending(t => t.UpdatedAt)
            .Take(50)
            .Select(t => new ThreadSummaryDto(t.Id, t.Title, t.UpdatedAt))
            .ToListAsync(cancellationToken);

    public async Task<ThreadDto?> GetAsync(UserId user, Guid threadId, CancellationToken cancellationToken)
    {
        var thread = await db.Threads
            .Where(t => t.Id == threadId && t.UserId == user.Value)
            .Include(t => t.Messages.OrderBy(m => m.Id))
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

        return thread is null
            ? null
            : new ThreadDto(thread.Id, thread.Title, [.. thread.Messages.Select(m => new ThreadMessageDto(m.Role, m.Content))]);
    }

    public async Task<bool> DeleteAsync(UserId user, Guid threadId, CancellationToken cancellationToken)
    {
        var thread = await FindAsync(user, threadId, cancellationToken);
        if (thread is null)
        {
            return false;
        }

        db.Threads.Remove(thread);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    internal static ChatRole ToChatRole(string role) => role == ConversationRoles.User ? ChatRole.User : ChatRole.Assistant;
}

public static class ConversationRoles
{
    public const string User = "user";
    public const string Assistant = "assistant";
}

public sealed record ThreadSummaryDto(Guid Id, string Title, DateTimeOffset UpdatedAt);

public sealed record ThreadDto(Guid Id, string Title, IReadOnlyList<ThreadMessageDto> Messages);

public sealed record ThreadMessageDto(string Role, string Content);
