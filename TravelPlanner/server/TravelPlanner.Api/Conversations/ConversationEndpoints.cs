using TravelPlanner.Api.Users;

namespace TravelPlanner.Api.Conversations;

public static class ConversationEndpoints
{
    public static IServiceCollection AddConversations(this IServiceCollection services)
    {
        services.AddOptions<ConversationOptions>()
            .BindConfiguration(ConversationOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => o.KeepRecentMessages < o.SummarizeAfterMessages,
                "Conversations:KeepRecentMessages must be less than SummarizeAfterMessages.")
            .ValidateOnStart();

        services.AddScoped<ConversationStore>();
        services.AddScoped<ConversationSummarizer>();
        services.AddSingleton<ConversationJobQueue>();
        services.AddHostedService<ConversationJobService>();
        services.AddScoped<ConversationRetention>();
        services.AddHostedService<ConversationRetentionService>();
        return services;
    }

    public static IEndpointRouteBuilder MapConversationEndpoints(this IEndpointRouteBuilder app)
    {
        var threads = app.MapGroup("/api/threads").WithTags("Conversations");

        threads.MapGet("/", (UserId user, ConversationStore store, CancellationToken ct) => store.ListAsync(user, ct));

        threads.MapGet("/{id:guid}", async (Guid id, UserId user, ConversationStore store, CancellationToken ct) =>
            await store.GetAsync(user, id, ct) is { } thread ? Results.Ok(thread) : Results.NotFound());

        threads.MapDelete("/{id:guid}", async (Guid id, UserId user, ConversationStore store, CancellationToken ct) =>
            await store.DeleteAsync(user, id, ct) ? Results.NoContent() : Results.NotFound());

        return app;
    }
}
