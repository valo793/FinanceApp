using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using VirtualKey = Windows.System.VirtualKey;

namespace FinanceApp.Desktop.Controls.Charts;

/// <summary>
/// Axis, grid, tooltip and value morph shared by the charts. Subclasses only place and draw their marks.
/// The pointer, or the arrow keys when the chart has focus, choose a position.
/// </summary>
public abstract partial class ChartSurface : UserControl
{
    /// <summary>Grid that holds the chart and its legend. Kept here because Parent is null while the page is out of the window.</summary>
    internal Grid? LegendLayout { get; set; }

    private const double LabelGap = 14, LabelHeight = 24, TooltipWidth = 236;
    private const int MorphMs = 450;

    private readonly Canvas _frame = new();
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly StackPanel _tooltipText = new() { Spacing = 3 };
    private readonly Border _tooltip;
    private readonly DispatcherQueueTimer _timer;
    private readonly Stopwatch _clock = new();
    private ChartData? _data;
    private ChartScale _scale = new(0, 1, 1);
    private double?[][] _from = [], _to = [];
    private int _duration;
    private bool _entering;
    private string? _waitingForLayout;
    private int? _hover;

    protected ChartSurface()
    {
        _tooltip = new Border
        {
            Background = Brush("FaRaisedBrush"), BorderBrush = Brush("FaLineBrush"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(13, 9, 13, 11), MaxWidth = TooltipWidth,
            Child = _tooltipText, Visibility = Visibility.Collapsed, IsHitTestVisible = false
        };
        var root = new Grid { Background = Brush("FaTransparentBrush") };
        root.Children.Add(_frame);
        root.Children.Add(Marks);
        root.Children.Add(_labels);
        root.Children.Add(_overlay);
        _overlay.Children.Add(_tooltip);
        Content = root;

        IsTabStop = true;
        UseSystemFocusVisuals = true;
        FocusVisualMargin = new Thickness(-6);
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(16);
        _timer.Tick += (_, _) => Step();
        SizeChanged += (_, _) =>
        {
            if (_waitingForLayout is { } key)
            {
                _waitingForLayout = null;
                Start(key, sameAxis: false);
                return;
            }
            DrawFrame();
            DrawMarks(Current());
            DrawLabels();
            ShowPosition();
        };
        Unloaded += (_, _) => Finish();
        root.PointerMoved += (_, e) => Hover(IndexAt(e.GetCurrentPoint(root).Position.X));
        root.PointerPressed += (_, e) => Hover(IndexAt(e.GetCurrentPoint(root).Position.X));
        root.PointerExited += (_, e) => { if (e.Pointer.PointerDeviceType != PointerDeviceType.Touch) Hover(null); };
        LostFocus += (_, _) => Hover(null);
        KeyDown += (_, e) =>
        {
            if (_data is null || e.Key is not (VirtualKey.Left or VirtualKey.Right)) return;
            var last = _data.Labels.Count - 1;
            Hover(Math.Clamp((_hover ?? last) + (e.Key == VirtualKey.Right ? 1 : _hover is null ? 0 : -1), 0, last));
            e.Handled = true;
        };
    }

    protected Canvas Marks { get; } = new();

    /// <summary>Set by the dashboard studio; the default draws the FinanceApp design.</summary>
    public ChartStyle Look { get; private set; } = ChartStyle.Default;

    /// <summary>The data last shown and its reveal key, so a chart of another type can show the same.</summary>
    public ChartData? Data => _data;

    public string? RevealKey { get; private set; }

    /// <summary>Raised after each <see cref="Show"/>.</summary>
    public event Action<ChartData, string>? Shown;

    public void SetLook(ChartStyle look)
    {
        if (look == Look) return;
        var rescale = look.ForceZero != Look.ForceZero;
        Look = look;
        LookChanged();
        if (_data is null) return;
        if (rescale)
        {
            Show(_data, RevealKey ?? "");
            return;
        }
        DrawFrame();
        DrawMarks(Current());
        DrawLabels();
        ShowPosition();
    }

    /// <summary>The marks must be rebuilt with the new look.</summary>
    protected virtual void LookChanged() { }

    /// <summary>Colour of a series: the studio's colour for its position, or its own.</summary>
    protected Brush SeriesBrush(int index) =>
        Look.SeriesColors.TryGetValue(index, out var color) ? new SolidColorBrush(color) : Brush(Series[index].BrushKey);

    protected Windows.UI.Color SeriesColor(int index) =>
        Look.SeriesColors.TryGetValue(index, out var color) ? color : ((SolidColorBrush)Brush(Series[index].BrushKey)).Color;

    /// <summary>Where the value label of a point goes, above the mark.</summary>
    protected virtual Windows.Foundation.Point LabelAt(int index, double value) => new(XOf(index), YOf(value));
    protected Canvas Overlay => _overlay;
    protected Rect Plot { get; private set; }
    protected IReadOnlyList<ChartSeries> Series => _data?.Series ?? [];
    protected IReadOnlyList<ChartMarker> Markers => _data?.Markers ?? [];
    protected int Count => _data?.Labels.Count ?? 0;

    protected static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    protected abstract double XOf(int index);

    /// <summary>Values go from 0 at the bottom of the axis to 1 at the top.</summary>
    protected abstract void DrawMarks(double?[][] values);

    protected abstract void DrawPosition(int? hovered, double?[][] values);

    /// <summary>Returns true when the subclass animates its own first appearance.</summary>
    protected virtual bool Enter() => false;

    protected virtual double StaggerMs => 0;

    protected double YOf(double value) => Plot.Bottom - value * Plot.Height;

    /// <summary>Position of zero, or the closest edge of the axis.</summary>
    protected double ZeroLine => Math.Clamp(_scale.PositionOf(0), 0, 1);

    /// <param name="revealKey">The entrance runs once per session for each key; later changes morph.</param>
    public void Show(ChartData data, string revealKey)
    {
        var before = _data is null ? null : Current();
        var names = _data?.Series.Select(x => x.Name).ToList();
        var sameAxis = _data?.Labels.Count == data.Labels.Count;
        _data = data;
        RevealKey = revealKey;
        _scale = ChartScale.For(data.Series.SelectMany(x => x.Values).OfType<double>(), data.IncludeZero || Look.ForceZero);
        _to = data.Series.Select(x => x.Values.Select(v => v is { } value ? _scale.PositionOf(value) : (double?)null).ToArray()).ToArray();
        _from = data.Series.Select((x, i) => sameAxis && names!.IndexOf(x.Name) is >= 0 and var old
            ? before![old]
            : _to[i].Select(v => v is null ? null : (double?)ZeroLine).ToArray()).ToArray();
        AutomationProperties.SetName(this, data.Summary);
        _hover = null;
        _timer.Stop();
        _clock.Reset();
        if (ActualWidth > 0) Start(revealKey, sameAxis);
        else _waitingForLayout = revealKey;
        Shown?.Invoke(data, revealKey);
    }

    private void Start(string revealKey, bool sameAxis)
    {
        _entering = Motion.FirstReveal(revealKey) || !sameAxis;
        DrawFrame();
        if (Plot.Width <= 0 || !Motion.AnimationsEnabled || _entering && Enter())
        {
            _from = _to;
            DrawMarks(_to);
            DrawLabels();
            if (_entering && Plot.Width > 0 && !Motion.AnimationsEnabled && Motion.FadesEnabled) MotionFx.FadeIn(Marks);
            ShowPosition();
            return;
        }

        _duration = _entering ? MotionTokens.Long : MorphMs;
        _clock.Start();
        Motion.LiveTimers.Add(_timer);
        _timer.Start();
        Step();
    }

    private void Step()
    {
        if (_clock.ElapsedMilliseconds >= _duration + (_entering ? StaggerMs * Count : 0))
        {
            Finish();
            return;
        }
        DrawMarks(Current());
        ShowPosition();
    }

    private void Finish()
    {
        _timer.Stop();
        Motion.LiveTimers.Remove(_timer);
        _clock.Reset();
        _from = _to;
        if (_data is null) return;
        DrawMarks(_to);
        DrawLabels();
        ShowPosition();
    }

    private readonly Canvas _labels = new() { IsHitTestVisible = false };

    /// <summary>Value of each point of the first series, in the axis format; hidden while the marks move.</summary>
    private void DrawLabels()
    {
        _labels.Children.Clear();
        if (!Look.DataLabels || _data is null || _data.Series.Count == 0 || Plot.Width <= 0 || _clock.IsRunning) return;
        var values = _data.Series[0].Values;
        var every = Math.Max(1, (int)Math.Ceiling(values.Count / Math.Max(1, Plot.Width / 46)));
        for (var i = values.Count - 1; i >= 0; i -= every)
        {
            if (values[i] is not { } value || _to[0][i] is not { } at) continue;
            var label = new TextBlock
            {
                Text = _data.AxisText(value), Style = (Style)Application.Current.Resources["FaMicroText"],
                Foreground = Look.LabelColor is { } c ? new SolidColorBrush(c) : Brush("FaInkBrush")
            };
            if (Look.LabelFontSize is { } size) label.FontSize = size;
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var point = LabelAt(i, at);
            Canvas.SetLeft(label, Math.Clamp(point.X - label.DesiredSize.Width / 2, 0, Math.Max(0, ActualWidth - label.DesiredSize.Width)));
            Canvas.SetTop(label, Math.Max(0, point.Y - label.DesiredSize.Height - 4));
            _labels.Children.Add(label);
        }
    }

    private double?[][] Current()
    {
        if (!_clock.IsRunning) return _to;
        return _to.Select((series, s) => series.Select((to, i) =>
        {
            var delay = _entering ? StaggerMs * i : 0;
            var t = Motion.EaseValue(Math.Clamp((_clock.Elapsed.TotalMilliseconds - delay) / _duration, 0, 1));
            return to is { } end ? (_from[s][i] ?? end) is var start ? start + (end - start) * t : end : (double?)null;
        }).ToArray()).ToArray();
    }

    private void DrawFrame()
    {
        _frame.Children.Clear();
        if (_data is null || ActualWidth < 80 || ActualHeight < 60)
        {
            Plot = new Rect();
            return;
        }

        var look = Look;
        var ticks = _scale.Ticks.Select(value => (Value: value, Label: Label(_data.AxisText(value)))).ToList();
        var left = look.AxisY ? ticks.Max(x => x.Label.DesiredSize.Width) + LabelGap : 6;
        var bottom = look.AxisX ? LabelHeight : 6;
        Plot = new Rect(left, 8, Math.Max(1, ActualWidth - left - 12), Math.Max(1, ActualHeight - 8 - bottom));
        foreach (var (value, label) in ticks)
        {
            var y = Math.Round(YOf(_scale.PositionOf(value))) + .5;
            if (look.Grid) _frame.Children.Add(new Line { X1 = Plot.Left, X2 = Plot.Right, Y1 = y, Y2 = y, Stroke = Brush("FaLineBrush"), StrokeThickness = 1 });
            if (look.AxisY) Place(label, 0, y - label.DesiredSize.Height / 2);
        }
        DrawGuides();

        var labels = _data.Labels.Select(Label).ToList();
        if (labels.Count == 0 || !look.AxisX) return;
        var room = labels.Max(x => x.DesiredSize.Width) + 8;
        var spacing = labels.Count > 1 ? (XOf(labels.Count - 1) - XOf(0)) / (labels.Count - 1) : room;
        var every = Math.Max(1, (int)Math.Ceiling(room / Math.Max(1, spacing)));
        for (var i = labels.Count - 1; i >= 0; i -= every)
        {
            var width = labels[i].DesiredSize.Width;
            Place(labels[i], Math.Min(XOf(i) - width / 2, ActualWidth - width), Plot.Bottom + 8);
        }

        TextBlock Label(string text)
        {
            var label = new TextBlock { Text = text, Style = (Style)Application.Current.Resources["FaMicroText"] };
            if (look.AxisFontSize is { } size) label.FontSize = size;
            if (look.AxisColor is { } color) label.Foreground = new SolidColorBrush(color);
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return label;
        }

        void Place(TextBlock label, double x, double y)
        {
            Canvas.SetLeft(label, Math.Max(0, x));
            Canvas.SetTop(label, y);
            _frame.Children.Add(label);
        }
    }

    /// <summary>Reference line and the linear trend of the first series.</summary>
    private void DrawGuides()
    {
        if (_data is null || Plot.Width <= 0) return;
        var look = Look;
        double? reference = look.Reference switch
        {
            ReferenceMode.Zero => 0,
            ReferenceMode.Average => _data.Series.FirstOrDefault()?.Values.OfType<double>().DefaultIfEmpty().Average(),
            ReferenceMode.Value => look.ReferenceValue,
            _ => null
        };
        if (reference is { } r)
        {
            var at = _scale.PositionOf(r);
            if (at is >= -.001 and <= 1.001)
            {
                var y = Math.Round(YOf(at)) + .5;
                _frame.Children.Add(new Line { X1 = Plot.Left, X2 = Plot.Right, Y1 = y, Y2 = y, Stroke = Brush("FaSoftBrush"), StrokeThickness = 1.2, StrokeDashArray = [5, 4], Opacity = .9 });
                var text = new TextBlock { Text = _data.AxisText(r), Style = (Style)Application.Current.Resources["FaMicroText"], Foreground = Brush("FaSoftBrush") };
                text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(text, Math.Max(0, Plot.Right - text.DesiredSize.Width));
                Canvas.SetTop(text, Math.Max(0, y - text.DesiredSize.Height - 2));
                _frame.Children.Add(text);
            }
        }
        if (!look.Trend || _data.Series.Count == 0) return;
        var points = _data.Series[0].Values.Select((v, i) => (i, v)).Where(x => x.v is not null).Select(x => (X: (double)x.i, Y: _scale.PositionOf(x.v!.Value))).ToList();
        if (points.Count < 2) return;
        double mx = points.Average(p => p.X), my = points.Average(p => p.Y);
        var den = points.Sum(p => (p.X - mx) * (p.X - mx));
        var slope = den == 0 ? 0 : points.Sum(p => (p.X - mx) * (p.Y - my)) / den;
        double First(double x) => my + slope * (x - mx);
        var (a, b) = (points[0].X, points[^1].X);
        _frame.Children.Add(new Line
        {
            X1 = XOf((int)a), X2 = XOf((int)b), Y1 = YOf(First(a)), Y2 = YOf(First(b)), Stroke = SeriesBrush(0), StrokeThickness = 1.6,
            StrokeDashArray = [4, 3], Opacity = .75, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        });
    }

    private int? IndexAt(double x)
    {
        if (Count == 0 || x < Plot.Left - 12 || x > ActualWidth) return null;
        return Enumerable.Range(0, Count).MinBy(i => Math.Abs(XOf(i) - x));
    }

    internal void Hover(int? index)
    {
        if (_hover == index) return;
        _hover = index;
        ShowPosition();
    }

    private void ShowPosition()
    {
        if (_data is null || Plot.Width <= 0) return;
        var values = Current();
        DrawPosition(_hover, values);
        if (_hover is not { } index || !Look.Tooltips)
        {
            _tooltip.Visibility = Visibility.Collapsed;
            return;
        }

        var (title, body) = _data.Detail(index);
        _tooltipText.Children.Clear();
        _tooltipText.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.Resources["FaEyebrowText"], TextWrapping = TextWrapping.Wrap });
        _tooltipText.Children.Add(new TextBlock { Text = AnalyticsText.Prose(body), FontSize = 12, LineHeight = 17, Foreground = Brush("FaInkBrush"), TextWrapping = TextWrapping.Wrap });
        // A collapsed element measures as zero.
        var appearing = _tooltip.Visibility == Visibility.Collapsed;
        _tooltip.Visibility = Visibility.Visible;
        _tooltip.Measure(new Size(TooltipWidth, double.PositiveInfinity));
        var size = _tooltip.DesiredSize;
        var x = XOf(index) + 16;
        if (x + size.Width > ActualWidth) x = XOf(index) - 16 - size.Width;
        var top = values.Select(x => x[index]).OfType<double>().DefaultIfEmpty(.5).Max();
        Canvas.SetLeft(_tooltip, Math.Max(0, x));
        Canvas.SetTop(_tooltip, Math.Clamp(YOf(top) - size.Height - 10, 0, Math.Max(0, ActualHeight - size.Height)));
        Canvas.SetZIndex(_tooltip, 10);
        if (appearing && Motion.FadesEnabled) MotionFx.FadeInOver(_tooltip, Motion.AnimationsEnabled ? MotionTokens.Fast : MotionTokens.ReducedFade);
    }
}
