using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Windows.Foundation;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// What the editor draws around the widgets: the dot grid behind them, and in front the place where a dragged
/// widget will land and the alignment guides it shares with the others.
/// </summary>
internal sealed class StudioOverlay
{
    private readonly StudioCanvas _canvas;
    private readonly FrameworkElement _area;
    private readonly Path _dots = new() { Fill = Parts.Brush("FaGridDotBrush"), IsHitTestVisible = false };
    private readonly Border _drop = new()
    {
        CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), BorderBrush = Parts.Brush("FaPinkBrush"),
        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x1C, 0xF2, 0x5C, 0x9B)), Visibility = Visibility.Collapsed, IsHitTestVisible = false
    };
    private readonly List<Line> _guides = [];
    private bool _gridShown;

    /// <param name="area">The whole workspace: the grid covers it, also where there are no widgets.</param>
    public StudioOverlay(StudioCanvas canvas, FrameworkElement area)
    {
        _canvas = canvas;
        _area = area;
        Back.Children.Add(_dots);
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_dots).Opacity = 0;
        Front.Children.Add(_drop);
        canvas.Arranged += () => { if (_gridShown) DrawDots(); };
    }

    public Canvas Back { get; } = new() { IsHitTestVisible = false };

    public Canvas Front { get; } = new() { IsHitTestVisible = false };

    public void ShowGrid(bool show)
    {
        _gridShown = show;
        if (show) DrawDots();
        StudioMotion.FadeTo(_dots, show ? .9f : 0, Motion.AnimationsEnabled ? MotionTokens.Short : MotionTokens.ReducedFade);
    }

    /// <summary>Brings the grid forward for a moment, after its step changed.</summary>
    public void Pulse()
    {
        if (!_gridShown) return;
        DrawDots();
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(_dots).Opacity = 1;
        _dots.Opacity = 1;
        StudioMotion.After(Motion.AnimationsEnabled ? 900 : 400, () => { if (_gridShown) StudioMotion.FadeTo(_dots, .9f, MotionTokens.Short); });
    }

    /// <summary>The workspace changed size.</summary>
    public void Redraw() { if (_gridShown) DrawDots(); }

    /// <summary>One dot at every snap step (at least every two columns and rows), in a single shape: the grid shows where widgets land.</summary>
    private void DrawDots()
    {
        var width = _canvas.ActualWidth;
        var height = Math.Max(_canvas.ActualHeight, _area.ActualHeight);
        if (width <= 0) return;
        var group = new GeometryGroup();
        var pitch = _canvas.ColumnPitch;
        var step = Math.Max(2, _canvas.Snap);
        for (var row = 0; row * StudioGrid.RowUnit <= height; row += step)
            for (var column = 0; column <= StudioGrid.Columns; column += step)
                group.Children.Add(new EllipseGeometry { Center = new Point(Math.Min(width, column * pitch - _canvas.Gap / 2), row * StudioGrid.RowUnit - _canvas.Gap / 2), RadiusX = 1.1, RadiusY = 1.1 });
        _dots.Data = group;
    }

    public void ShowDrop(Rect? rect)
    {
        if (rect is not { } r) { _drop.Visibility = Visibility.Collapsed; return; }
        _drop.Width = r.Width;
        _drop.Height = r.Height;
        Canvas.SetLeft(_drop, r.X);
        Canvas.SetTop(_drop, r.Y);
        _drop.Visibility = Visibility.Visible;
    }

    public void ShowGuides(IReadOnlyList<Guide> guides)
    {
        while (_guides.Count < guides.Count)
        {
            var line = new Line { Stroke = Parts.Brush("FaPinkBrush"), StrokeThickness = 1, StrokeDashArray = [4, 3], Opacity = .85, IsHitTestVisible = false };
            _guides.Add(line);
            Front.Children.Add(line);
        }
        var pitch = _canvas.ColumnPitch;
        var width = _canvas.ActualWidth;
        var height = _canvas.ActualHeight;
        for (var i = 0; i < _guides.Count; i++)
        {
            var line = _guides[i];
            if (i >= guides.Count) { line.Visibility = Visibility.Collapsed; continue; }
            line.Visibility = Visibility.Visible;
            var guide = guides[i];
            // Lines run through the middle of the gaps, where the cells meet; centres shift the same half gap.
            var at = guide.HalfUnits / 2.0;
            if (guide.Axis == GuideAxis.Vertical)
            {
                var x = Math.Clamp(at * pitch - _canvas.Gap / 2, 0, width);
                (line.X1, line.X2, line.Y1, line.Y2) = (x, x, 0, height);
            }
            else
            {
                var y = Math.Max(0, at * StudioGrid.RowUnit - _canvas.Gap / 2);
                (line.X1, line.X2, line.Y1, line.Y2) = (0, width, y, y);
            }
        }
    }

    public void Clear()
    {
        ShowDrop(null);
        ShowGuides([]);
    }
}
