namespace FinanceApp.Domain.Analytics;

/// <summary>Closing prices by date. Days without a quote use the last known close.</summary>
public sealed class PriceSeries
{
    private readonly DateOnly[] _dates;
    private readonly decimal[] _values;

    public PriceSeries(IEnumerable<(DateOnly Date, decimal Value)> points)
    {
        var ordered = points.OrderBy(x => x.Date).ToArray();
        _dates = Array.ConvertAll(ordered, x => x.Date);
        _values = Array.ConvertAll(ordered, x => x.Value);
    }

    public int Count => _dates.Length;
    public IReadOnlyList<DateOnly> Dates => _dates;
    public IReadOnlyList<decimal> Values => _values;

    public decimal? ValueOn(DateOnly date)
    {
        var index = Array.BinarySearch(_dates, date);
        if (index < 0)
            index = ~index - 1;
        return index < 0 ? null : _values[index];
    }

    /// <summary>Converts each price with the rate known on its date; dates before the first rate are dropped.</summary>
    public PriceSeries ConvertWith(PriceSeries rates) =>
        new(_dates.Zip(_values)
            .Select(x => (Date: x.First, Price: x.Second, Rate: rates.ValueOn(x.First)))
            .Where(x => x.Rate.HasValue)
            .Select(x => (x.Date, x.Price * x.Rate!.Value)));
}
