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
    private readonly List<List<Ellipse>> _points = [];
    private bool _stale;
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

    protected override void LookChanged() => _stale = true;

    /// <summary>How the area under a series is filled, after the studio's choice.</summary>
    private ChartFill FillOf(int s) => Look.Area switch
    {
        AreaMode.Off => ChartFill.None,
        AreaMode.On when Series[s].Fill == ChartFill.None && s == 0 => ChartFill.ToAxis,
        _ => Series[s].Fill
    };

    protected override void DrawMarks(double?[][] values)
    {
        if (_stale || !_paths.Select(x => x.Name).SequenceEqual(Series.Select(x => x.Name)) || !ReferenceEquals(_drawnMarkers, Markers)) Rebuild();
        for (var s = 0; s < _paths.Count; s++)
        {
            var (_, line, area) = _paths[s];
            line.Data = Plot.Width > 0 ? Lines(values[s]) : null;
            var fill = FillOf(s);
            area.Data = Plot.Width <= 0 || fill == ChartFill.None ? null
                : Area(values[s], fill == ChartFill.ToNextSeries && s + 1 < values.Length ? values[s + 1] : null);
            var points = _points[s];
            for (var i = 0; i < points.Count; i++)
            {
                var visible = Plot.Width > 0 && values[s][i] is not null;
                points[i].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (!visible) continue;
                Canvas.SetLeft(points[i], XOf(i) - points[i].Width / 2);
                Canvas.SetTop(points[i], YOf(values[s][i]!.Value) - points[i].Height / 2);
            }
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
        _dot.Fill = SeriesBrush(0);
        Canvas.SetLeft(_dot, XOf(index) - _dot.Width / 2);
        Canvas.SetTop(_dot, YOf(value) - _dot.Height / 2);
    }

    private void Rebuild()
    {
        _stale = false;
        var look = Look;
        Marks.Children.Clear();
        _paths.Clear();
        _points.Clear();
        for (var i = 0; i < Series.Count; i++)
        {
            var series = Series[i];
            var width = look.LineWidth is { } chosen ? (i == 0 ? chosen : Math.Max(1, chosen * 2 / 3)) : i == 0 ? 3 : 2;
            var line = new Path
            {
                Stroke = SeriesBrush(i), StrokeThickness = width, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = look.SeriesOpacity
            };
            if (series.Dashed) line.StrokeDashArray = [3, 3];
            else if (look.Dash == LineDash.Dashed) line.StrokeDashArray = [3, 2.5];
            else if (look.Dash == LineDash.Dotted) { line.StrokeDashArray = [0, 2.2]; line.StrokeDashCap = PenLineCap.Round; }
            var color = SeriesColor(i);
            _paths.Add((series.Name, line, new Path { Fill = look.AreaGradient ? Wash(color, look.AreaOpacity) : Flat(color, look.AreaOpacity) }));
            var points = new List<Ellipse>();
            if (look.Markers)
                for (var p = 0; p < Count; p++)
                    points.Add(new Ellipse { Width = look.MarkerSize, Height = look.MarkerSize, Fill = SeriesBrush(i), Stroke = Brush("FaSurfaceBrush"), StrokeThickness = 1.5, Opacity = look.SeriesOpacity });
            _points.Add(points);
        }
        foreach (var path in _paths) Marks.Children.Add(path.Area);
        foreach (var path in Enumerable.Reverse(_paths)) Marks.Children.Add(path.Line);
        foreach (var point in _points.SelectMany(x => x)) Marks.Children.Add(point);
        _drawnMarkers = Markers;
        _markers.Clear();
        foreach (var marker in Markers)
        {
            _markers.Add(new Ellipse { Width = 12, Height = 12, StrokeThickness = 2, Stroke = Brush("FaSurfaceBrush"), Fill = Brush(marker.BrushKey) });
            Marks.Children.Add(_markers[^1]);
        }
    }

    private static SolidColorBrush Flat(Windows.UI.Color color, double opacity) => new(Windows.UI.Color.FromArgb((byte)(0x40 * opacity), color.R, color.G, color.B));

    private static LinearGradientBrush Wash(Windows.UI.Color color, double opacity = 1)
    {
        Windows.UI.Color Alpha(byte a) => Windows.UI.Color.FromArgb((byte)(a * Math.Clamp(opacity, 0, 1.5) > 255 ? 255 : a * Math.Clamp(opacity, 0, 1.5)), color.R, color.G, color.B);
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
            Segment(figure, values, i - 1, i);
        }
        return geometry;
    }

    private PathGeometry Area(double?[] top, double?[]? bottom)
    {
        var known = Enumerable.Range(0, top.Length).Where(i => top[i] is not null && (bottom is null || bottom[i] is not null)).ToList();
        var geometry = new PathGeometry();
        if (known.Count < 2) return geometry;
        var figure = new PathFigure { StartPoint = At(known[0], top[known[0]]!.Value), IsClosed = true };
        for (var k = 1; k < known.Count; k++)
        {
            if (known[k] == known[k - 1] + 1) Segment(figure, top, known[k - 1], known[k]);
            else figure.Segments.Add(new LineSegment { Point = At(known[k], top[known[k]]!.Value) });
        }
        if (bottom is null)
        {
            figure.Segments.Add(new LineSegment { Point = At(known[^1], ZeroLine) });
            figure.Segments.Add(new LineSegment { Point = At(known[0], ZeroLine) });
        }
        else
        {
            figure.Segments.Add(new LineSegment { Point = At(known[^1], bottom[known[^1]]!.Value) });
            for (var k = known.Count - 2; k >= 0; k--)
            {
                if (known[k] == known[k + 1] - 1) Segment(figure, bottom, known[k + 1], known[k]);
                else figure.Segments.Add(new LineSegment { Point = At(known[k], bottom[known[k]]!.Value) });
            }
        }
        geometry.Figures.Add(figure);
        return geometry;
    }

    /// <summary>
    /// From point <paramref name="a"/> to its neighbour <paramref name="b"/>: a straight segment, or with a curve a
    /// cardinal spline through the points around them, so the line still passes through every value.
    /// </summary>
    private void Segment(PathFigure figure, double?[] values, int a, int b)
    {
        var to = At(b, values[b]!.Value);
        var tension = Math.Clamp(Look.Curve, 0, 1) / 3;
        if (tension <= 0)
        {
            figure.Segments.Add(new LineSegment { Point = to });
            return;
        }
        var step = b > a ? 1 : -1;
        var from = At(a, values[a]!.Value);
        var before = a - step >= 0 && a - step < values.Length && values[a - step] is { } p ? At(a - step, p) : from;
        var after = b + step >= 0 && b + step < values.Length && values[b + step] is { } n ? At(b + step, n) : to;
        figure.Segments.Add(new BezierSegment
        {
            Point1 = new Point(from.X + (to.X - before.X) * tension, from.Y + (to.Y - before.Y) * tension),
            Point2 = new Point(to.X - (after.X - from.X) * tension, to.Y - (after.Y - from.Y) * tension),
            Point3 = to
        });
    }
}
