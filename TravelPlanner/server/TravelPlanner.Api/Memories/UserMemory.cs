namespace TravelPlanner.Api.Memories;

// A lasting fact about the user, learned from chats (e.g. "Is vegetarian"). Survives across conversations.
public sealed class UserMemory
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Text { get; set; } = "";

    public string Category { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public static class MemoryCategories
{
    public const string Preference = "preference";
    public const string Profile = "profile";
    public const string Need = "need";

    public static string Normalize(string? category, string fallback = Preference) =>
        category?.Trim().ToLowerInvariant() is Preference or Profile or Need ? category.Trim().ToLowerInvariant() : fallback;
}
