using System.Text.Json;
using Microsoft.Extensions.AI;
using TravelPlanner.Api.Agents;
using TravelPlanner.Api.Tools;

namespace TravelPlanner.Api.Guardrails;

// Output guardrail: compares an agent's brief with what its tools really returned, in the same conversation.
// Wrong prices are corrected from the tool result; hotels, flights and places the tools never returned are dropped.
internal static class Grounding
{
    public static (LogisticsBrief Brief, IReadOnlyList<string> Corrections) GroundLogistics(
        LogisticsBrief brief,
        IReadOnlyList<ChatMessage> messages)
    {
        var corrections = new List<string>();

        var hotels = ToolResults<HotelSearchResult>(messages, "SearchHotels").SelectMany(r => r.Hotels ?? []).ToList();
        var hotel = brief.Hotel;
        if (hotel is not null)
        {
            var match = hotels.FirstOrDefault(h => string.Equals(h.Name, hotel.Name, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                corrections.Add($"dropped hotel '{hotel.Name}' (not in search results)");
                hotel = null;
            }
            else if (match.PricePerNight != hotel.PricePerNight)
            {
                corrections.Add($"corrected {match.Name} price {hotel.PricePerNight:0} -> {match.PricePerNight:0}");
                hotel = hotel with { PricePerNight = match.PricePerNight, Area = match.Area };
            }
        }

        var options = ToolResults<FlightSearchResult>(messages, "SearchFlights").SelectMany(r => r.Flights ?? []).ToList();
        var flights = new List<FlightChoice>();
        foreach (var flight in brief.Flights ?? [])
        {
            var match = options.FirstOrDefault(o =>
                !string.IsNullOrEmpty(o.FlightNumber) && flight.Flight?.Contains(o.FlightNumber, StringComparison.OrdinalIgnoreCase) == true);
            if (match is null)
            {
                corrections.Add($"dropped flight '{flight.Flight}' (not in search results)");
                continue;
            }

            if (match.PricePerPerson != flight.PricePerPerson)
            {
                corrections.Add($"corrected {match.FlightNumber} price {flight.PricePerPerson:0} -> {match.PricePerPerson:0}");
            }

            flights.Add(flight with { PricePerPerson = match.PricePerPerson, Departure = match.Departure, Arrival = match.Arrival });
        }

        return (new LogisticsBrief(hotel, flights), corrections);
    }

    public static (ResearchBrief Brief, IReadOnlyList<string> Corrections) GroundResearch(
        ResearchBrief brief,
        IReadOnlyList<ChatMessage> messages)
    {
        var known = ToolResults<AttractionsResult>(messages, "FindAttractions")
            .SelectMany(r => r.Attractions ?? [])
            .Select(a => a.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var places = brief.Places ?? [];
        var kept = places.Where(p => known.Contains(p.Name)).ToList();
        return kept.Count == places.Count
            ? (brief, [])
            : (brief with { Places = kept }, [$"dropped {places.Count - kept.Count} place(s) not returned by FindAttractions"]);
    }

    // Results of every call to one tool in an agent's conversation, typed as the tool returned them.
    internal static List<T> ToolResults<T>(IReadOnlyList<ChatMessage> messages, string toolName)
        where T : class
    {
        var callNames = new Dictionary<string, string>();
        foreach (var call in messages.SelectMany(m => m.Contents.OfType<FunctionCallContent>()))
        {
            callNames.TryAdd(call.CallId, call.Name);
        }

        return [.. messages
            .SelectMany(m => m.Contents.OfType<FunctionResultContent>())
            .Where(r => r.Result is not null && callNames.GetValueOrDefault(r.CallId) == toolName)
            .Select(r => Convert<T>(r.Result!))
            .OfType<T>()];
    }

    // Results may arrive as the original object or as serialized JSON, depending on how the function was invoked.
    private static T? Convert<T>(object result)
        where T : class
    {
        try
        {
            return result as T ?? JsonSerializer.Deserialize<T>(
                result is JsonElement json ? json.GetRawText() : JsonSerializer.Serialize(result, JsonSerializerOptions.Web),
                JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
