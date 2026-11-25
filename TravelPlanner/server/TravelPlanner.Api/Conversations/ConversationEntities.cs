namespace TravelPlanner.Api.Conversations;

public sealed class ConversationThread
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Title { get; set; } = "";

    // Rolling summary of the oldest messages, so long conversations stay within the model's context budget.
    public string? Summary { get; set; }

    // How many of the oldest messages are covered by Summary (and no longer sent to the model verbatim).
    public int SummarizedMessageCount { get; set; }

    // Messages up to this id have been scanned for long-term memories.
    public long LastMemoryScanMessageId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<ConversationMessage> Messages { get; set; } = [];
}

public sealed class ConversationMessage
{
    public long Id { get; set; }

    public Guid ThreadId { get; set; }

    public string Role { get; set; } = "";

    public string Content { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }
}
