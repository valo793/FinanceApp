namespace FinanceApp.Domain.Analytics;

/// <param name="Gain">Net result in BRL, without contributions.</param>
/// <param name="Realized">Income and closed sales.</param>
/// <param name="Return">Net time-weighted return as a fraction; null without money invested in the period.</param>
public sealed record PeriodResult(
    DateOnly From,
    DateOnly To,
    decimal StartValue,
    decimal EndValue,
    decimal NetContribution,
    decimal Gain,
    decimal Costs,
    decimal Realized,
    double? Return)
{
    public decimal GrossGain => Gain + Costs;
    public decimal Unrealized => Gain - Realized;
}

public static class Performance
{
    /// <summary>
    /// Results between two dates, both included, with daily returns chained (TWR) so that contributions
    /// do not change the return.
    /// </summary>
    public static PeriodResult Summarize(AssetTimeline timeline, DateOnly from, DateOnly to)
    {
        var startValue = timeline.On(from.AddDays(-1)).Value;
        var previous = startValue;
        decimal contribution = 0, gain = 0, costs = 0, realized = 0;
        var growth = 1.0;
        var invested = false;

        for (var date = Later(from, timeline.Start); date <= to && date <= timeline.End; date = date.AddDays(1))
        {
            var day = timeline.On(date);
            contribution += day.Inflow - day.Outflow;
            var dayGain = day.Value - previous - day.Inflow + day.Outflow + day.Income;
            gain += dayGain;
            costs += day.Costs;
            realized += day.Realized;

            // What was already held earns over its own value; what was bought today earns over everything.
            // With one shared base, a large purchase would hide that day's result of the older units.
            var heldGain = previous > 0 ? dayGain - day.EntryGain : 0;
            if (previous > 0)
            {
                growth *= 1 + (double)(heldGain / previous);
                invested = true;
            }

            var capital = previous + heldGain + day.Inflow;
            if (day.Inflow > 0 && capital > 0)
            {
                growth *= 1 + (double)((dayGain - heldGain) / capital);
                invested = true;
            }

            previous = day.Value;
        }

        return new PeriodResult(from, to, startValue, previous, contribution, gain, costs, realized, invested ? growth - 1 : null);
    }

    public static IReadOnlyList<PeriodResult> ByMonth(AssetTimeline timeline, DateOnly from, DateOnly to) =>
        Months(from, to).Select(x => Summarize(timeline, x.From, x.To)).ToList();

    /// <summary>Calendar months of a window; the first and the last may be partial.</summary>
    public static IEnumerable<(DateOnly From, DateOnly To)> Months(DateOnly from, DateOnly to)
    {
        for (var start = from; start <= to; start = new DateOnly(start.Year, start.Month, 1).AddMonths(1))
        {
            var end = new DateOnly(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month));
            yield return (start, end < to ? end : to);
        }
    }

    public static double RealReturn(double nominal, double inflation) => (1 + nominal) / (1 + inflation) - 1;

    /// <summary>Yearly internal rate of return of the period (XIRR), which does weigh contributions.</summary>
    public static double? MoneyWeightedReturn(AssetTimeline timeline, DateOnly from, DateOnly to)
    {
        var baseDate = from.AddDays(-1);
        var flows = new List<(int Days, double Amount)> { (0, -(double)timeline.On(baseDate).Value) };
        for (var date = Later(from, timeline.Start); date <= to && date <= timeline.End; date = date.AddDays(1))
        {
            var day = timeline.On(date);
            var flow = day.Outflow + day.Income - day.Inflow;
            if (flow != 0)
                flows.Add((date.DayNumber - baseDate.DayNumber, (double)flow));
        }
        flows.Add((to.DayNumber - baseDate.DayNumber, (double)timeline.On(to).Value));

        double PresentValue(double rate) => flows.Sum(x => x.Amount / Math.Pow(1 + rate, x.Days / 365.0));

        double low = -0.9999, high = 100;
        if (!flows.Any(x => x.Amount < 0) || PresentValue(low) < 0 || PresentValue(high) > 0)
            return null;
        for (var i = 0; i < 200; i++)
        {
            var middle = (low + high) / 2;
            if (PresentValue(middle) > 0) low = middle; else high = middle;
        }
        return low;
    }

    private static DateOnly Later(DateOnly a, DateOnly b) => a > b ? a : b;
}
