using System.ComponentModel;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace TravelPlanner.Api.Tools;

public sealed record CurrencyConversion(
    decimal Amount,
    string From,
    string To,
    decimal? Rate,
    decimal? ConvertedAmount,
    string? RateDate,
    string? Note = null);

public sealed partial class CurrencyTool(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    ILogger<CurrencyTool> logger)
{
    [Description("Convert an amount between two different currencies using today's European Central Bank rates. Do not call it when both currencies are the same.")]
    public async Task<CurrencyConversion> ConvertCurrency(
        [Description("Amount to convert")] decimal amount,
        [Description("3-letter currency code to convert from, e.g. INR")] string from,
        [Description("3-letter currency code to convert to, e.g. USD")] string to,
        CancellationToken cancellationToken = default)
    {
        from = NormalizeCode(from);
        to = NormalizeCode(to);

        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "amount must not be negative.");
        }

        if (from == to)
        {
            return new CurrencyConversion(amount, from, to, 1m, amount, null);
        }

        try
        {
            var (rate, date) = await GetRateAsync(from, to, cancellationToken);
            return rate is null
                ? new CurrencyConversion(amount, from, to, null, null, null, $"Conversion from {from} to {to} is not supported.")
                : new CurrencyConversion(amount, from, to, rate, Math.Round(amount * rate.Value, 2), date);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Currency conversion failed for {From}->{To}", from, to);
            return new CurrencyConversion(amount, from, to, null, null, null, "Currency service is unavailable right now.");
        }
    }

    // Lets other tools return prices already in the trip currency, so the model never does currency math.
    // Returns null when the conversion isn't supported or the rate service is down.
    public async Task<decimal?> TryGetRateAsync(string from, string to, CancellationToken cancellationToken)
    {
        from = NormalizeCode(from);
        to = NormalizeCode(to);
        if (from == to)
        {
            return 1m;
        }

        try
        {
            return (await GetRateAsync(from, to, cancellationToken)).Rate;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Exchange rate lookup failed for {From}->{To}", from, to);
            return null;
        }
    }

    private static string NormalizeCode(string code)
    {
        code = code.Trim().ToUpperInvariant();
        return CurrencyCode().IsMatch(code)
            ? code
            : throw new ArgumentException($"'{code}' is not a 3-letter currency code, e.g. INR or USD.");
    }

    private async Task<(decimal? Rate, string? Date)> GetRateAsync(string from, string to, CancellationToken cancellationToken)
    {
        var key = $"fx:{from}:{to}";
        if (cache.TryGetValue(key, out (decimal?, string?) cached))
        {
            return cached;
        }

        var client = httpClientFactory.CreateClient(ToolHttpClients.Currency);
        using var response = await client.GetAsync($"v1/latest?base={from}&symbols={to}", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return (null, null);
        }

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<RatesResponse>(cancellationToken);

        (decimal?, string?) result = body?.Rates is not null && body.Rates.TryGetValue(to, out var rate)
            ? (rate, body.Date)
            : (null, null);

        cache.Set(key, result, TimeSpan.FromHours(1));
        return result;
    }

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyCode();

    private sealed record RatesResponse(string Date, Dictionary<string, decimal>? Rates);
}
