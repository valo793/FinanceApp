using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Animation;

namespace FinanceApp.Desktop.Controls;

/// <summary>How much motion the user wants (Configurações → Movimento).</summary>
public enum MotionPreference
{
    /// <summary>Completo: spatial motion (rise, scale, slide) plus fades.</summary>
    Full,
    /// <summary>Reduzido: short opacity cross-fades only, no movement.</summary>
    Reduced,
    /// <summary>Desativado: everything appears in place.</summary>
    Off,
}

/// <summary>
/// Motion tokens from the COMPOSE.SYSTEM v0.9 micro-animation reference
/// (--ease: cubic-bezier(.22,1,.36,1); settle: cubic-bezier(.2,.8,.2,1); pop: cubic-bezier(.16,1,.3,1)).
/// Durations are in milliseconds. docs/motion/spec.md lists where each one is used.
/// </summary>
public static class MotionTokens
{
    public static readonly Vector2 EaseP1 = new(0.22f, 1f), EaseP2 = new(0.36f, 1f);
    public static readonly Vector2 SettleP1 = new(0.2f, 0.8f), SettleP2 = new(0.2f, 1f);
    public static readonly Vector2 PopP1 = new(0.16f, 1f), PopP2 = new(0.3f, 1f);

    /// <summary>Colour / border / background state changes (reference: .15–.2s).</summary>
    public const int Micro = 170;
    /// <summary>Press feedback, small reveals, tooltips.</summary>
    public const int Fast = 240;
    /// <summary>Menus, flyouts, dock indicator, list item entrance (.35–.45s).</summary>
    public const int Short = 380;
    /// <summary>Page sections, modal open, tab change (.55–.65s).</summary>
    public const int Medium = 560;
    /// <summary>Hero numbers, charts drawing, large layout moves (.7–.75s).</summary>
    public const int Long = 720;
    /// <summary>Opacity-only fade used for every movement when the preference is Reduzido.</summary>
    public const int ReducedFade = 140;
    /// <summary>Delay between staggered siblings.</summary>
    public const int StaggerStep = 55;
}

/// <summary>
/// Composition motion primitives used by the shell, pages, dialogs and flyouts. Every entry point
/// honours <see cref="Level"/>: the user's preference, capped by the Windows "Animation effects" setting
/// (Windows off ⇒ at most Reduzido). Reduced motion keeps short opacity fades and never moves things.
/// </summary>
public static class Motion
{
    private static readonly string PreferencePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinanceApp", "motion.txt");

    private static readonly Windows.UI.ViewManagement.UISettings SystemSettings = new();
    private static MotionPreference _preference = LoadPreference();

    /// <summary>Raised (on an arbitrary thread) when the effective level changes.</summary>
    public static event EventHandler? LevelChanged;

    static Motion()
    {
        SystemSettings.AnimationsEnabledChanged += (_, _) => LevelChanged?.Invoke(null, EventArgs.Empty);
    }

    public static MotionPreference Preference
    {
        get => _preference;
        set
        {
            if (_preference == value) return;
            _preference = value;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath)!);
                File.WriteAllText(PreferencePath, value.ToString());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            LevelChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>Windows "Animation effects" (Settings → Accessibility → Visual effects).</summary>
    public static bool SystemAnimationsEnabled => SystemSettings.AnimationsEnabled;

    /// <summary>The level actually applied.</summary>
    public static MotionPreference Level =>
        _preference == MotionPreference.Off ? MotionPreference.Off
        : !SystemAnimationsEnabled ? MotionPreference.Reduced
        : _preference;

    /// <summary>Spatial motion (translate / scale / slide) is allowed.</summary>
    public static bool AnimationsEnabled => Level == MotionPreference.Full;

    /// <summary>At least opacity fades are allowed.</summary>
    public static bool FadesEnabled => Level != MotionPreference.Off;

