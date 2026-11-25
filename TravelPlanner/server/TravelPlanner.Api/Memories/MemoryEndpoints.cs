using TravelPlanner.Api.Users;

namespace TravelPlanner.Api.Memories;

public static class MemoryEndpoints
{
    public static IServiceCollection AddMemories(this IServiceCollection services)
    {
        services.AddScoped<MemoryStore>();
        services.AddScoped<MemoryExtractor>();
        return services;
    }

    public static IEndpointRouteBuilder MapMemoryEndpoints(this IEndpointRouteBuilder app)
    {
        var memories = app.MapGroup("/api/memories").WithTags("Memories");

        memories.MapGet("/", (UserId user, MemoryStore store, CancellationToken ct) => store.ListAsync(user, ct));

        memories.MapDelete("/{id:guid}", async (Guid id, UserId user, MemoryStore store, CancellationToken ct) =>
            await store.DeleteAsync(user, id, ct) ? Results.NoContent() : Results.NotFound());

        memories.MapDelete("/", async (UserId user, MemoryStore store, CancellationToken ct) =>
        {
            await store.DeleteAllAsync(user, ct);
            return Results.NoContent();
        });

        return app;
    }
}
