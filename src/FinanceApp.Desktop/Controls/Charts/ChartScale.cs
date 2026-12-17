namespace FinanceApp.Desktop.Controls.Charts;

/// <summary>Vertical axis with round steps. No UI dependency, so the unit tests compile it directly.</summary>
public sealed record ChartScale(double Min, double Max, double Step)
{
    public IEnumerable<double> Ticks
    {
        get
        {
            var count = (int)Math.Round((Max - Min) / Step);
            for (var i = 0; i <= count; i++)
                yield return Min + i * Step;
        }
    }

    /// <summary>0 at the bottom of the axis and 1 at the top.</summary>
    public double PositionOf(double value) => (value - Min) / (Max - Min);

    public static ChartScale For(IEnumerable<double> values, bool includeZero, int intervals = 4)
    {
        var finite = values.Where(double.IsFinite).ToList();
        if (includeZero || finite.Count == 0)
            finite.Add(0);
        double low = finite.Min(), high = finite.Max();
        if (high - low < 1e-9)
        {
            var margin = high == 0 ? 1 : Math.Abs(high) * 0.1;
            (low, high) = includeZero ? (Math.Min(0, low), low < 0 ? 0 : high + margin) : (low - margin, high + margin);
        }

        var step = RoundStep((high - low) / intervals);
        var min = Math.Floor(low / step + 1e-9) * step;
        var max = Math.Ceiling(high / step - 1e-9) * step;
        return new ChartScale(min, max, step);
    }

    private static double RoundStep(double raw)
    {
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var unit = raw / magnitude;
        return magnitude * (unit <= 1 ? 1 : unit <= 2 ? 2 : unit <= 2.5 ? 2.5 : unit <= 5 ? 5 : 10);
    }
}
