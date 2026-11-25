namespace TravelPlanner.Api.Trips;

// Every generated itinerary, so users can reopen past plans and the assistant knows recent trips.
public sealed class SavedTrip
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Destination { get; set; } = "";

    public int Days { get; set; }

    public DateOnly? StartDate { get; set; }

    public decimal TotalEstimatedCost { get; set; }

    public string Currency { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    // The full itinerary as JSON (jsonb): it's only ever read back whole.
    public string Itinerary { get; set; } = "";
}
