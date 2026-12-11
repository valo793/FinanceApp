namespace FinanceApp.Domain.Analytics;

/// <summary>
/// Accumulated growth of an index, one level per calendar day. The level on the start date is 1 and
/// the first growth happens on the following day, so the start date is the close of the base day.
/// </summary>
public sealed class GrowthCurve
{
    private readonly DateOnly _start;
    private readonly double[] _levels;

    private GrowthCurve(DateOnly start, double[] levels, DateOnly? estimatedFrom = null)
    {
        _start = start;
        _levels = levels;
        EstimatedFrom = estimatedFrom;
    }

    /// <summary>First day that repeats the last published rate because the official one is not out yet.</summary>
    public DateOnly? EstimatedFrom { get; }

    public double LevelOn(DateOnly date) =>
        _levels[Math.Clamp(date.DayNumber - _start.DayNumber, 0, _levels.Length - 1)];

    public double Growth(DateOnly from, DateOnly to) => LevelOn(to) / LevelOn(from) - 1;

    /// <summary>Rates published per business day, such as CDI and Selic.</summary>
    public static GrowthCurve? FromDailyRates(IReadOnlyDictionary<DateOnly, decimal> rates, DateOnly start, DateOnly end, double multiplier = 1)
    {
        if (rates.Count == 0)
            return null;

        var lastPublished = rates.Keys.Max();
        var lastRate = rates[lastPublished];
        return Build(start, end, lastPublished.AddDays(1), day =>
        {
            if (rates.TryGetValue(day, out var rate))
                return 1 + (double)rate * multiplier;
            var isWeekday = day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
            return day > lastPublished && isWeekday ? 1 + (double)lastRate * multiplier : 1;
        });
    }

    /// <summary>Rates published per calendar month and spread evenly over its days, such as IPCA.</summary>
    public static GrowthCurve? FromMonthlyRates(IReadOnlyDictionary<DateOnly, decimal> rates, DateOnly start, DateOnly end)
    {
        if (rates.Count == 0)
            return null;

        var lastPublished = rates.Keys.Max();
        return Build(start, end, lastPublished.AddMonths(1), day =>
        {
            var month = new DateOnly(day.Year, day.Month, 1);
            var known = rates.TryGetValue(month, out var rate);
            if (!known && month > lastPublished)
                rate = rates[lastPublished];
            return Math.Pow(1 + (double)rate, 1.0 / DateTime.DaysInMonth(day.Year, day.Month));
        });
    }

    public static GrowthCurve FromYearlyRate(double yearlyRate, DateOnly start, DateOnly end)
    {
        var factor = Math.Pow(1 + yearlyRate, 1 / 365.0);
        return Build(start, end, null, _ => factor);
    }

    /// <summary>Growth of both curves together, such as IPCA plus a fixed spread. They must share the same days.</summary>
    public GrowthCurve CombineWith(GrowthCurve other) =>
        new(_start, _levels.Zip(other._levels, (a, b) => a * b).ToArray(), EstimatedFrom ?? other.EstimatedFrom);

    private static GrowthCurve Build(DateOnly start, DateOnly end, DateOnly? estimatedFrom, Func<DateOnly, double> factorOn)
    {
        var levels = new double[Math.Max(0, end.DayNumber - start.DayNumber) + 1];
        levels[0] = 1;
        for (var i = 1; i < levels.Length; i++)
            levels[i] = levels[i - 1] * factorOn(start.AddDays(i));
        return new GrowthCurve(start, levels, estimatedFrom <= end ? estimatedFrom : null);
    }
}
