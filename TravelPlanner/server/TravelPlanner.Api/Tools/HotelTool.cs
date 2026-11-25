using System.ComponentModel;

namespace TravelPlanner.Api.Tools;

public sealed record HotelOption(string Name, string Area, string Tier, int Stars, decimal PricePerNight, double Rating);

public sealed record HotelSearchResult(string Place, string Currency, IReadOnlyList<HotelOption> Hotels, string Note);

// Demo data with a realistic shape; swap the body for a real hotel API later without changing the tool contract.
public sealed class HotelTool(CurrencyTool currencyTool)
{
    private static readonly (string Template, string Tier, int Stars, int MinPrice, int MaxPrice)[] Templates =
    [
        ("{0} Backpackers Hostel", "budget", 2, 900, 1600),
        ("Hotel {0} Residency", "budget", 3, 1800, 3000),
        ("{0} Courtyard Inn", "mid-range", 3, 3200, 5000),
        ("The {0} Grand", "mid-range", 4, 5000, 8000),
        ("{0} Heritage Palace", "luxury", 5, 11000, 18000),
        ("{0} Lakeside Resort & Spa", "luxury", 5, 15000, 26000),
    ];

    private static readonly string[] Areas = ["City Centre", "Old City", "Near Railway Station", "Lakeside", "Market Area", "Airport Road"];

    [Description("List hotels in a place across budget, mid-range and luxury tiers, priced per room per night in the requested currency. Demo data, not live availability. Call once per place and pick from the list.")]
    public async Task<HotelSearchResult> SearchHotels(
        [Description("City or place name, e.g. Jaipur")] string place,
        [Description("3-letter currency code for prices, e.g. INR or USD")] string currency = "INR",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(place))
        {
            throw new ArgumentException("place is required.", nameof(place));
        }

        var (rate, priceCurrency) = await DemoPricing.ResolveAsync(currencyTool, currency, cancellationToken);
        var name = place.Trim();
        var hash = StableHash.Of(name);

        var hotels = Templates
            .Select((t, i) => new HotelOption(
                string.Format(t.Template, name),
                Areas[StableHash.Pick(hash, i, 0, Areas.Length - 1)],
                t.Tier,
                t.Stars,
                DemoPricing.Convert(StableHash.Pick(hash, i + 10, t.MinPrice / 100, t.MaxPrice / 100) * 100, rate),
                StableHash.Pick(hash, i + 20, 36, 49) / 10.0))
            .ToList();

        return new HotelSearchResult(name, priceCurrency, hotels, DemoPricing.Note(currency, priceCurrency));
    }
}
