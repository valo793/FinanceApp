using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.UI.ViewManagement;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Adds a restrained compositor lift to interactive surfaces without changing layout.
/// The effect is skipped when Windows animations are disabled.
/// </summary>
public static class HoverMotion
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled",
        typeof(bool),
        typeof(HoverMotion),
        new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject value) => (bool)value.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject value, bool enabled) => value.SetValue(EnabledProperty, enabled);

    private static void OnEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }

        element.Loaded -= OnLoaded;
        element.Unloaded -= OnUnloaded;
        element.SizeChanged -= OnSizeChanged;
        element.PointerEntered -= OnPointerEntered;
        element.PointerExited -= OnPointerExited;

        if ((bool)args.NewValue)
        {
            element.Loaded += OnLoaded;
            element.Unloaded += OnUnloaded;
            element.SizeChanged += OnSizeChanged;
            element.PointerEntered += OnPointerEntered;
            element.PointerExited += OnPointerExited;
        }
        else
        {
            Reset(element);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement element)
        {
            UpdateCenterPoint(element);
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement element)
        {
            Reset(element);
        }
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (sender is FrameworkElement element)
        {
            UpdateCenterPoint(element);
        }
    }

    private static void OnPointerEntered(object sender, PointerRoutedEventArgs args)
    {
        if (sender is FrameworkElement element)
        {
            AnimateScale(element, 1.008f, 170);
        }
    }

    private static void OnPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (sender is FrameworkElement element)
        {
            AnimateScale(element, 1f, 220);
        }
    }

    private static void AnimateScale(FrameworkElement element, float scale, int durationMilliseconds)
    {
        if (!FinanceApp.Desktop.Controls.Motion.AnimationsEnabled)
        {
            return;
        }

        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var animation = compositor.CreateVector3KeyFrameAnimation();
        var easing = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.22f, 1f),
            new Vector2(0.36f, 1f));

        animation.InsertKeyFrame(1f, new Vector3(scale, scale, 1f), easing);
        animation.Duration = TimeSpan.FromMilliseconds(durationMilliseconds);
        visual.StartAnimation("Scale", animation);
    }

    private static void UpdateCenterPoint(FrameworkElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.CenterPoint = new Vector3(
            (float)(element.ActualWidth / 2),
            (float)(element.ActualHeight / 2),
            0f);
    }

    private static void Reset(FrameworkElement element)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Scale");
        visual.Scale = Vector3.One;
    }
}
