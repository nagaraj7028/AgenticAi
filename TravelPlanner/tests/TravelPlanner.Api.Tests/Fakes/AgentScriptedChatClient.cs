using Microsoft.Extensions.AI;

namespace TravelPlanner.Api.Tests.Fakes;

// Scripted model for several agents running concurrently: picks the script whose key appears in the system prompt.
public sealed class AgentScriptedChatClient : IChatClient
{
    private readonly List<(string Key, Queue<Func<ChatResponse>> Script)> routes = [];
    private readonly Lock gate = new();

    public List<(string Route, List<ChatMessage> Messages, ChatOptions? Options)> Calls { get; } = [];

    public AgentScriptedChatClient Route(string systemPromptContains, params ChatResponse[] responses) =>
        Add(systemPromptContains, [.. responses.Select(r => (Func<ChatResponse>)(() => r))]);

    public AgentScriptedChatClient Fail(string systemPromptContains) =>
        Add(systemPromptContains, [() => throw new HttpRequestException("model unavailable")]);

    public List<(string Route, List<ChatMessage> Messages, ChatOptions? Options)> CallsTo(string route)
    {
        lock (gate)
        {
            return [.. Calls.Where(c => c.Route == route)];
        }
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        List<ChatMessage> list = [.. messages];
        var system = list.FirstOrDefault(m => m.Role == ChatRole.System)?.Text ?? "";
        Func<ChatResponse> next;
        lock (gate)
        {
            var (key, script) = routes.First(r => system.Contains(r.Key, StringComparison.Ordinal));
            Calls.Add((key, list, options));
            next = script.Dequeue();
        }

        return Task.FromResult(next());
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private AgentScriptedChatClient Add(string key, List<Func<ChatResponse>> script)
    {
        routes.Add((key, new Queue<Func<ChatResponse>>(script)));
        return this;
    }
}
