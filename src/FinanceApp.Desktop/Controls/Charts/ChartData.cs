namespace FinanceApp.Desktop.Controls.Charts;

public enum ChartFill
{
    None,
    ToAxis,
    /// <summary>Between this series and the next one.</summary>
    ToNextSeries
}

/// <param name="BrushKey">Resource key of the colour. A series keeps its colour whatever else is shown.</param>
public sealed record ChartSeries(string Name, string BrushKey, IReadOnlyList<double?> Values, bool Dashed = false, ChartFill Fill = ChartFill.None);

/// <summary>An event on the first series, such as a purchase.</summary>
public sealed record ChartMarker(int Index, string Name, string BrushKey);

/// <param name="Labels">One per position; crowded ones are skipped.</param>
/// <param name="Detail">Title and body of the tooltip at a position.</param>
/// <param name="Summary">What the chart says, for screen readers.</param>
public sealed record ChartData(
    IReadOnlyList<string> Labels,
    IReadOnlyList<ChartSeries> Series,
    Func<double, string> AxisText,
    Func<int, (string Title, string Body)> Detail,
    bool IncludeZero,
    string Summary,
    IReadOnlyList<ChartMarker>? Markers = null);
