using System.Text.RegularExpressions;

namespace FinanceApp.Domain.Services;

/// <summary>Symbols as the quote source knows them.</summary>
public static partial class MarketSymbols
{
    public const string Ibovespa = "^BVSP";
    public const string Sp500 = "^GSPC";

    /// <summary>Price of one unit of a currency in BRL.</summary>
    public static string ExchangeRate(string currencyCode) => $"{currencyCode.ToUpperInvariant()}BRL=X";

    /// <summary>
    /// The quote source has cryptocurrencies in dollars only: "BTC-USD" for "BTC-BRL", null for any other symbol.
    /// </summary>
    public static string? DollarPair(string symbol) =>
        symbol.Length > 4 && symbol.EndsWith("-BRL", StringComparison.Ordinal) ? symbol[..^4] + "-USD" : null;

    /// <summary>Adds the B3 suffix to Brazilian tickers such as PETR4; returns an empty string without a ticker.</summary>
    public static string Normalize(string? ticker)
    {
        if (string.IsNullOrWhiteSpace(ticker))
            return string.Empty;
        var clean = ticker.Trim().ToUpperInvariant();
        return !clean.Contains('.') && BrazilianTicker().IsMatch(clean) ? clean + ".SA" : clean;
    }

    [GeneratedRegex("^[A-Z]{4}[0-9]{1,2}F?$")]
    private static partial Regex BrazilianTicker();
}
