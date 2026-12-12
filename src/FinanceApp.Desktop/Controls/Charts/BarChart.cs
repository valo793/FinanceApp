using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Controls.Charts;

/// <summary>Grouped bars that grow from zero, up or down.</summary>
public sealed partial class BarChart : ChartSurface
{
    private const double Gap = 2, MaxBar = 18, DimmedOpacity = .4;

    private Border[][] _bars = [];

    protected override double StaggerMs => 24;

    private double Band => Plot.Width / Math.Max(1, Count);

    protected override double XOf(int index) => Plot.Left + Band * (index + .5);

    protected override void DrawMarks(double?[][] values)
    {
        if (_bars.Length != Series.Count || _bars.Any(x => x.Length != Count)) Rebuild();
        var width = Math.Clamp((Band * .74 - Gap * (Series.Count - 1)) / Math.Max(1, Series.Count), 2, MaxBar);
        var group = width * Series.Count + Gap * (Series.Count - 1);
        for (var s = 0; s < _bars.Length; s++)
        {
            for (var i = 0; i < _bars[s].Length; i++)
            {
                var bar = _bars[s][i];
                var value = values[s][i] ?? ZeroLine;
                bar.Background = Brush(Series[s].BrushKey);
                bar.Width = width;
                bar.Height = Math.Abs(value - ZeroLine) * Plot.Height;
                bar.CornerRadius = value < ZeroLine ? new CornerRadius(0, 0, 3, 3) : new CornerRadius(3, 3, 0, 0);
                Canvas.SetLeft(bar, XOf(i) - group / 2 + s * (width + Gap));
                Canvas.SetTop(bar, YOf(Math.Max(value, ZeroLine)));
            }
        }
    }

    protected override void DrawPosition(int? hovered, double?[][] values)
    {
        foreach (var series in _bars)
            for (var i = 0; i < series.Length; i++)
                series[i].Opacity = hovered is null || hovered == i ? 1 : DimmedOpacity;
    }

    private void Rebuild()
    {
        _bars = Series.Select(_ => Enumerable.Range(0, Count).Select(_ => new Border()).ToArray()).ToArray();
        Marks.Children.Clear();
        foreach (var bar in _bars.SelectMany(x => x)) Marks.Children.Add(bar);
    }
}
