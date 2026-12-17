using Windows.UI;

namespace FinanceApp.Desktop.Controls.Charts;

public enum LineDash { Solid, Dashed, Dotted }

public enum AreaMode { Auto, On, Off }

public enum ReferenceMode { None, Zero, Average, Value }

/// <summary>
/// How a chart looks, set by the dashboard studio. The default is the FinanceApp design: every field left at its
/// default draws the chart exactly as before. Colours replace the series colours by position.
/// </summary>
public sealed record ChartStyle
{
    public static readonly ChartStyle Default = new();

    public IReadOnlyDictionary<int, Color> SeriesColors { get; init; } = new Dictionary<int, Color>();
    public double? LineWidth { get; init; }
    public LineDash Dash { get; init; }
    /// <summary>0 draws straight segments; 1 the softest curve.</summary>
    public double Curve { get; init; }
    public bool Markers { get; init; }
    public double MarkerSize { get; init; } = 7;
    public double SeriesOpacity { get; init; } = 1;
    public AreaMode Area { get; init; }
    public double AreaOpacity { get; init; } = 1;
    public bool AreaGradient { get; init; } = true;
    /// <summary>Share of each month's band taken by its bars.</summary>
    public double BarWidth { get; init; } = .74;
    public double BarGap { get; init; } = 2;
    public double BarRadius { get; init; } = 3;
    public bool Grid { get; init; } = true;
    public bool AxisX { get; init; } = true;
    public bool AxisY { get; init; } = true;
    public bool ForceZero { get; init; }
    public double? AxisFontSize { get; init; }
    public Color? AxisColor { get; init; }
    public bool Tooltips { get; init; } = true;
    public bool DataLabels { get; init; }
    public double? LabelFontSize { get; init; }
    public Color? LabelColor { get; init; }
    public ReferenceMode Reference { get; init; }
    public double ReferenceValue { get; init; }
    public bool Trend { get; init; }
}
