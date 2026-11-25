using System.ComponentModel;

namespace TravelPlanner.Api.Agents;

// Typed handoffs between agents: each agent's output is the next agent's input, validated by the JSON schema.

public sealed record ResearchBrief(
    [property: Description("6-12 real places from FindAttractions that suit the traveller")] IReadOnlyList<PlaceNote> Places,
    [property: Description("Useful practical facts from SearchTravelGuides, each ending with its [sourceId]; empty if no guide")] IReadOnlyList<string> GuideNotes,
    [property: Description("One line per trip day from GetWeatherForecast, e.g. 'Day 1 (2026-11-20): Clear sky, 29/19°C, 0% rain'; empty if no forecast")] IReadOnlyList<string> Weather);

public sealed record PlaceNote(
    [property: Description("Place name exactly as FindAttractions returned it")] string Name,
    [property: Description("One line on what it is and why it suits this traveller")] string Note);

public sealed record LogisticsBrief(
    [property: Description("The chosen hotel from SearchHotels")] HotelChoice? Hotel,
    [property: Description("Chosen outbound and return flights from SearchFlights; empty when there is no origin")] IReadOnlyList<FlightChoice> Flights);

public sealed record HotelChoice(
    [property: Description("Hotel name as returned")] string Name,
    [property: Description("Area as returned")] string Area,
    [property: Description("Price per room per night, exactly as returned")] decimal PricePerNight,
    [property: Description("One line on why it fits the traveller and budget")] string Reason);

public sealed record FlightChoice(
    [property: Description("outbound or return")] string Direction,
    [property: Description("Travel date, yyyy-MM-dd")] string Date,
    [property: Description("Airline and flight number as returned")] string Flight,
    [property: Description("Departure time as returned")] string Departure,
    [property: Description("Arrival time as returned")] string Arrival,
    [property: Description("Price per person, exactly as returned")] decimal PricePerPerson);

public sealed record Review(
    [property: Description("true if the plan can go to the traveller as it is")] bool Approved,
    [property: Description("Concrete fixes for the writer, one per item; empty when approved")] IReadOnlyList<string> Issues);
