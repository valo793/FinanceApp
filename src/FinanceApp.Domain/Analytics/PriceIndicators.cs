namespace FinanceApp.Domain.Analytics;

public enum PriceTrend { Up, Sideways, Down }

public enum PriceAlertKind { AboveRange, BelowRange, AveragesCrossedUp, AveragesCrossedDown }

/// <param name="Value">Last close, or the 50-session average when averages crossed.</param>
/// <param name="Reference">Previous high or low, or the 200-session average.</param>
public sealed record PriceAlert(PriceAlertKind Kind, decimal Value, decimal Reference);

public sealed record PriceIndicators(
    decimal LastClose,
    decimal Average50,
    decimal Average200,
    double DistanceFromHigh,
    double MaxDrawdown,
    double YearlyVolatility,
    PriceTrend Trend,
    IReadOnlyList<PriceAlert> Alerts)
{
    /// <summary>The long average needs this many closes; below it the asset is not ranked.</summary>
    public const int MinimumSessions = 200;

    private const int RecentSessions = 5;

    /// <param name="windowStart">High, low, drawdown and volatility look at closes from this date on.</param>
    public static PriceIndicators? Calculate(PriceSeries series, DateOnly windowStart)
    {
        if (series.Count < MinimumSessions)
            return null;

        var all = series.Values;
        var first = series.Dates.TakeWhile(x => x < windowStart).Count();
        var window = all.Skip(first).ToList();
        if (window.Count <= RecentSessions)
            return null;

        var last = all[^1];
        var average50 = AverageAt(all, all.Count - 1, 50)!.Value;
        var average200 = AverageAt(all, all.Count - 1, 200)!.Value;
        var trend = last > average50 && average50 > average200 ? PriceTrend.Up
            : last < average50 && average50 < average200 ? PriceTrend.Down
            : PriceTrend.Sideways;

        return new PriceIndicators(
            last,
            average50,
            average200,
            (double)(last / window.Max()) - 1,
            MaxDrawdownOf(window),
            VolatilityOf(window, series.Dates[^1].DayNumber - series.Dates[first].DayNumber),
            trend,
            FindAlerts(all, window, average50, average200));
    }

    /// <summary>Average of the closes up to an index; null while there are not enough of them.</summary>
    public static decimal? AverageAt(IReadOnlyList<decimal> closes, int index, int sessions)
    {
        if (index + 1 < sessions)
            return null;
        var sum = 0m;
        for (var i = index - sessions + 1; i <= index; i++)
            sum += closes[i];
        return sum / sessions;
    }

    private static double MaxDrawdownOf(List<decimal> closes)
    {
        var peak = closes[0];
        var worst = 0.0;
        foreach (var close in closes)
        {
            peak = Math.Max(peak, close);
            worst = Math.Min(worst, (double)(close / peak) - 1);
        }
        return worst;
    }

    private static double VolatilityOf(List<decimal> closes, int calendarDays)
    {
        var returns = closes.Zip(closes.Skip(1), (a, b) => Math.Log((double)(b / a))).ToList();
        var mean = returns.Average();
        var variance = returns.Sum(x => (x - mean) * (x - mean)) / (returns.Count - 1);

        // Counting real sessions keeps stocks (about 250 a year) and crypto (365) on the same scale.
        var sessionsPerYear = returns.Count / (calendarDays / 365.25);
        return Math.Sqrt(variance * sessionsPerYear);
    }

    private static List<PriceAlert> FindAlerts(IReadOnlyList<decimal> all, List<decimal> window, decimal average50, decimal average200)
    {
        var alerts = new List<PriceAlert>();
        var last = window[^1];
        var earlier = window.Take(window.Count - RecentSessions).ToList();
        if (last > earlier.Max())
            alerts.Add(new(PriceAlertKind.AboveRange, last, earlier.Max()));
        if (last < earlier.Min())
            alerts.Add(new(PriceAlertKind.BelowRange, last, earlier.Min()));

        var before = all.Count - 1 - RecentSessions;
        if (AverageAt(all, before, 50) is { } old50 && AverageAt(all, before, 200) is { } old200)
        {
            if (old50 <= old200 && average50 > average200)
                alerts.Add(new(PriceAlertKind.AveragesCrossedUp, average50, average200));
            if (old50 >= old200 && average50 < average200)
                alerts.Add(new(PriceAlertKind.AveragesCrossedDown, average50, average200));
        }
        return alerts;
    }
}
