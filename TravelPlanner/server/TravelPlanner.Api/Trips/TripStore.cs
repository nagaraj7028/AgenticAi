using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlanner.Api.Data;
using TravelPlanner.Api.Planning;
using TravelPlanner.Api.Users;

namespace TravelPlanner.Api.Trips;

public sealed record TripSummaryDto(
    Guid Id,
    string Destination,
    int Days,
    DateOnly? StartDate,
    decimal TotalEstimatedCost,
    string Currency,
    DateTimeOffset CreatedAt);

public sealed class TripStore(AppDbContext db, TimeProvider timeProvider)
{
    public async Task<Guid> SaveAsync(UserId user, Itinerary itinerary, DateOnly? startDate, CancellationToken cancellationToken)
    {
        var trip = new SavedTrip
        {
            Id = Guid.NewGuid(),
            UserId = user.Value,
            Destination = itinerary.Destination,
            Days = itinerary.Days.Count,
            StartDate = startDate,
            TotalEstimatedCost = itinerary.TotalEstimatedCost,
            Currency = itinerary.Currency,
            CreatedAt = timeProvider.GetUtcNow(),
            Itinerary = JsonSerializer.Serialize(itinerary, JsonSerializerOptions.Web),
        };
        db.Trips.Add(trip);
        await db.SaveChangesAsync(cancellationToken);
        return trip.Id;
    }

    public async Task<IReadOnlyList<TripSummaryDto>> ListAsync(UserId user, CancellationToken cancellationToken) =>
        await db.Trips
            .Where(t => t.UserId == user.Value)
            .OrderByDescending(t => t.CreatedAt)
            .Take(50)
            .Select(t => new TripSummaryDto(t.Id, t.Destination, t.Days, t.StartDate, t.TotalEstimatedCost, t.Currency, t.CreatedAt))
            .ToListAsync(cancellationToken);

    public async Task<Itinerary?> GetAsync(UserId user, Guid id, CancellationToken cancellationToken)
    {
        var json = await db.Trips
            .Where(t => t.Id == id && t.UserId == user.Value)
            .Select(t => t.Itinerary)
            .FirstOrDefaultAsync(cancellationToken);

        return json is null ? null : JsonSerializer.Deserialize<Itinerary>(json, JsonSerializerOptions.Web)! with { TripId = id };
    }

    public async Task<bool> DeleteAsync(UserId user, Guid id, CancellationToken cancellationToken)
    {
        var trip = await db.Trips.FirstOrDefaultAsync(t => t.Id == id && t.UserId == user.Value, cancellationToken);
        if (trip is null)
        {
            return false;
        }

        db.Trips.Remove(trip);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

public static class TripEndpoints
{
    public static IServiceCollection AddTrips(this IServiceCollection services) => services.AddScoped<TripStore>();

    public static IEndpointRouteBuilder MapTripEndpoints(this IEndpointRouteBuilder app)
    {
        var trips = app.MapGroup("/api/trips").WithTags("Trips");

        trips.MapGet("/", (UserId user, TripStore store, CancellationToken ct) => store.ListAsync(user, ct));

        trips.MapGet("/{id:guid}", async (Guid id, UserId user, TripStore store, CancellationToken ct) =>
            await store.GetAsync(user, id, ct) is { } itinerary ? Results.Ok(itinerary) : Results.NotFound());

        trips.MapDelete("/{id:guid}", async (Guid id, UserId user, TripStore store, CancellationToken ct) =>
            await store.DeleteAsync(user, id, ct) ? Results.NoContent() : Results.NotFound());

        return app;
    }
}
