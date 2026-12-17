using System.Numerics;
using FinanceApp.Desktop.Controls;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace FinanceApp.Desktop.Studio;

/// <summary>Motion of the editor, on the tokens and levels of the Motion System.</summary>
internal static class StudioMotion
{
    private static readonly HashSet<Microsoft.UI.Dispatching.DispatcherQueueTimer> Pending = [];

    /// <summary>Runs once after a delay. The timer is kept until it fires: a timer nobody holds can be collected and never fire.</summary>
    public static void After(int milliseconds, Action action)
    {
        var timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { Pending.Remove(timer); action(); };
        Pending.Add(timer);
        timer.Start();
    }

    public static void FadeTo(UIElement element, float to, int ms)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!Motion.FadesEnabled) { visual.Opacity = to; return; }
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, to, Motion.Ease(visual.Compositor));
        fade.Duration = TimeSpan.FromMilliseconds(ms);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Rounded drop shadow under an element, faded in or out (the lift while dragging).</summary>
    public static void Shadow(FrameworkElement host, float corner, bool show)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        if (ElementCompositionPreview.GetElementChildVisual(host) is not SpriteVisual sprite)
        {
            if (!show) return;
            var geometry = compositor.CreateRoundedRectangleGeometry();
            geometry.CornerRadius = new Vector2(corner, corner);
            var shape = compositor.CreateSpriteShape(geometry);
            shape.FillBrush = compositor.CreateColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x10, 0x10, 0x14));
            var shapes = compositor.CreateShapeVisual();
            shapes.Shapes.Add(shape);
            var surface = compositor.CreateVisualSurface();
            surface.SourceVisual = shapes;
            var mask = compositor.CreateSurfaceBrush(surface);
            mask.Stretch = CompositionStretch.None;
            sprite = compositor.CreateSpriteVisual();
            sprite.Brush = mask;
            var shadow = compositor.CreateDropShadow();
            shadow.BlurRadius = 34;
            shadow.Offset = new Vector3(0, 16, 0);
            shadow.Color = Windows.UI.Color.FromArgb(0xFF, 0x02, 0x02, 0x05);
            shadow.Mask = mask;
            sprite.Shadow = shadow;
            sprite.Opacity = 0;
            ElementCompositionPreview.SetElementChildVisual(host, sprite);
            void Size()
            {
                var size = new Vector2((float)host.ActualWidth, (float)host.ActualHeight);
                geometry.Size = shapes.Size = surface.SourceSize = sprite.Size = size;
            }
            host.SizeChanged += (_, _) => Size();
            Size();
        }
        if (!Motion.FadesEnabled) { sprite.Opacity = show ? .7f : 0; return; }
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, show ? .7f : 0, Motion.Ease(compositor));
        fade.Duration = TimeSpan.FromMilliseconds(Motion.AnimationsEnabled ? MotionTokens.Fast : MotionTokens.ReducedFade);
        sprite.StartAnimation("Opacity", fade);
    }

    /// <summary>A still rounded shadow under a card: its shadow and elevation properties.</summary>
    public static void Ambient(FrameworkElement host, float corner, float blur, float offset, float opacity)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        if (ElementCompositionPreview.GetElementChildVisual(host) is not SpriteVisual sprite)
        {
            if (opacity <= 0) return;
            sprite = Shaped(host, compositor, corner);
        }
        if (sprite.Shadow is DropShadow shadow)
        {
            shadow.BlurRadius = blur;
            shadow.Offset = new Vector3(0, offset, 0);
        }
        sprite.Opacity = opacity;
    }

    private static SpriteVisual Shaped(FrameworkElement host, Compositor compositor, float corner)
    {
        var geometry = compositor.CreateRoundedRectangleGeometry();
        geometry.CornerRadius = new Vector2(corner, corner);
        var shape = compositor.CreateSpriteShape(geometry);
        shape.FillBrush = compositor.CreateColorBrush(Windows.UI.Color.FromArgb(0xFF, 0x10, 0x10, 0x14));
        var shapes = compositor.CreateShapeVisual();
        shapes.Shapes.Add(shape);
        var surface = compositor.CreateVisualSurface();
        surface.SourceVisual = shapes;
        var mask = compositor.CreateSurfaceBrush(surface);
        mask.Stretch = CompositionStretch.None;
        var sprite = compositor.CreateSpriteVisual();
        sprite.Brush = mask;
        var shadow = compositor.CreateDropShadow();
        shadow.Color = Windows.UI.Color.FromArgb(0xFF, 0x02, 0x02, 0x05);
        shadow.Mask = mask;
        sprite.Shadow = shadow;
        sprite.Opacity = 0;
        ElementCompositionPreview.SetElementChildVisual(host, sprite);
        void Size()
        {
            var size = new Vector2((float)host.ActualWidth, (float)host.ActualHeight);
            geometry.Size = shapes.Size = surface.SourceSize = sprite.Size = size;
        }
        host.SizeChanged += (_, _) => Size();
        Size();
        return sprite;
    }

    /// <summary>Scale around the centre: the lift of a dragged widget (Completo only).</summary>
    public static void ScaleTo(FrameworkElement element, float scale)
    {
        if (!Motion.AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
        var grow = visual.Compositor.CreateVector3KeyFrameAnimation();
        grow.InsertKeyFrame(1, new Vector3(scale, scale, 1), Motion.Settle(visual.Compositor));
        grow.Duration = TimeSpan.FromMilliseconds(MotionTokens.Fast);
        visual.StartAnimation("Scale", grow);
    }
}
