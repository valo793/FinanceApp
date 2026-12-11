namespace FinanceApp.Domain.Analytics;

/// <param name="Value">Market value at the end of the day.</param>
/// <param name="Inflow">Money or assets added during the day, fees included.</param>
/// <param name="Outflow">Money or assets removed during the day, net of fees and taxes.</param>
/// <param name="Income">Net dividends and interest.</param>
/// <param name="Costs">Registered fees and taxes of the day.</param>
/// <param name="Realized">Net income plus the net result of sales against the average cost.</param>
/// <param name="EntryGain">Part of the day's gain made by units bought on that day.</param>
public readonly record struct DayResult(
    decimal Value,
    decimal Inflow,
    decimal Outflow,
    decimal Income,
    decimal Costs,
    decimal Realized,
    decimal EntryGain)
{
    public static DayResult operator +(DayResult a, DayResult b) => new(
        a.Value + b.Value, a.Inflow + b.Inflow, a.Outflow + b.Outflow,
        a.Income + b.Income, a.Costs + b.Costs, a.Realized + b.Realized,
        a.EntryGain + b.EntryGain);
}

/// <param name="Market">Closes in BRL, adjusted for splits as market sources publish them.</param>
/// <param name="Accrual">Growth of the contract index, for fixed income without quotes.</param>
/// <param name="Marks">Unit prices informed by the user; each one replaces the estimated value.</param>
public sealed record AssetPricing(
    PriceSeries? Market = null,
    GrowthCurve? Accrual = null,
    IReadOnlyDictionary<DateOnly, decimal>? Marks = null);

/// <summary>Value and cash flows of an asset, or of several assets added together, day by day.</summary>
public sealed class AssetTimeline
{
    private readonly DayResult[] _days;

    private AssetTimeline(DateOnly start, DayResult[] days, bool oversold = false)
    {
        Start = start;
        _days = days;
        IsOversold = oversold;
    }

    public DateOnly Start { get; }
    public DateOnly End => Start.AddDays(_days.Length - 1);
    public bool IsEmpty => _days.Length == 0;

    /// <summary>A sale was larger than the registered position, so its gain is overstated.</summary>
    public bool IsOversold { get; }

    public DayResult On(DateOnly date)
    {
        var index = date.DayNumber - Start.DayNumber;
        return index >= 0 && index < _days.Length ? _days[index] : default;
    }

    public static AssetTimeline Build(IReadOnlyList<LedgerEntry> ledger, AssetPricing pricing, DateOnly asOf)
    {
        if (ledger.Count == 0 || ledger[0].Date > asOf)
            return new AssetTimeline(asOf, []);

        var start = ledger[0].Date;
        var days = new DayResult[asOf.DayNumber - start.DayNumber + 1];
        var splits = ledger.Where(x => x.Kind == LedgerEntryKind.Split).ToList();
        var position = default(Position);
        var value = 0m;
        var next = 0;
        var oversold = false;

        for (var i = 0; i < days.Length; i++)
        {
            var date = start.AddDays(i);
            var close = CloseOn(date, pricing.Market, splits);
            if (close is null && pricing.Accrual is { } accrual)
                value *= (decimal)(1 + accrual.Growth(date.AddDays(-1), date));

            decimal inflow = 0, outflow = 0, income = 0, costs = 0, realized = 0, entryGain = 0;
            for (; next < ledger.Count && ledger[next].Date == date; next++)
            {
                var entry = ledger[next];
                var before = position;
                position = PositionLedger.Apply(before, entry);
                costs += entry.Costs;

                switch (entry.Kind)
                {
                    // Registered by the user, not bought on this date: it enters at the value of the day,
                    // so correcting a position never shows up as profit.
                    case LedgerEntryKind.Opening or LedgerEntryKind.Adjustment:
                        var moved = close is { } price ? entry.Quantity * price
                            : before.Quantity > 0 ? entry.Quantity * value / before.Quantity
                            : entry.Amount;
                        value += moved;
                        inflow += Math.Max(moved, 0);
                        outflow += Math.Max(-moved, 0);
                        break;
                    case LedgerEntryKind.Buy:
                        value += entry.Amount;
                        inflow += entry.Cash;
                        entryGain += (close is { } dayClose ? entry.Quantity * dayClose : entry.Amount) - entry.Cash;
                        break;
                    case LedgerEntryKind.Sell:
                        oversold |= entry.Quantity > before.Quantity;
                        value = before.Quantity > 0 ? value * position.Quantity / before.Quantity : 0;
                        outflow += entry.Cash;
                        realized += entry.Cash - (before.Cost - position.Cost);
                        break;
                    case LedgerEntryKind.Yield:
                        income += entry.Cash;
                        realized += entry.Cash;
                        break;
                }
            }

            if (close is { } marketPrice)
                value = position.Quantity * marketPrice;
            else if (pricing.Marks is { } marks && marks.TryGetValue(date, out var mark))
                value = position.Quantity * mark;

            days[i] = new DayResult(value, inflow, outflow, income, costs, realized, entryGain);
        }

        return new AssetTimeline(start, days, oversold);
    }

    public static AssetTimeline Combine(IEnumerable<AssetTimeline> timelines, DateOnly asOf)
    {
        var sources = timelines.Where(x => !x.IsEmpty).ToList();
        if (sources.Count == 0)
            return new AssetTimeline(asOf, []);

        var start = sources.Min(x => x.Start);
        var days = new DayResult[asOf.DayNumber - start.DayNumber + 1];
        foreach (var source in sources)
        {
            var offset = source.Start.DayNumber - start.DayNumber;
            for (var i = 0; i < source._days.Length; i++)
                days[offset + i] += source._days[i];
        }

        return new AssetTimeline(start, days, sources.Any(x => x.IsOversold));
    }

    /// <summary>Market sources rewrite past closes after a split; this restores the price of the day.</summary>
    private static decimal? CloseOn(DateOnly date, PriceSeries? market, List<LedgerEntry> splits)
    {
        if (market?.ValueOn(date) is not { } close)
            return null;
        foreach (var split in splits)
        {
            if (split.Date > date)
                close *= split.SplitFactor;
        }
        return close;
    }
}
