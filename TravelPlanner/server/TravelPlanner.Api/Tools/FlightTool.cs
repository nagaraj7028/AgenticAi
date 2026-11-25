using System.ComponentModel;

namespace TravelPlanner.Api.Tools;

public sealed record FlightOption(string Airline, string FlightNumber, string Departure, string Arrival, string Duration, int Stops, decimal PricePerPerson);

public sealed record FlightSearchResult(string Origin, string Destination, string Date, string Currency, IReadOnlyList<FlightOption> Flights, string Note);

// Demo data with a realistic shape; swap the body for a real flight API later without changing the tool contract.
public sealed class FlightTool(CurrencyTool currencyTool, TimeProvider timeProvider)
{
    private static readonly (string Name, string Code)[] Airlines = [("Demo Air", "DA"), ("Sample Airways", "SA"), ("Example Jet", "EJ")];

    [Description("Search one-way flights between two cities on a date, priced per person in the requested currency. Demo data, not live availability.")]
    public async Task<FlightSearchResult> SearchFlights(
        [Description("Departure city, e.g. Pune")] string origin,
        [Description("Arrival city, e.g. Jaipur")] string destination,
        [Description("Travel date")] DateOnly date,
        [Description("3-letter currency code for prices, e.g. INR or USD")] string currency = "INR",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(destination))
        {
            throw new ArgumentException("origin and destination are required.");
        }

        if (string.Equals(origin.Trim(), destination.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("origin and destination must be different.");
        }

        var today = DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime);
        if (date < today)
        {
            throw new ArgumentException($"date {date:yyyy-MM-dd} is in the past; today is {today:yyyy-MM-dd}.", nameof(date));
        }

        var (rate, priceCurrency) = await DemoPricing.ResolveAsync(currencyTool, currency, cancellationToken);
        var hash = StableHash.Of($"{origin}|{destination}");
        var durationMinutes = StableHash.Pick(hash, 1, 70, 180);

        var flights = Airlines
            .Select((airline, i) =>
            {
                var stops = i == 2 ? 1 : 0;
                var departure = new TimeOnly(StableHash.Pick(hash, i + 2, 6, 20), StableHash.Pick(hash, i + 5, 0, 3) * 15);
                var duration = TimeSpan.FromMinutes(durationMinutes + stops * 90);
                return new FlightOption(
                    airline.Name,
                    $"{airline.Code}{StableHash.Pick(hash, i + 8, 100, 999)}",
                    departure.ToString("HH:mm"),
                    departure.Add(duration).ToString("HH:mm"),
                    $"{(int)duration.TotalHours}h {duration.Minutes:D2}m",
                    stops,
                    DemoPricing.Convert(StableHash.Pick(hash, i + 11, 35, 95) * 100, rate));
            })
            .ToList();

        return new FlightSearchResult(origin.Trim(), destination.Trim(), date.ToString("yyyy-MM-dd"), priceCurrency, flights,
            DemoPricing.Note(currency, priceCurrency));
    }
}
