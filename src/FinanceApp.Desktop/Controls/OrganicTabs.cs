using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Tab strip whose selected tab is one outline with the panel below it: the fillets melt into the panel's top edge.
/// The panel needs a 12 px corner and a 1 px border; the strip overlaps it by 1 px.
/// Both must be children of the same Grid: the strip's z-index only lifts it above its siblings.
/// </summary>
public sealed partial class OrganicTabs : Grid
{
    // The panel's top stroke is centred 0.5 px above the strip's bottom, so the outline's baseline sits there; the
    // fill reaches the bottom to cover the stroke under the tab. 3 px of headroom keep the tab's own top stroke
    // inside the strip. Inset - Fillet puts the first fillet past the panel's corner, on a straight edge.
    private const double TabWidth = 178, NarrowTabWidth = 160, Gap = 8, Inset = 24, Radius = 10, Fillet = 8, StripHeight = 47, TabHeight = 44;

    private readonly Path _fill = Shape(), _outline = Shape();
    private readonly TranslateTransform _fillShift = new(), _outlineShift = new();
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(Inset, 3, 0, 0), Spacing = Gap, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly List<Button> _tabs = [];
    private DispatcherQueueTimer? _morph;
    private double _left, _width, _tabWidth = TabWidth;

    public OrganicTabs()
    {
        Height = StripHeight;
        Margin = new Thickness(0, -3, 0, -1);
        Canvas.SetZIndex(this, 1);
        _fill.Fill = Brush("FaSurfaceBrush");
        _fill.RenderTransform = _fillShift;
        _outline.Stroke = Brush("FaEdgeTopBrush");
        _outline.RenderTransform = _outlineShift;
        Children.Add(_fill);
        Children.Add(_outline);
        Children.Add(_row);
        Unloaded += (_, _) => StopMorph();
        SizeChanged += (_, e) =>
        {
            var width = e.NewSize.Width < 1240 ? NarrowTabWidth : TabWidth;
            if (width == _tabWidth) return;
            _tabWidth = width;
            foreach (var tab in _tabs) tab.Width = width;
            Select(SelectedIndex, animate: false);
        };
    }

    public int SelectedIndex { get; private set; }

    /// <summary>A tab other than the current one was chosen; the owner answers with <see cref="Select"/>.</summary>
    public event Action<int>? Requested;

    private static Path Shape() => new()
    {
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, StrokeThickness = 1, Height = StripHeight, IsHitTestVisible = false
    };

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    public void SetTabs(params (string Label, string Icon)[] tabs)
    {
        foreach (var (label, icon) in tabs)
        {
            var index = _tabs.Count;
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            content.Children.Add(new LineIcon { Kind = icon, Width = 17, Height = 17 });
            content.Children.Add(new TextBlock { Text = label, FontSize = 14.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            var tab = new Button
            {
                Width = _tabWidth, Height = TabHeight, MinHeight = 0, CornerRadius = new CornerRadius(Radius, Radius, 0, 0),
                Style = (Style)Application.Current.Resources["FaLinkButton"], Content = content
            };
            AutomationProperties.SetName(tab, label);
            tab.Click += (_, _) => { if (index != SelectedIndex) Requested?.Invoke(index); };
            _tabs.Add(tab);
            _row.Children.Add(tab);
        }
        Select(0, animate: false);
    }

    public void Select(int index, bool animate)
    {
        SelectedIndex = index;
        for (var i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].Foreground = Brush(i == index ? "FaInkBrush" : "FaMutedBrush");
            AutomationProperties.SetItemStatus(_tabs[i], i == index ? "Selecionada" : "");
        }
        var left = Inset - Fillet + index * (_tabWidth + Gap);
        if (animate && Motion.AnimationsEnabled)
        {
            Morph(left);
            return;
        }
        StopMorph();
        Draw(left, _tabWidth + 2 * Fillet);
    }

    private void Draw(double left, double width)
    {
        (_left, _width) = (left, width);
        double baseline = StripHeight - .5, top = baseline - TabHeight;
        _fill.Data = Geometry(width, top - .5, StripHeight, closed: true);
        _outline.Data = Geometry(width, top, baseline, closed: false);
        _fill.Width = _outline.Width = width;
        _fillShift.X = _outlineShift.X = left;
    }

    private static PathGeometry Geometry(double w, double top, double bottom, bool closed)
    {
        const double r = Radius, f = Fillet;
        static Point P(double x, double y) => new(x, y);
        var figure = new PathFigure { StartPoint = P(0, bottom), IsClosed = closed, IsFilled = closed };
        figure.Segments.Add(new QuadraticBezierSegment { Point1 = P(f, bottom), Point2 = P(f, bottom - f) });
        figure.Segments.Add(new LineSegment { Point = P(f, top + r) });
        figure.Segments.Add(new QuadraticBezierSegment { Point1 = P(f, top), Point2 = P(f + r, top) });
        figure.Segments.Add(new LineSegment { Point = P(w - f - r, top) });
        figure.Segments.Add(new QuadraticBezierSegment { Point1 = P(w - f, top), Point2 = P(w - f, top + r) });
        figure.Segments.Add(new LineSegment { Point = P(w - f, bottom - f) });
        figure.Segments.Add(new QuadraticBezierSegment { Point1 = P(w - f, bottom), Point2 = P(w, bottom) });
        return new PathGeometry { Figures = { figure } };
    }

    private void StopMorph()
    {
        _morph?.Stop();
        _morph = null;
    }

    // Organic Tab Morph: the leading edge sets off first and the trailing edge follows 22 % later, so the outline
    // stretches toward the new tab and contracts into it.
    private void Morph(double toLeft)
    {
        StopMorph();
        const double duration = 260, lag = .22;
        double resting = _tabWidth + 2 * Fillet, fromLeft = _left, fromRight = _left + _width, toRight = toLeft + resting;
        var right = toLeft > fromLeft;
        var clock = Stopwatch.StartNew();
        // Dispatcher timer (~60 Hz) rather than the render tick, which pauses while the window is occluded.
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        _morph = timer;
        timer.Tick += (_, _) =>
        {
            var t = Math.Min(1, clock.ElapsedMilliseconds / duration);
            var lead = Motion.EaseValue(Math.Min(1, t / (1 - lag)));
            var trail = Motion.EaseValue(Math.Clamp((t - lag) / (1 - lag), 0, 1));
            var left = fromLeft + (toLeft - fromLeft) * (right ? trail : lead);
            var end = fromRight + (toRight - fromRight) * (right ? lead : trail);
            Draw(left, Math.Max(resting * .6, end - left));
            if (t >= 1) { StopMorph(); Draw(toLeft, resting); }
        };
        timer.Start();
    }
}
