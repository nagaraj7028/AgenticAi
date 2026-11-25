namespace TravelPlanner.Api.Users;

// Anonymous per-browser identity until real authentication (Phase 9). Bound from the X-User-Id header;
// minimal APIs return 400 automatically when BindAsync returns null (missing or not a GUID).
public sealed record UserId(Guid Value)
{
    public const string HeaderName = "X-User-Id";

    public static ValueTask<UserId?> BindAsync(HttpContext context) =>
        ValueTask.FromResult(
            Guid.TryParse(context.Request.Headers[HeaderName], out var id) && id != Guid.Empty ? new UserId(id) : null);
}
