using System.Numerics;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace FinanceApp.Desktop.Studio;

/// <summary>Move and resize with the pointer. Every gesture is one step of the history.</summary>
internal sealed partial class StudioHost
{
    /// <summary>Pointer travel before a press becomes a drag, so a click only selects.</summary>
    private const double DragThreshold = 4;

    private sealed class Gesture(string primary, ResizeEdges edges, Point start, DashboardLayout from, double ratio)
    {
        public string Primary { get; } = primary;
        public ResizeEdges Edges { get; } = edges;
        public Point Start { get; } = start;
        public DashboardLayout From { get; } = from;
        /// <summary>Height over width of the primary widget, in DIP, when its proportion is locked.</summary>
        public double Ratio { get; } = ratio;
        public Point Last { get; set; } = start;
        public bool Started { get; set; }
        public DashboardLayout? Preview { get; set; }
        public bool IsMove => Edges == ResizeEdges.None;
    }

    private Gesture? _gesture;

    private void OnPress(WidgetFrame frame, ResizeEdges edges, PointerRoutedEventArgs e)
    {
        if (!IsEditing || sender(e) is not UIElement element) return;
        var point = e.GetCurrentPoint(_canvas);
        if (!point.Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        var keys = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)
                   || InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        frame.Surface.Focus(FocusState.Pointer);
        if (keys && edges == ResizeEdges.None)
        {
            Select([frame.Id], additive: true);
            return;
        }
        if (!_selection.Contains(frame.Id)) Select([frame.Id], additive: false);
        element.CapturePointer(e.Pointer);
        Begin(frame.Id, edges, point.Position);

        void Moved(object s, PointerRoutedEventArgs a)
        {
            if (_gesture is null) return;
            Drag(a.GetCurrentPoint(_canvas).Position);
            a.Handled = true;
        }
        void Released(object s, PointerRoutedEventArgs a)
        {
            element.PointerMoved -= Moved;
            element.PointerReleased -= Released;
            element.PointerCaptureLost -= Lost;
            element.ReleasePointerCapture(a.Pointer);
            End();
        }
        void Lost(object s, PointerRoutedEventArgs a)
        {
            element.PointerMoved -= Moved;
            element.PointerReleased -= Released;
            element.PointerCaptureLost -= Lost;
            End();
        }
        element.PointerMoved += Moved;
        element.PointerReleased += Released;
        element.PointerCaptureLost += Lost;

        static object? sender(PointerRoutedEventArgs args) => args.OriginalSource is DependencyObject source ? Owner(source) : null;
    }

