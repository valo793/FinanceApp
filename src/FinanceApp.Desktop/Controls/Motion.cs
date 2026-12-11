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

    /// <summary>
    /// Exit: fade out (and rise by <paramref name="lift"/> at Completo), then run <paramref name="done"/>.
    /// Off: runs <paramref name="done"/> at once. The visual's opacity is restored afterwards.
    /// </summary>
    public static void ExitThen(UIElement element, Action done, float lift = 8, int durationMs = MotionTokens.Fast)
    {
        if (!FadesEnabled) { done(); return; }
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var c = visual.Compositor;
        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        var ms = AnimationsEnabled ? durationMs : MotionTokens.ReducedFade;
        var fade = c.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, 0f, Settle(c));
        fade.Duration = TimeSpan.FromMilliseconds(ms);
        visual.StartAnimation("Opacity", fade);
        if (AnimationsEnabled && lift != 0)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var move = c.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(1f, new Vector3(0, -lift, 0), Settle(c));
            move.Duration = TimeSpan.FromMilliseconds(ms);
            visual.StartAnimation("Translation", move);
        }
        batch.End();
        batch.Completed += (_, _) =>
        {
            done();
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Translation");
            visual.Opacity = 1f;
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
        };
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

    /// <summary>
    /// Metric count (COMPOSE "riseLine" for figures). Animates the currency value already shown in
    /// <paramref name="text"/>, keeping its prefix/sign, and ends on the exact original string.
    /// Financial counters never restart from zero on updates: per <paramref name="key"/> the last value shown
    /// in this session is remembered; the first reveal counts from zero, later changes interpolate from the
    /// last value, and an unchanged value does not animate. Masked values and Reduced/Off levels are left as is.
    /// </summary>
    public static void CountUp(Microsoft.UI.Xaml.Controls.TextBlock text, string key, int durationMs = MotionTokens.Long)
    {
        var final = text.Text ?? string.Empty;
        // A count already running on this figure: if nobody rewrote the text, its real value is the running count's
        // target, not the intermediate digits on screen; either way the new count starts from what is shown now.
        decimal? resumeFrom = null;
        if (RunningCounts.TryGetValue(text, out var running))
        {
            running.Timer.Stop();
            LiveTimers.Remove(running.Timer);
            RunningCounts.Remove(text);
            resumeFrom = running.Current;
            if (final == running.Shown) final = running.Final;
        }
        var match = System.Text.RegularExpressions.Regex.Match(final, @"\d[\d.]*,\d{2}");
        if (!match.Success) return; // masked ("R$ •••••") or not a figure
        if (!decimal.TryParse(match.Value, System.Globalization.NumberStyles.Number, PtBr, out var target)) return;

        var hadPrevious = LastShown.TryGetValue(key, out var from);
        LastShown[key] = target;
        if (!AnimationsEnabled) { text.Text = final; return; }
        if (!hadPrevious) from = 0m;
        if (resumeFrom is { } r) from = r;
        if (from == target) { text.Text = final; return; }

        var prefix = final[..match.Index];
        var suffix = final[(match.Index + match.Length)..];
        var shown = prefix + from.ToString("N2", PtBr) + suffix;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // A dispatcher timer, not CompositionTarget.Rendering: the render tick pauses while the window is occluded,
        // which once left a figure frozen mid-count. The timer always reaches the exact final string.
        var timer = text.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        var state = new CountState { Timer = timer, Final = final, Shown = shown, Current = from };
        timer.Tick += (_, _) =>
        {
            if (text.Text != state.Shown)
            {
                // The binding wrote another value: stop and keep it.
                timer.Stop();
                LiveTimers.Remove(timer);
                RunningCounts.Remove(text);
                return;
            }
            var t = Math.Min(1.0, clock.Elapsed.TotalMilliseconds / durationMs);
            if (t >= 1.0 || !text.IsLoaded)
            {
                timer.Stop();
                LiveTimers.Remove(timer);
                RunningCounts.Remove(text);
                text.Text = final;
                return;
            }
            var v = from + (target - from) * (decimal)EaseValue(t);
            state.Current = v;
            state.Shown = prefix + v.ToString("N2", PtBr) + suffix;
            text.Text = state.Shown;
        };
        text.Text = shown;
        RunningCounts.AddOrUpdate(text, state);
        LiveTimers.Add(timer); // an unreferenced DispatcherQueueTimer can be collected mid-run
        timer.Start();
    }

    /// <summary>Running dispatcher timers, kept reachable until they stop.</summary>
    internal static readonly HashSet<Microsoft.UI.Dispatching.DispatcherQueueTimer> LiveTimers = new();

    private sealed class CountState { public required Microsoft.UI.Dispatching.DispatcherQueueTimer Timer; public required string Final; public required string Shown; public decimal Current; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Microsoft.UI.Xaml.Controls.TextBlock, CountState> RunningCounts = new();

    private static readonly Dictionary<string, decimal> LastShown = new();
    private static readonly HashSet<string> Revealed = new();

    /// <summary>True only the first time <paramref name="key"/> is revealed in this app session (intro gestures).</summary>
    public static bool FirstReveal(string key) => Revealed.Add(key);

    /// <summary>
    /// Privacy reveal: after values are hidden or shown, the affected figures fade back in (Fast) instead of
    /// swapping abruptly. Reduced: short fade. Off: nothing.
    /// </summary>
    public static void PrivacyReveal(params UIElement?[] elements)
    {
        // Ctrl+H runs a whole-window Palette Dissolve; a second, local fade would dim the figures under it.
        if (!FadesEnabled || MicroFx.DissolveActive) return;
        foreach (var el in elements)
        {
            if (el is null) continue;
            var visual = ElementCompositionPreview.GetElementVisual(el);
            Fade(visual, 0.15f, 1f, AnimationsEnabled ? MotionTokens.Fast : MotionTokens.ReducedFade);
        }
    }
    private static readonly System.Globalization.CultureInfo PtBr = new("pt-BR");

    /// <summary>Evaluates the primary ease cubic-bezier(.22,1,.36,1) at time t ∈ [0,1].</summary>
    public static double EaseValue(double t)
    {
        double x1 = MotionTokens.EaseP1.X, y1 = MotionTokens.EaseP1.Y, x2 = MotionTokens.EaseP2.X, y2 = MotionTokens.EaseP2.Y;
        static double Bez(double a, double b, double u) => 3 * a * u * (1 - u) * (1 - u) + 3 * b * u * u * (1 - u) + u * u * u;
        double lo = 0, hi = 1, u = t;
        for (var i = 0; i < 24; i++)
        {
            u = (lo + hi) / 2;
            if (Bez(x1, x2, u) < t) lo = u; else hi = u;
        }
        return Bez(y1, y2, u);
    }

    /// <summary>Bars and rules grow from their left edge (COMPOSE "growRule").</summary>
    public static void GrowFromLeft(FrameworkElement element, int durationMs = MotionTokens.Long, int delayMs = 0)
    {
        if (!FadesEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!AnimationsEnabled)
        {
            Fade(visual, 0f, 1f, MotionTokens.ReducedFade);
            return;
        }
        var c = visual.Compositor;
        visual.CenterPoint = new Vector3(0, (float)element.ActualHeight / 2, 0);
        var grow = c.CreateVector3KeyFrameAnimation();
        grow.InsertKeyFrame(0f, new Vector3(0f, 1f, 1f));
        grow.InsertKeyFrame(1f, Vector3.One, Ease(c));
        grow.Duration = TimeSpan.FromMilliseconds(durationMs);
        grow.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        grow.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        visual.StartAnimation("Scale", grow);
    }

    /// <summary>Lines and series are drawn left to right by opening an inset clip (COMPOSE "trace").</summary>
    public static void TraceIn(FrameworkElement element, int durationMs = MotionTokens.Long + 400, int delayMs = 0)
    {
        if (!FadesEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!AnimationsEnabled)
        {
            Fade(visual, 0f, 1f, MotionTokens.ReducedFade);
            return;
        }
        var c = visual.Compositor;
        var width = (float)Math.Max(1, element.ActualWidth);
        var clip = c.CreateInsetClip(0, 0, width, 0);
        visual.Clip = clip;
        var open = c.CreateScalarKeyFrameAnimation();
        open.InsertKeyFrame(0f, width);
        open.InsertKeyFrame(1f, 0f, Settle(c));
        open.Duration = TimeSpan.FromMilliseconds(durationMs);
        open.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        open.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        clip.StartAnimation("RightInset", open);
    }

    /// <summary>Ring charts sweep into place: a quarter-turn rotation with fade around their centre.</summary>
    public static void SweepIn(FrameworkElement element, int durationMs = MotionTokens.Long + 200)
    {
        if (!FadesEnabled) return;
        var visual = ElementCompositionPreview.GetElementVisual(element);
        if (!AnimationsEnabled)
        {
            Fade(visual, 0f, 1f, MotionTokens.ReducedFade);
            return;
        }
        var c = visual.Compositor;
        visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
        var turn = c.CreateScalarKeyFrameAnimation();
        turn.InsertKeyFrame(0f, -90f);
        turn.InsertKeyFrame(1f, 0f, Ease(c));
        turn.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation("RotationAngleInDegrees", turn);
        Fade(visual, 0f, 1f, durationMs / 2);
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
