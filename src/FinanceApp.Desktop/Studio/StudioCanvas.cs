using System.Numerics;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.Foundation;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// Places the widgets of a layout on the 48-column grid. Columns share the width, so the same layout fits every
/// window size and DPI; heights are in rows of 8 DIP. A widget whose content needs more room than its cell grows,
/// and what is below it moves down with it, so text is never cut. Widgets that follow their content
/// (<see cref="WidgetPlacement.AutoHeight"/>) and start a row together share its height, like the original rows.
/// </summary>
internal sealed partial class StudioCanvas : Panel
{
    /// <summary>Below this width every widget takes the whole row.</summary>
    public const double StackBelow = 720;

    /// <summary>Widgets set to "Linha inteira" take the whole row below this width.</summary>
    public const double FullRowBelow = 1100;

    private readonly Dictionary<string, Rect> _rects = [];
    private readonly Dictionary<string, Rect> _previous = [];
    private bool _animate;

    /// <summary>While editing, hidden widgets stay in their cell, greyed, so they can be chosen and shown again.</summary>
    public bool ShowHidden { get; set; }

    public DashboardLayout Layout { get; private set; } = new(DashboardLayout.FactoryId, "Padrão");

    /// <summary>The widget that follows the pointer; it is not animated by the layout.</summary>
    public string? Floating { get; set; }

    /// <summary>Where each widget was placed by the last layout pass, in DIP from the top left of the canvas.</summary>
    public IReadOnlyDictionary<string, Rect> Rects => _rects;

    public double Gap => Layout.Gap;
    public int Snap => Layout.Snap;

    public double ColumnPitch => (Math.Max(1, ActualWidth) + Gap) / StudioGrid.Columns;

    public event Action? Arranged;

    public void SetLayout(DashboardLayout layout, bool animate)
    {
        Layout = layout;
        _animate = animate && Motion.AnimationsEnabled;
        InvalidateMeasure();
    }

    public WidgetFrame? Frame(string id) => Children.OfType<WidgetFrame>().FirstOrDefault(x => x.Id == id);

