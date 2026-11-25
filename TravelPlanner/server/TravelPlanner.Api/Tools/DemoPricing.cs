namespace TravelPlanner.Api.Tools;

// Demo hotel/flight prices are generated in INR, then converted to the requested currency.
internal static class DemoPricing
{
    private const string BaseCurrency = "INR";

    public static async Task<(decimal Rate, string Currency)> ResolveAsync(
        CurrencyTool currencyTool,
        string requestedCurrency,
        CancellationToken cancellationToken)
    {
        var rate = await currencyTool.TryGetRateAsync(BaseCurrency, requestedCurrency, cancellationToken);
        return rate is null ? (1m, BaseCurrency) : (rate.Value, requestedCurrency.Trim().ToUpperInvariant());
    }

    public static decimal Convert(int inrAmount, decimal rate) => Math.Round(inrAmount * rate, 2);

    public static string Note(string requestedCurrency, string actualCurrency) =>
        "Demo data: illustrative, not real availability." +
        (string.Equals(requestedCurrency.Trim(), actualCurrency, StringComparison.OrdinalIgnoreCase)
            ? ""
            : $" Prices are in {actualCurrency} because conversion to {requestedCurrency} is unavailable.");
}