    private static MotionPreference LoadPreference()
    {
        try
        {
            if (File.Exists(PreferencePath) && Enum.TryParse<MotionPreference>(File.ReadAllText(PreferencePath).Trim(), out var p))
                return p;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return MotionPreference.Full;
    }

    // ───────────────────────── easing ─────────────────────────

    public static CompositionEasingFunction Ease(Compositor c) =>
        c.CreateCubicBezierEasingFunction(MotionTokens.EaseP1, MotionTokens.EaseP2);

    public static CompositionEasingFunction Settle(Compositor c) =>
        c.CreateCubicBezierEasingFunction(MotionTokens.SettleP1, MotionTokens.SettleP2);

    public static CompositionEasingFunction Pop(Compositor c) =>
        c.CreateCubicBezierEasingFunction(MotionTokens.PopP1, MotionTokens.PopP2);

    /// <summary>XAML key spline equivalent of the primary ease, for Storyboard animations.</summary>
    public static KeySpline EaseSpline() => new()
    {
        ControlPoint1 = new Windows.Foundation.Point(MotionTokens.EaseP1.X, MotionTokens.EaseP1.Y),
        ControlPoint2 = new Windows.Foundation.Point(MotionTokens.EaseP2.X, MotionTokens.EaseP2.Y),
    };

    /// <summary>A Storyboard double animation from the current value to <paramref name="to"/> on the primary ease.</summary>
    public static DoubleAnimationUsingKeyFrames EasedTo(double to, int durationMs, bool dependent = false)
    {
        var a = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = dependent };
        a.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs)),
            Value = to,
            KeySpline = EaseSpline(),
        });
        return a;
    }

    // ───────────────────────── primitives ─────────────────────────

    private static void Fade(Visual visual, float from, float to, int durationMs, int delayMs = 0)
    {
        var c = visual.Compositor;
        var fade = c.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, from);
        fade.InsertKeyFrame(1f, to, Ease(c));
        fade.Duration = TimeSpan.FromMilliseconds(durationMs);
        fade.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Fade + rise. Page sections (staggered), the dock on sign-in, revealed form groups.</summary>
    public static void EnterFromBelow(UIElement element, float distance = 16, int durationMs = MotionTokens.Medium, int delayMs = 0)
    {
        if (!FadesEnabled) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!AnimationsEnabled)
        {
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
            Fade(visual, 0f, 1f, MotionTokens.ReducedFade, Math.Min(delayMs, 60));
            return;
        }

        var c = visual.Compositor;
        Fade(visual, 0f, 1f, durationMs, delayMs);
        var rise = c.CreateVector3KeyFrameAnimation();
        rise.InsertKeyFrame(0f, new Vector3(0, distance, 0));
        rise.InsertKeyFrame(1f, Vector3.Zero, Ease(c));
        rise.Duration = TimeSpan.FromMilliseconds(durationMs);
        rise.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        rise.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        visual.StartAnimation("Translation", rise);
    }

    /// <summary>Scale 0.96 → 1 with fade. Global search panel, menus and custom modals.</summary>
    public static void PopIn(FrameworkElement element, int durationMs = MotionTokens.Short, float fromScale = 0.96f, float originY = 1f / 3)
    {
        if (!FadesEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!AnimationsEnabled)
        {
            visual.Scale = Vector3.One;
            Fade(visual, 0f, 1f, MotionTokens.ReducedFade);
            return;
        }

        var c = visual.Compositor;
        void Run()
        {
            visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight * originY, 0);
            var scale = c.CreateVector3KeyFrameAnimation();
            scale.InsertKeyFrame(0f, new Vector3(fromScale, fromScale, 1f));
            scale.InsertKeyFrame(1f, Vector3.One, Pop(c));
            scale.Duration = TimeSpan.FromMilliseconds(durationMs);
            visual.StartAnimation("Scale", scale);
            Fade(visual, 0f, 1f, (int)(durationMs * 0.7));
        }

        if (element.ActualWidth > 0) Run();
        else
        {
            visual.Opacity = 0f;
            void OnSized(object s, SizeChangedEventArgs e) { element.SizeChanged -= OnSized; Run(); }
            element.SizeChanged += OnSized;
        }
    }

    /// <summary>Cross-fade + small horizontal slide, used when a tab replaces one panel with another.</summary>
    public static void SlideIn(UIElement element, float fromX, int durationMs = MotionTokens.Short)
    {
        if (!FadesEnabled) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!AnimationsEnabled)
        {
            Fade(visual, 0f, 1f, MotionTokens.ReducedFade);
            return;
        }
        var c = visual.Compositor;
        var slide = c.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0f, new Vector3(fromX, 0, 0));
        slide.InsertKeyFrame(1f, Vector3.Zero, Ease(c));
        slide.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation("Translation", slide);
        Fade(visual, 0f, 1f, (int)(durationMs * 0.8));
    }

    /// <summary>Staggered entrance for the direct children of a panel (Bento cards, table rows).</summary>
    public static void Stagger(IEnumerable<UIElement> elements, int stepMs = MotionTokens.StaggerStep, float distance = 14)
    {
        var i = 0;
        foreach (var element in elements)
        {
            EnterFromBelow(element, distance, MotionTokens.Medium, i * stepMs);
            i++;
        }
    }

    /// <summary>Hover lift for cards: a small rise through a Composition animation (Full only).</summary>
    public static void AttachHoverLift(FrameworkElement element, float lift = 3)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        element.PointerEntered += (_, _) => Animate(new Vector3(0, -lift, 0));
        element.PointerExited += (_, _) => Animate(Vector3.Zero);
        element.PointerCanceled += (_, _) => Animate(Vector3.Zero);
        element.PointerCaptureLost += (_, _) => Animate(Vector3.Zero);

        void Animate(Vector3 to)
        {
            if (!AnimationsEnabled)
            {
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
                return;
            }
            var a = c.CreateVector3KeyFrameAnimation();
            a.InsertKeyFrame(1f, to, Settle(c));
            a.Duration = TimeSpan.FromMilliseconds(MotionTokens.Fast);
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