    /// <summary>The rectangle of a cell at the current width, before any growth of the content.</summary>
    public Rect CellRect(Cell cell)
    {
        var pitch = ColumnPitch;
        return new Rect(cell.X * pitch, cell.Y * StudioGrid.RowUnit, Math.Max(1, cell.W * pitch - Gap), Math.Max(1, cell.H * StudioGrid.RowUnit - Gap));
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsFinite(available.Width) && available.Width > 0 ? available.Width : 1328;
        Place(width);
        foreach (var frame in Children.OfType<WidgetFrame>())
            if (!_rects.ContainsKey(frame.Id)) frame.Measure(new Size(0, 0));
        var bottom = _rects.Values.Select(x => x.Bottom).DefaultIfEmpty(0).Max();
        return new Size(width, bottom);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Math.Abs(final.Width - _placedWidth) > .5) Place(final.Width);
        foreach (var child in Children)
        {
            if (child is not WidgetFrame frame) { child.Arrange(new Rect(0, 0, final.Width, final.Height)); continue; }
            if (!_rects.TryGetValue(frame.Id, out var rect)) { frame.Arrange(new Rect(0, 0, 0, 0)); continue; }
            frame.Arrange(rect);
            if (_animate && frame.Id != Floating && _previous.TryGetValue(frame.Id, out var old) && (Math.Abs(old.X - rect.X) > .5 || Math.Abs(old.Y - rect.Y) > .5))
                Glide(frame, (float)(old.X - rect.X), (float)(old.Y - rect.Y));
        }
        _previous.Clear();
        foreach (var (id, rect) in _rects) _previous[id] = rect;
        _animate = false;
        Arranged?.Invoke();
        return final;
    }

    private double _placedWidth;

    private void Place(double width)
    {
        _placedWidth = width;
        _rects.Clear();
        var frames = Children.OfType<WidgetFrame>().ToDictionary(x => x.Id);
        var pitch = (width + Gap) / StudioGrid.Columns;
        var stack = width < StackBelow;
        var widgets = Layout.Widgets.Where(x => frames.ContainsKey(x.Id) && (ShowHidden || !x.Hidden || !stack)).OrderBy(x => x.Y).ThenBy(x => x.X).ToList();

        // Columns of each widget at this width.
        var columns = widgets.ToDictionary(x => x.Id, x => stack || width < FullRowBelow && Responsive(x) == "full" ? (X: 0, W: StudioGrid.Columns) : (x.X, x.W));
        double Width(WidgetPlacement w) => Math.Max(1, columns[w.Id].W * pitch - Gap);

        // Height each widget needs at its width.
        var need = new Dictionary<string, double>();
        bool Folded(WidgetPlacement w) => w.Hidden && !ShowHidden;
        foreach (var widget in widgets)
        {
            if (Folded(widget)) { need[widget.Id] = 0; continue; }
            var frame = frames[widget.Id];
            frame.Measure(new Size(Width(widget), double.PositiveInfinity));
            var cell = Math.Max(1, widget.H * StudioGrid.RowUnit - Gap);
            need[widget.Id] = widget.AutoHeight ? frame.DesiredSize.Height : Math.Max(cell, frame.DesiredSize.Height);
        }
        // Widgets that follow their content and start a row together share its height, and the rows of the
        // tallest of them: what they grow is measured from the same line.
        var nominalBottom = widgets.ToDictionary(x => x.Id, x => x.Y + x.H);
        foreach (var row in widgets.Where(x => x.AutoHeight && !stack && !Folded(x)).GroupBy(x => x.Y))
        {
            var height = row.Max(x => need[x.Id]);
            var bottom = row.Max(x => x.Y + x.H);
            foreach (var widget in row) { need[widget.Id] = height; nominalBottom[widget.Id] = bottom; }
        }

        // Top to bottom: a widget keeps the space the layout leaves above it, plus what the widgets above grew or
        // shrank, and never overlaps one of them.
        var placed = new List<(WidgetPlacement Widget, (int X, int W) Columns, Rect Rect, double Drift)>();
        double stackTop = 0;
        foreach (var widget in widgets)
        {
            var (x, w) = columns[widget.Id];
            double top;
            if (stack)
            {
                top = stackTop;
            }
            else
            {
                var above = placed.Where(p => p.Columns.X < x + w && x < p.Columns.X + p.Columns.W && p.Widget.Y < widget.Y).ToList();
                top = Math.Max(0, widget.Y * StudioGrid.RowUnit + (above.Count == 0 ? 0 : above.Max(p => p.Drift)));
                foreach (var p in above.Where(p => !Folded(p.Widget))) top = Math.Max(top, p.Rect.Bottom + Gap);
            }
            var rect = new Rect(x * pitch, top, Width(widget), need[widget.Id]);
            // A folded widget gives its rows back to the widgets below it.
            var drift = Folded(widget) ? top - (widget.Y + widget.H) * StudioGrid.RowUnit : rect.Bottom + Gap - nominalBottom[widget.Id] * StudioGrid.RowUnit;
            placed.Add((widget, (x, w), rect, drift));
            if (Folded(widget)) continue;
            _rects[widget.Id] = rect;
            stackTop = rect.Bottom + Gap;
        }
    }

    private static string Responsive(WidgetPlacement widget) => widget.Style.GetValueOrDefault("layout.responsive", "proportional");

    private static void Glide(UIElement element, float dx, float dy)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var glide = visual.Compositor.CreateVector3KeyFrameAnimation();
        glide.InsertKeyFrame(0, new Vector3(dx, dy, 0));
        glide.InsertKeyFrame(1, Vector3.Zero, Motion.Ease(visual.Compositor));
        glide.Duration = TimeSpan.FromMilliseconds(MotionTokens.Short);
        visual.StartAnimation("Translation", glide);
    }

    /// <summary>Converts what is on screen back to grid units: auto heights become the height they have now.</summary>
    public DashboardLayout Measured()
    {
        var changed = Layout.Widgets.Select(w =>
        {
            if (!_rects.TryGetValue(w.Id, out var rect) || ActualWidth < StackBelow) return w;
            var y = (int)Math.Round(rect.Y / StudioGrid.RowUnit);
            var h = (int)Math.Ceiling((rect.Height + Gap) / StudioGrid.RowUnit - .01);
            return w with { Y = y, H = Math.Max(w.AutoHeight ? 1 : w.H, h) };
        }).ToList();
        return Layout with { Widgets = LayoutEngine.Resolve(changed, []) };
    }
}
