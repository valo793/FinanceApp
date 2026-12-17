namespace FinanceApp.Domain.Analytics;

/// <summary>A purchase still held, with the part of its cost that is left.</summary>
public sealed record TaxLot(DateOnly Date, decimal Quantity, decimal Cost);

/// <param name="Gross">Value of the position before taxes.</param>
/// <param name="IncomeTax">Income tax that a full redemption today would withhold.</param>
/// <param name="Iof">IOF of the units held for less than 30 days.</param>
/// <param name="NextRateCut">First day on which a lot moves to a lower bracket, if any.</param>
/// <param name="NextRate">The bracket of that lot from that day.</param>
public readonly record struct TaxEstimate(decimal Gross, decimal IncomeTax, decimal Iof, DateOnly? NextRateCut, decimal? NextRate)
{
    public decimal Net => Gross - IncomeTax - Iof;
}

/// <summary>
/// Income tax on fixed income for individuals (Lei 11.033/2004, art. 1º): withheld on redemption at a rate that falls
/// with the days since each application. IOF (Decreto 6.306/2007, anexo) applies first to redemptions within 30 days.
/// Each application is a lot and redemptions take the oldest first. LCI, LCA, CRI, CRA and incentivised debentures
/// are exempt; stocks, funds and crypto follow other rules and are left out.
/// </summary>
public static class IncomeTax
{
    private static readonly decimal[] IofByDay =
    [
        1.00m, .96m, .93m, .90m, .86m, .83m, .80m, .76m, .73m, .70m, .66m, .63m, .60m, .56m, .53m,
        .50m, .46m, .43m, .40m, .36m, .33m, .30m, .26m, .23m, .20m, .16m, .13m, .10m, .06m, .03m,
    ];

    private static readonly (int UpToDays, decimal Rate)[] Brackets = [(180, .225m), (360, .20m), (720, .175m)];
    private const decimal LongTermRate = .15m;

    /// <summary>Asset types whose gain is taxed by the regressive table.</summary>
    public static bool IsTaxedFixedIncome(string assetType) => assetType.Trim().ToLowerInvariant() is "cdb" or "tesouro";

    public static decimal RateFor(int days)
    {
        foreach (var (upTo, rate) in Brackets)
            if (days <= upTo) return rate;
        return LongTermRate;
    }

    public static decimal IofRateFor(int days) => days < 0 ? 1m : days < IofByDay.Length ? IofByDay[days] : 0m;

    /// <summary>Applications still held, oldest first, after sales and negative adjustments take the oldest units.</summary>
    public static IReadOnlyList<TaxLot> OpenLots(IEnumerable<LedgerEntry> ledger)
    {
        var lots = new List<TaxLot>();
        foreach (var entry in ledger)
        {
            switch (entry.Kind)
            {
                case LedgerEntryKind.Buy:
                case LedgerEntryKind.Opening or LedgerEntryKind.Adjustment when entry.Quantity > 0:
                    lots.Add(new TaxLot(entry.Date, entry.Quantity, entry.Amount));
                    break;
                case LedgerEntryKind.Opening or LedgerEntryKind.Adjustment:
                    Take(lots, -entry.Quantity);
                    break;
                case LedgerEntryKind.Sell:
                    Take(lots, entry.Quantity);
                    break;
                case LedgerEntryKind.Split:
                    for (var i = 0; i < lots.Count; i++)
                        lots[i] = lots[i] with { Quantity = lots[i].Quantity * entry.SplitFactor };
                    break;
            }
        }
        return lots;
    }

    /// <summary>
    /// Tax that a full redemption on <paramref name="asOf"/> would pay. The position's value is shared among the lots
    /// by their units, or, when the value comes from an index (<paramref name="accrual"/>), by the cost of each lot
    /// grown by the index since its date. A lot at a loss pays nothing and does not offset the others.
    /// </summary>
    public static TaxEstimate Estimate(IEnumerable<LedgerEntry> ledger, decimal value, DateOnly asOf, GrowthCurve? accrual = null)
    {
        var lots = OpenLots(ledger.Where(x => x.Date <= asOf));
        if (value <= 0 || lots.Count == 0)
            return new TaxEstimate(Math.Max(value, 0), 0, 0, null, null);

        var weights = lots.Select(lot => accrual is null ? lot.Quantity : lot.Cost * (decimal)(1 + accrual.Growth(lot.Date, asOf))).ToList();
        var total = weights.Sum();
        decimal incomeTax = 0, iof = 0;
        DateOnly? nextCut = null;
        decimal? nextRate = null;
        for (var i = 0; i < lots.Count; i++)
        {
            var lot = lots[i];
            var days = asOf.DayNumber - lot.Date.DayNumber;
            var lotValue = total > 0 ? value * weights[i] / total : value / lots.Count;
            var gain = Math.Max(lotValue - lot.Cost, 0);
            var lotIof = gain * IofRateFor(days);
            iof += lotIof;
            incomeTax += (gain - lotIof) * RateFor(days);

            if (lot.Quantity > 0 && Brackets.FirstOrDefault(x => days <= x.UpToDays) is { UpToDays: > 0 } bracket)
            {
                var cut = lot.Date.AddDays(bracket.UpToDays + 1);
                if (nextCut is null || cut < nextCut)
                    (nextCut, nextRate) = (cut, RateFor(bracket.UpToDays + 1));
            }
        }

        return new TaxEstimate(value, incomeTax, iof, nextCut, nextRate);
    }

    private static void Take(List<TaxLot> lots, decimal quantity)
    {
        while (quantity > 0 && lots.Count > 0)
        {
            var oldest = lots[0];
            if (oldest.Quantity <= quantity)
            {
                quantity -= oldest.Quantity;
                lots.RemoveAt(0);
            }
            else
            {
                var left = oldest.Quantity - quantity;
                lots[0] = oldest with { Quantity = left, Cost = oldest.Cost * left / oldest.Quantity };
                quantity = 0;
            }
        }
    }
}
