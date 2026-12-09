using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Composition motion primitives used by the shell, pages, dialogs and flyouts
/// (docs/visual-concepts.html: short, eased, spatially meaningful). Every entry point honours
/// the Windows "Animation effects" setting — when it is off, elements simply appear in place.
/// </summary>
public static class Motion
{
    public static bool AnimationsEnabled { get; set; } = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;

    private static CompositionEasingFunction Ease(Compositor c) =>
        c.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));

    /// <summary>Fade + rise. Used for page sections (staggered) and the dock on sign-in.</summary>
    public static void EnterFromBelow(UIElement element, float distance = 16, int durationMs = 380, int delayMs = 0)
    {
        if (!AnimationsEnabled) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        var duration = TimeSpan.FromMilliseconds(durationMs);
        var delay = TimeSpan.FromMilliseconds(delayMs);

        var fade = c.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, Ease(c));
        fade.Duration = duration;
        fade.DelayTime = delay;
        fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

        var rise = c.CreateVector3KeyFrameAnimation();
        rise.InsertKeyFrame(0f, new Vector3(0, distance, 0));
        rise.InsertKeyFrame(1f, Vector3.Zero, Ease(c));
        rise.Duration = duration;
        rise.DelayTime = delay;
        rise.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Translation", rise);
    }

    /// <summary>Scale 0.96 → 1 with fade, centred. Used by the global search panel and custom modals.</summary>
    public static void PopIn(FrameworkElement element, int durationMs = 260)
    {
        if (!AnimationsEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;

        void Run()
        {
            visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 3, 0);
            var scale = c.CreateVector3KeyFrameAnimation();
            scale.InsertKeyFrame(0f, new Vector3(0.96f, 0.96f, 1f));
            scale.InsertKeyFrame(1f, Vector3.One, Ease(c));
            scale.Duration = TimeSpan.FromMilliseconds(durationMs);
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, Ease(c));
            fade.Duration = TimeSpan.FromMilliseconds(durationMs * 0.8);
            visual.StartAnimation("Scale", scale);
            visual.StartAnimation("Opacity", fade);
        }

        if (element.ActualWidth > 0) Run();
        else
        {
            void OnSized(object s, SizeChangedEventArgs e) { element.SizeChanged -= OnSized; Run(); }
            element.SizeChanged += OnSized;
        }
    }

    /// <summary>Staggered entrance for the direct children of a panel (Bento cards, table rows).</summary>
    public static void Stagger(IEnumerable<UIElement> elements, int stepMs = 45, float distance = 14)
    {
        var i = 0;
        foreach (var element in elements)
        {
            EnterFromBelow(element, distance, 420, i * stepMs);
            i++;
        }
    }

    /// <summary>Hover lift for cards: a 2 px rise and slight scale through implicit Composition animation.</summary>
    public static void AttachHoverLift(FrameworkElement element, float lift = 3)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        element.PointerEntered += (_, _) => Animate(new Vector3(0, -lift, 0));
        element.PointerExited += (_, _) => Animate(Vector3.Zero);
        element.PointerCanceled += (_, _) => Animate(Vector3.Zero);

        void Animate(Vector3 to)
        {
            if (!AnimationsEnabled)
            {
                return;
            }
            var a = c.CreateVector3KeyFrameAnimation();
            a.InsertKeyFrame(1f, to, Ease(c));
            a.Duration = TimeSpan.FromMilliseconds(220);
            visual.StartAnimation("Translation", a);
        }
    }

    public static readonly DependencyProperty HoverLiftProperty = DependencyProperty.RegisterAttached(
        "HoverLift", typeof(bool), typeof(Motion), new PropertyMetadata(false, (d, e) =>
        {
            if (d is FrameworkElement fe && e.NewValue is true) AttachHoverLift(fe);
        }));

    public static bool GetHoverLift(DependencyObject obj) => (bool)obj.GetValue(HoverLiftProperty);
    public static void SetHoverLift(DependencyObject obj, bool value) => obj.SetValue(HoverLiftProperty, value);

    /// <summary>Attach to a panel: its children enter staggered every time the panel is loaded.</summary>
    public static readonly DependencyProperty StaggerChildrenProperty = DependencyProperty.RegisterAttached(
        "StaggerChildren", typeof(bool), typeof(Motion), new PropertyMetadata(false, (d, e) =>
        {
            if (d is Microsoft.UI.Xaml.Controls.Panel panel && e.NewValue is true)
            {
                panel.Loaded += (_, _) => Stagger(panel.Children);
            }
        }));

    public static bool GetStaggerChildren(DependencyObject obj) => (bool)obj.GetValue(StaggerChildrenProperty);
    public static void SetStaggerChildren(DependencyObject obj, bool value) => obj.SetValue(StaggerChildrenProperty, value);
}
