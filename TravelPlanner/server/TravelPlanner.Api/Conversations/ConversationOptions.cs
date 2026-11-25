using System.ComponentModel.DataAnnotations;

namespace TravelPlanner.Api.Conversations;

public sealed class ConversationOptions
{
    public const string SectionName = "Conversations";

    // The newest messages are always sent to the model word for word.
    [Range(2, 100)]
    public int KeepRecentMessages { get; set; } = 10;

    // Older messages are folded into the summary once this many are unsummarized.
    [Range(4, 200)]
    public int SummarizeAfterMessages { get; set; } = 20;

    // Hard cap if summarization is failing, so the prompt can't grow without limit.
    [Range(4, 200)]
    public int MaxContextMessages { get; set; } = 30;

    // Conversations untouched for this many days are deleted; 0 keeps them forever.
    [Range(0, 3650)]
    public int RetentionDays { get; set; } = 90;
}
