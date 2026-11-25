using Microsoft.EntityFrameworkCore;
using TravelPlanner.Api.Data;

namespace TravelPlanner.Api.Users;

public sealed record DeletedUserData(int Conversations, int Messages, int Memories, int Trips);

// "Right to be forgotten": removes everything stored for a user in one call.
public sealed class UserDataService(AppDbContext db)
{
    public async Task<DeletedUserData> DeleteAllAsync(UserId user, CancellationToken cancellationToken)
    {
        var threads = await db.Threads.Where(t => t.UserId == user.Value).ToListAsync(cancellationToken);
        var threadIds = threads.Select(t => t.Id).ToList();
        // Deleted explicitly rather than relying on the database cascade, so every provider behaves the same.
        var messages = await db.Messages.Where(m => threadIds.Contains(m.ThreadId)).ToListAsync(cancellationToken);
        var memories = await db.Memories.Where(m => m.UserId == user.Value).ToListAsync(cancellationToken);
        var trips = await db.Trips.Where(t => t.UserId == user.Value).ToListAsync(cancellationToken);

        db.Messages.RemoveRange(messages);
        db.Threads.RemoveRange(threads);
        db.Memories.RemoveRange(memories);
        db.Trips.RemoveRange(trips);
        await db.SaveChangesAsync(cancellationToken);

        return new DeletedUserData(threads.Count, messages.Count, memories.Count, trips.Count);
    }
}

public static class UserDataEndpoints
{
    public static IEndpointRouteBuilder MapUserDataEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapDelete("/api/me/data", (UserId user, UserDataService service, CancellationToken ct) => service.DeleteAllAsync(user, ct))
            .WithTags("Users")
            .WithSummary("Delete all conversations, memories and trips of the current user");
        return app;
    }
}