    /// <summary>The surface or handle that received the press: the element that takes the pointer.</summary>
    private static UIElement? Owner(DependencyObject source)
    {
        for (var at = source; at is not null; at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at))
            if (at is WidgetFrame.Handle or WidgetFrame.MoveSurface) return (UIElement)at;
        return null;
    }

    /// <summary>Starts a move (no edges) or a resize of the selection, from a point on the canvas.</summary>
    public void Begin(string id, ResizeEdges edges, Point at)
    {
        var from = _canvas.Measured();
        var ratio = 0d;
        if (!edges.Equals(ResizeEdges.None) && from.Find(id) is { } widget && widget.Style.GetValueOrDefault("layout.ratio") == "locked" && _canvas.Rects.TryGetValue(id, out var rect))
            ratio = rect.Height / Math.Max(1, rect.Width);
        _gesture = new Gesture(id, edges, at, from, ratio);
    }

    public void Drag(Point at)
    {
        if (_gesture is not { } g) return;
        g.Last = at;
        var dxPx = at.X - g.Start.X;
        var dyPx = at.Y - g.Start.Y;
        if (!g.Started)
        {
            if (Math.Abs(dxPx) < DragThreshold && Math.Abs(dyPx) < DragThreshold) return;
            g.Started = true;
            Lift(true);
        }

        var dx = (int)Math.Round(dxPx / _canvas.ColumnPitch);
        var dy = (int)Math.Round(dyPx / StudioGrid.RowUnit);
        var snap = Math.Max(1, g.From.Snap);
        var primary = g.From.Find(g.Primary)!;
        var kind = WidgetCatalog.Find(primary.Kind)!;
        var others = g.From.Widgets.Where(x => !_selection.Contains(x.Id)).Select(x => x.Cell).ToList();
        IReadOnlyList<Guide> guides;
        List<WidgetPlacement> changed;
        if (g.IsMove)
        {
            var cell = LayoutEngine.Move(primary.Cell, dx, dy, snap);
            (cell, guides) = Guides ? LayoutEngine.Guides(cell, others, Math.Max(1, snap)) : (cell, []);
            int mx = cell.X - primary.X, my = cell.Y - primary.Y;
            changed = _selection.Select(g.From.Find).OfType<WidgetPlacement>().Select(w => w.At(LayoutEngine.Move(w.Cell, mx, my, 1))).ToList();
            _overlay.ShowDrop(_canvas.CellRect(cell));
            _canvas.Frame(g.Primary)?.ShowTag($"{kind.Name} · X {cell.X} · Y {cell.Y}");
        }
        else
        {
            var cell = LayoutEngine.Resize(primary.Cell, g.Edges, dx, dy, snap, kind.MinW, kind.MinH);
            (cell, guides) = Guides ? LayoutEngine.Guides(cell, others, Math.Max(1, snap), g.Edges) : (cell, []);
            if (g.Ratio > 0)
            {
                var width = _canvas.CellRect(cell).Width;
                cell = cell with { H = Math.Max(kind.MinH, (int)Math.Round((width * g.Ratio + _canvas.Gap) / StudioGrid.RowUnit)) };
            }
            var vertical = g.Edges.HasFlag(ResizeEdges.Top) || g.Edges.HasFlag(ResizeEdges.Bottom) || g.Ratio > 0;
            changed = [primary.At(cell) with { AutoHeight = primary.AutoHeight && !vertical }];
            _overlay.ShowDrop(null);
            _canvas.Frame(g.Primary)?.ShowTag($"{kind.Name} · L {cell.W} · A {cell.H}");
        }

        var next = g.From.Replace(changed);
        next = next with { Widgets = LayoutEngine.Resolve(next.Widgets, g.IsMove ? _selection : [g.Primary]) };
        _overlay.ShowGuides(guides);
        if (g.Preview is null || !g.Preview.Equivalent(next))
        {
            g.Preview = next;
            _canvas.Floating = g.IsMove ? g.Primary : null;
            _canvas.SetLayout(next, animate: true);
        }
        Follow();
    }

    /// <summary>Keeps the moving widgets under the pointer while the layout places them in their snapped cell.</summary>
    private void Follow()
    {
        if (_gesture is not { IsMove: true, Started: true } g) return;
        foreach (var id in _selection)
        {
            if (_canvas.Frame(id) is not { } frame || g.From.Find(id) is not { } start || !_canvas.Rects.TryGetValue(id, out var now)) continue;
            var origin = _canvas.CellRect(start.Cell);
            var startRect = _startRects.GetValueOrDefault(id, origin);
            var offset = new Vector3((float)(startRect.X + g.Last.X - g.Start.X - now.X), (float)(startRect.Y + g.Last.Y - g.Start.Y - now.Y), 0);
            ElementCompositionPreview.SetIsTranslationEnabled(frame, true);
            var visual = ElementCompositionPreview.GetElementVisual(frame);
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", offset);
        }
    }

    private readonly Dictionary<string, Rect> _startRects = [];

    public void End()
    {
        if (_gesture is not { } g) return;
        _gesture = null;
        _overlay.Clear();
        _canvas.Floating = null;
        if (!g.Started || g.Preview is null)
        {
            PaintSelection();
            return;
        }
        Lift(false);
        _history.Push(g.Preview, g.IsMove ? "Mover" : "Redimensionar");
        Show(g.Preview, animate: true);
        foreach (var id in _selection) _canvas.Frame(id)?.ShowTag(null);
    }

    /// <summary>Raises the moving widgets above the others, with a deeper shadow, and lets them settle back.</summary>
    private void Lift(bool up)
    {
        _startRects.Clear();
        if (up)
            foreach (var id in _selection)
                if (_canvas.Rects.TryGetValue(id, out var rect)) _startRects[id] = rect;
        foreach (var id in _selection)
        {
            if (_canvas.Frame(id) is not { } frame) continue;
            Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(frame, up ? 10 : 0);
            frame.Lift(up && _gesture?.IsMove != false);
            if (up) continue;
            var visual = ElementCompositionPreview.GetElementVisual(frame);
            var current = visual.Properties.TryGetVector3("Translation", out var value) == Microsoft.UI.Composition.CompositionGetValueStatus.Succeeded ? value : Vector3.Zero;
            if (!Motion.AnimationsEnabled || current == Vector3.Zero)
            {
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
                continue;
            }
            // Settles from where it was dropped into its cell (the layout has already placed it there).
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                var settle = visual.Compositor.CreateVector3KeyFrameAnimation();
                settle.InsertKeyFrame(0, current);
                settle.InsertKeyFrame(1, Vector3.Zero, Motion.Settle(visual.Compositor));
                settle.Duration = TimeSpan.FromMilliseconds(MotionTokens.Short);
                visual.StartAnimation("Translation", settle);
            });
        }
    }

    /// <summary>DEBUG probe and tests: a whole gesture from a press to a release, in steps, as the pointer would make it.</summary>
    public void Simulate(string id, ResizeEdges edges, double dx, double dy, int steps, Action? done = null)
    {
        if (!IsEditing || !_canvas.Rects.TryGetValue(id, out var rect)) return;
        if (!_selection.Contains(id)) Select([id], additive: false);
        var start = new Point(rect.X + rect.Width / 2, rect.Y + 20);
        Begin(id, edges, start);
        var i = 0;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(24);
        timer.Tick += (_, _) =>
        {
            i++;
            var t = Motion.EaseValue(Math.Min(1, i / (double)steps));
            Drag(new Point(start.X + dx * t, start.Y + dy * t));
            if (i < steps) return;
            timer.Stop();
            End();
            done?.Invoke();
        };
        timer.Start();
    }
}
