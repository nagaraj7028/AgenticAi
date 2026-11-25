using System.ComponentModel.DataAnnotations;

namespace TravelPlanner.Api.Chat;

// The server owns the history: the client only sends the new message (and which thread it belongs to).
public sealed record ChatRequest(
    Guid? ThreadId,
    [Required, StringLength(8000)] string Message);
