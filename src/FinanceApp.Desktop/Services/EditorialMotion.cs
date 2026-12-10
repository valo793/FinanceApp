using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.ViewManagement;

namespace FinanceApp.Desktop.Services;

/// <summary>One-shot soft dissolve entrance, without timers or layout invalidations.</summary>
public static class EditorialMotion
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(EditorialMotion), new PropertyMetadata(false, Changed));
    public static bool GetEnabled(DependencyObject value) => (bool)value.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject value, bool enabled) => value.SetValue(EnabledProperty, enabled);
    private static void Changed(DependencyObject value, DependencyPropertyChangedEventArgs args)
    {
        if (value is not FrameworkElement element) return;
        element.Loaded -= Enter;
        element.Unloaded -= Leave;
        if ((bool)args.NewValue) { element.Loaded += Enter; element.Unloaded += Leave; }
    }
    private static void Enter(object sender, RoutedEventArgs args)
    {
        if (!FinanceApp.Desktop.Controls.Motion.AnimationsEnabled) return;
        if (sender is not Panel panel) return;
        var index = 0;
        foreach (var child in panel.Children)
        {
            var visual = ElementCompositionPreview.GetElementVisual(child);
            var compositor = visual.Compositor;
            var delay = TimeSpan.FromMilliseconds(Math.Min(index++, 5) * 36);
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.22f, 1f),
                new Vector2(0.36f, 1f));

            visual.CenterPoint = new Vector3(
                (float)(child.ActualSize.X / 2),
                (float)(child.ActualSize.Y / 2),
                0f);

            var opacity = compositor.CreateScalarKeyFrameAnimation();
            opacity.InsertKeyFrame(0f, 0f);
            opacity.InsertKeyFrame(1f, 1f, easing);
            opacity.Duration = TimeSpan.FromMilliseconds(300);
            opacity.DelayTime = delay;

            var scale = compositor.CreateVector3KeyFrameAnimation();
            scale.InsertKeyFrame(0f, new Vector3(0.985f, 0.985f, 1f));
            scale.InsertKeyFrame(1f, Vector3.One, easing);
            scale.Duration = TimeSpan.FromMilliseconds(420);
            scale.DelayTime = delay;

            visual.StartAnimation("Opacity", opacity);
            visual.StartAnimation("Scale", scale);
        }
    }
    private static void Leave(object sender, RoutedEventArgs args)
    {
        if (sender is not Panel panel) return;
        foreach (var child in panel.Children)
        {
            var visual = ElementCompositionPreview.GetElementVisual(child);
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Scale");
            visual.Opacity = 1;
            visual.Scale = Vector3.One;
        }
    }
}
