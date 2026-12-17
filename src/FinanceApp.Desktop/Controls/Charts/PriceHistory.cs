namespace FinanceApp.Desktop.Controls.Charts;

/// <summary>A confirmed purchase or sale.</summary>
public sealed record Trade(DateOnly Date, bool IsBuy, decimal Quantity, decimal UnitPrice);

/// <param name="Month">First day of the month.</param>
/// <param name="Close">Last quote of the month; null when the source has none.</param>
public sealed record PriceMonth(DateOnly Month, decimal? Close, IReadOnlyList<Trade> Trades);

/// <summary>Daily quotes as one point per month.</summary>
public static class PriceHistory
{
    /// <summary>From the first to the last month with a quote. Trades outside that range are left out.</summary>
    public static IReadOnlyList<PriceMonth> Monthly(IEnumerable<(DateOnly Date, decimal Close)> quotes, IEnumerable<Trade> trades)
    {
        var closes = quotes.GroupBy(x => MonthOf(x.Date)).ToDictionary(x => x.Key, x => x.MaxBy(q => q.Date).Close);
        if (closes.Count == 0) return [];
        var byMonth = trades.ToLookup(x => MonthOf(x.Date));
        var months = new List<PriceMonth>();
        for (var month = closes.Keys.Min(); month <= closes.Keys.Max(); month = month.AddMonths(1))
            months.Add(new(month, closes.TryGetValue(month, out var close) ? close : null, byMonth[month].OrderBy(x => x.Date).ToList()));
        return months;
    }

    /// <summary>Each quote times the rate of its day, or the last one before it. Quotes older than the first rate are dropped.</summary>
    public static IReadOnlyList<(DateOnly Date, decimal Close)> Convert(IEnumerable<(DateOnly Date, decimal Close)> quotes, IEnumerable<(DateOnly Date, decimal Close)> rates)
    {
        var ordered = rates.OrderBy(x => x.Date).ToList();
        var result = new List<(DateOnly, decimal)>();
        var next = 0;
        foreach (var (date, close) in quotes.OrderBy(x => x.Date))
        {
            while (next < ordered.Count && ordered[next].Date <= date) next++;
            if (next > 0) result.Add((date, close * ordered[next - 1].Close));
        }
        return result;
    }

    /// <summary>The quote source has cryptocurrencies in dollars only: "BTC-USD" for "BTC-BRL", null for anything else.</summary>
    public static string? DollarPair(string? ticker) =>
        ticker?.Trim().ToUpperInvariant() is { Length: > 4 } symbol && symbol.EndsWith("-BRL", StringComparison.Ordinal) ? symbol[..^4] + "-USD" : null;

    public static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);
}
