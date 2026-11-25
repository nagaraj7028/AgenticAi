using Microsoft.Extensions.AI;
using TravelPlanner.Api.Knowledge;

namespace TravelPlanner.Api.Tools;

// The C# methods the model may call. [Description] attributes become the tool schema.
// Each tool is exposed individually so callers can offer only the ones a request needs.
public sealed class TravelTools(
    WeatherTool weather,
    AttractionsTool attractions,
    CurrencyTool currency,
    HotelTool hotels,
    FlightTool flights,
    GuideSearchTool guides)
{
    private readonly WeatherTool _weather = weather;
    private readonly GuideSearchTool _guides = guides;

    public AIFunction Weather { get; } = AIFunctionFactory.Create(weather.GetWeatherForecast);

    public AIFunction Attractions { get; } = AIFunctionFactory.Create(attractions.FindAttractions);

    public AIFunction Currency { get; } = AIFunctionFactory.Create(currency.ConvertCurrency);

    public AIFunction Hotels { get; } = AIFunctionFactory.Create(hotels.SearchHotels);

    public AIFunction Flights { get; } = AIFunctionFactory.Create(flights.SearchFlights);

    public AIFunction Guides { get; } = AIFunctionFactory.Create(guides.SearchTravelGuides);

    public IReadOnlyList<AITool> All => [Weather, Attractions, Currency, Hotels, Flights, Guides];

    public bool CanForecast(DateOnly startDate) => _weather.CanForecast(startDate);

    public Task<bool> HasGuideAsync(string destination, CancellationToken cancellationToken) =>
        _guides.HasGuideAsync(destination, cancellationToken);
}
