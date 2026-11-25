using System.Text;
using Microsoft.Extensions.AI;
using TravelPlanner.Api.Conversations;
using TravelPlanner.Api.Guardrails;
using TravelPlanner.Api.Http;
using TravelPlanner.Api.Memories;
using TravelPlanner.Api.Users;

namespace TravelPlanner.Api.Chat;

public static class ChatEndpoints
{
    public const string ThreadIdHeader = "X-Thread-Id";

    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/chat", StreamChatAsync)
            .WithTags("Chat")
            .WithSummary("Send a message; the reply streams as plain text and X-Thread-Id names the conversation")
            .RequireRateLimiting(RateLimiting.AiPolicy);
        return app;
    }

    // cancellationToken is HttpContext.RequestAborted: the model call stops if the browser disconnects.
    private static async Task<IResult> StreamChatAsync(
        ChatRequest request,
        UserId user,
        ChatService chatService,
        ConversationStore store,
        MemoryStore memories,
        ConversationJobQueue jobs,
        ChatInputGuard inputGuard,
        HttpResponse response,
        ILogger<ChatService> logger,
        CancellationToken cancellationToken)
    {
        var check = await inputGuard.CheckAsync(request.Message, cancellationToken);
        switch (check.Decision)
        {
            case InputDecision.Block:
                logger.LogWarning("Input guardrail blocked a chat message ({Category}) from user {UserId}", check.Category, user.Value);
                return TypedResults.Problem(detail: check.Message, statusCode: StatusCodes.Status400BadRequest);
            case InputDecision.Support:
                // Answered with fixed, vetted text instead of the model; not stored.
                logger.LogWarning("Input guardrail answered a {Category} message with support resources", check.Category);
                return TypedResults.Text(check.Message, "text/plain; charset=utf-8");
        }

        // From here on only the redacted text is used: it's what the model sees and what gets stored.
        var message = check.Text;
        var thread = request.ThreadId is { } threadId
            ? await store.FindAsync(user, threadId, cancellationToken)
            : store.StartThread(user, message);
        if (thread is null)
        {
            return TypedResults.Problem(detail: "Conversation not found.", statusCode: StatusCodes.Status404NotFound);
        }

        var context = await store.GetContextAsync(thread, cancellationToken);
        context.Messages.Add(new ChatMessage(ChatRole.User, message));
        var memory = await memories.GetContextAsync(user, cancellationToken);

        await using var tokens = chatService
            .StreamReplyAsync(memory, context.Summary, context.Messages, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        bool hasToken;
        try
        {
            // Wait for the first token before sending headers, so model failures can still return a 503.
            hasToken = await tokens.MoveNextAsync();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Chat model call failed");
            return TypedResults.Problem(
                detail: "The AI model is unavailable. Please try again.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        // Saved only once the model has answered, so a failed attempt can simply be retried.
        await store.AddMessageAsync(thread, ConversationRoles.User, message, cancellationToken);

        response.ContentType = "text/plain; charset=utf-8";
        response.Headers.CacheControl = "no-cache";
        response.Headers[ThreadIdHeader] = thread.Id.ToString();

        var reply = new StringBuilder();
        try
        {
            while (hasToken)
            {
                reply.Append(tokens.Current);
                await response.WriteAsync(tokens.Current, cancellationToken);
                await response.Body.FlushAsync(cancellationToken);
                hasToken = await tokens.MoveNextAsync();
            }
        }
        catch (Exception ex)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Chat streaming failed mid-response");
            }
        }

        // Keep partial replies too (stopped or failed mid-way), so the history matches what the user saw.
        // CancellationToken.None: the request token is already cancelled if the browser disconnected.
        if (reply.Length > 0)
        {
            await store.AddMessageAsync(thread, ConversationRoles.Assistant, PiiRedactor.Redact(reply.ToString()), CancellationToken.None);
            jobs.Enqueue(thread.Id);
        }

        return Results.Empty;
    }
}
