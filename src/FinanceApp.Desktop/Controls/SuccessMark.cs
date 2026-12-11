using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Success Morph (confirmation lab "success"): a ring that, once the action has really finished, fills pink and
/// pops (scale .86 → 1.07 → 1 in .5 s on cubic-bezier(.16,1,.3,1)) while the check mark draws itself
/// (path M15 39 L30 52 L60 20 in a 72 × 72 box, stroke-dashoffset 80 → 0 in .65 s, CSS "ease").
/// <see cref="Busy"/> is the processing state: a 48/97 dashed arc turning once every 1.05 s.
/// Never shown before the real response.
/// </summary>
public sealed class SuccessMark : Grid
{
    private static readonly Color Pink = Color.FromArgb(0xFF, 0xF3, 0x4F, 0x99);
    private readonly Ellipse _disc = new() { Fill = new SolidColorBrush(Pink), Opacity = 0 };
    private readonly Ellipse _ring = new() { Stroke = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0x86, 0xB9)), StrokeThickness = 3 };
    private readonly Path _tick = new()
    {
        Stroke = new SolidColorBrush(Color.FromArgb(0xFF, 0x10, 0x11, 0x17)), StrokeThickness = 8, Opacity = 0,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
    };
    private readonly Viewbox _box;
    private Storyboard? _spin;

    public SuccessMark()
    {
        IsHitTestVisible = false;
        var fig = new PathFigure { StartPoint = new Point(15, 39), IsClosed = false, IsFilled = false };
        fig.Segments.Add(new LineSegment { Point = new Point(30, 52) });
        fig.Segments.Add(new LineSegment { Point = new Point(60, 20) });
        _tick.Data = new PathGeometry { Figures = { fig } };
        var canvas = new Grid { Width = 72, Height = 72 };
        _ring.Margin = new Thickness(13); // r = 23 in the 72 box
        canvas.Children.Add(_ring);
        canvas.Children.Add(_tick);
        _box = new Viewbox { Child = canvas, Margin = new Thickness(0) };
        Children.Add(_disc);
        Children.Add(_box);
        SizeChanged += (_, _) =>
        {
            ElementCompositionPreview.GetElementVisual(this).CenterPoint = new Vector3((float)ActualWidth / 2, (float)ActualHeight / 2, 0);
            // The 68 px glyph inside a 115 px ring of the reference: the drawing takes ~60 % of the disc.
            _box.Margin = new Thickness(ActualWidth * .2);
        };
    }

    /// <summary>Processing: dashed arc turning (the reference's .ring.busy).</summary>
    public void Busy()
    {
        _tick.Opacity = 0; _disc.Opacity = 0; _ring.Opacity = 1;
        _ring.StrokeDashArray = new DoubleCollection { 48 / 3.0, 97 / 3.0 };
        if (!Motion.FadesEnabled) return;
        var rotate = new RotateTransform();
        _ring.RenderTransformOrigin = new Point(.5, .5);
        _ring.RenderTransform = rotate;
        var a = new DoubleAnimation { From = 0, To = 360, Duration = TimeSpan.FromMilliseconds(1050), RepeatBehavior = RepeatBehavior.Forever };
        Storyboard.SetTarget(a, rotate);
        Storyboard.SetTargetProperty(a, "Angle");
        _spin = new Storyboard { Children = { a } };
        _spin.Begin();
    }

    /// <summary>Done: disc fills and pops, the ring hides, the tick draws.</summary>
    public void Done()
    {
        _spin?.Stop(); _spin = null;
        _ring.Opacity = 0;
        _tick.Opacity = 1;
        if (!Motion.FadesEnabled) { _disc.Opacity = 1; return; }
        if (!Motion.AnimationsEnabled)
        {
            _disc.Opacity = 1;
            MotionFx.FadeIn(this);
            return;
        }
        _disc.Opacity = 1;
        var v = ElementCompositionPreview.GetElementVisual(this);
        var c = v.Compositor;
        v.CenterPoint = new Vector3((float)ActualWidth / 2, (float)ActualHeight / 2, 0);
        var pop = c.CreateVector3KeyFrameAnimation();
        var popEase = Motion.Pop(c);
        pop.InsertKeyFrame(0f, new Vector3(.86f, .86f, 1));
        pop.InsertKeyFrame(.6f, new Vector3(1.07f, 1.07f, 1), popEase);
        pop.InsertKeyFrame(1f, Vector3.One, popEase);
        pop.Duration = TimeSpan.FromMilliseconds(500);
        v.StartAnimation("Scale", pop);

        // stroke-dasharray 80 (in user units) / stroke-width 8 = 10 dash units.
        _tick.StrokeDashArray = new DoubleCollection { 10, 10 };
        _tick.StrokeDashOffset = 10;
        var draw = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = true };
        draw.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650)), Value = 0,
            KeySpline = new KeySpline { ControlPoint1 = new Point(.25, .1), ControlPoint2 = new Point(.25, 1) },
        });
        Storyboard.SetTarget(draw, _tick);
        Storyboard.SetTargetProperty(draw, "StrokeDashOffset");
        new Storyboard { Children = { draw } }.Begin();
    }
}
