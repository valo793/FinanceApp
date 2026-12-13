using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FinanceApp.Desktop.Controls.Charts;

/// <summary>Lines over time. The first series is the subject: thicker, drawn last and marked at the chosen position.</summary>
public sealed partial class TrendChart : ChartSurface
{
    private const int DrawMs = 900;

    private readonly List<(string Name, Path Line, Path Area)> _paths = [];
    private readonly List<Ellipse> _markers = [];
    private IReadOnlyList<ChartMarker> _drawnMarkers = [];
    private readonly Line _guide = new() { Stroke = Brush("FaMutedBrush"), StrokeThickness = 1 };
    private readonly Ellipse _dot = new() { Width = 13, Height = 13, StrokeThickness = 2, Stroke = Brush("FaInkBrush") };

    public TrendChart()
    {
        Overlay.Children.Add(_guide);
        Overlay.Children.Add(_dot);
        DrawPosition(null, []);
    }

    protected override double XOf(int index) => Count < 2 ? Plot.Left + Plot.Width / 2 : Plot.Left + Plot.Width * index / (Count - 1);

    protected override bool Enter()
    {
        // Runs after the marks got their final shape.
        DispatcherQueue.TryEnqueue(() =>
        {
            for (var i = 0; i < Series.Count && i < _paths.Count; i++)
            {
                var (_, line, area) = _paths[i];
                if (Series[i].Dashed) MotionFx.FadeInOver(line, 500, DrawMs / 2);
                else MotionFx.DrawStroke(line, DrawMs, i * 60);
                MotionFx.FadeInOver(area, 600, DrawMs / 3);
            }
            foreach (var marker in _markers) MotionFx.FadeInOver(marker, 400, DrawMs * 2 / 3);
        });
        return true;
    }

    protected override void DrawMarks(double?[][] values)
    {
        if (!_paths.Select(x => x.Name).SequenceEqual(Series.Select(x => x.Name)) || !ReferenceEquals(_drawnMarkers, Markers)) Rebuild();
        for (var s = 0; s < _paths.Count; s++)
        {
            var (_, line, area) = _paths[s];
            line.Data = Plot.Width > 0 ? Lines(values[s]) : null;
            area.Data = Plot.Width <= 0 || Series[s].Fill == ChartFill.None ? null
                : Area(values[s], Series[s].Fill == ChartFill.ToNextSeries && s + 1 < values.Length ? values[s + 1] : null);
        }
        for (var i = 0; i < _markers.Count; i++)
        {
            var (index, _, _) = Markers[i];
            var visible = Plot.Width > 0 && values[0][index] is not null;
            _markers[i].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (!visible) continue;
            // Two events in the same month sit side by side.
            var together = Markers.Select((x, at) => (x.Index, At: at)).Where(x => x.Index == index).Select(x => x.At).ToList();
            Canvas.SetLeft(_markers[i], XOf(index) + (together.IndexOf(i) - (together.Count - 1) / 2d) * 14 - _markers[i].Width / 2);
            // At rest the position dot sits on the last point, so an event there goes above it.
            Canvas.SetTop(_markers[i], YOf(values[0][index]!.Value) - _markers[i].Height / 2 - (index == Count - 1 ? 16 : 0));
        }
    }

    protected override void DrawPosition(int? hovered, double?[][] values)
    {
        var index = hovered ?? (values.Length == 0 ? -1 : Array.FindLastIndex(values[0], x => x is not null));
        var visible = index >= 0 && index < Count && Plot.Width > 0;
        _guide.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _dot.Visibility = visible && values[0][index] is not null ? Visibility.Visible : Visibility.Collapsed;
        if (!visible) return;
        _guide.X1 = _guide.X2 = Math.Round(XOf(index)) + .5;
        _guide.Y1 = Plot.Top;
        _guide.Y2 = Plot.Bottom;
        if (values[0][index] is not { } value) return;
        _dot.Fill = Brush(Series[0].BrushKey);
        Canvas.SetLeft(_dot, XOf(index) - _dot.Width / 2);
        Canvas.SetTop(_dot, YOf(value) - _dot.Height / 2);
    }

    private void Rebuild()
    {
        Marks.Children.Clear();
        _paths.Clear();
        for (var i = 0; i < Series.Count; i++)
        {
            var series = Series[i];
            var line = new Path
            {
                Stroke = Brush(series.BrushKey), StrokeThickness = i == 0 ? 3 : 2, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            if (series.Dashed) line.StrokeDashArray = [3, 3];
            _paths.Add((series.Name, line, new Path { Fill = Wash(((SolidColorBrush)Brush(series.BrushKey)).Color) }));
        }
        foreach (var path in _paths) Marks.Children.Add(path.Area);
        foreach (var path in Enumerable.Reverse(_paths)) Marks.Children.Add(path.Line);
        _drawnMarkers = Markers;
        _markers.Clear();
        foreach (var marker in Markers)
        {
            _markers.Add(new Ellipse { Width = 12, Height = 12, StrokeThickness = 2, Stroke = Brush("FaSurfaceBrush"), Fill = Brush(marker.BrushKey) });
            Marks.Children.Add(_markers[^1]);
        }
    }

    private static LinearGradientBrush Wash(Windows.UI.Color color)
    {
        Windows.UI.Color Alpha(byte a) => Windows.UI.Color.FromArgb(a, color.R, color.G, color.B);
        return new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
            GradientStops = { new GradientStop { Color = Alpha(0x66), Offset = 0 }, new GradientStop { Color = Alpha(0x1A), Offset = 1 } }
        };
    }

    private Point At(int i, double value) => new(XOf(i), YOf(value));

    /// <summary>A month without value breaks the line; a value between two gaps becomes a short mark.</summary>
    private PathGeometry Lines(double?[] values)
    {
        var geometry = new PathGeometry();
        PathFigure? figure = null;
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i] is not { } value) { figure = null; continue; }
            if (figure is null)
            {
                figure = new PathFigure { StartPoint = At(i, value), IsFilled = false };
                geometry.Figures.Add(figure);
                if (i + 1 == values.Length || values[i + 1] is null)
                    figure.Segments.Add(new LineSegment { Point = new Point(XOf(i) + 1, YOf(value)) });
                continue;
            }
            figure.Segments.Add(new LineSegment { Point = At(i, value) });
        }
        return geometry;
    }

    private PathGeometry Area(double?[] top, double?[]? bottom)
    {
        var known = Enumerable.Range(0, top.Length).Where(i => top[i] is not null && (bottom is null || bottom[i] is not null)).ToList();
        var geometry = new PathGeometry();
        if (known.Count < 2) return geometry;
        var figure = new PathFigure { StartPoint = At(known[0], top[known[0]]!.Value), IsClosed = true };
        foreach (var i in known.Skip(1)) figure.Segments.Add(new LineSegment { Point = At(i, top[i]!.Value) });
        foreach (var i in Enumerable.Reverse(known)) figure.Segments.Add(new LineSegment { Point = At(i, bottom?[i] ?? ZeroLine) });
        geometry.Figures.Add(figure);
        return geometry;
    }
}
