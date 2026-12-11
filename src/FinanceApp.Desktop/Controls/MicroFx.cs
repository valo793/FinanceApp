using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Microinteractions and transitions from compose_system_microanimations_v09.html that complete
/// <see cref="MotionFx"/>: hover states (Accent Fill, Kinetic Underline, Border Trace, Icon Arrival), field focus
/// (Border Trace + Focus Glow), Checkbox Draw, Chevron Rotation, Dropdown and Tooltip reveal, dock magnification,
/// Soft Dissolve, Palette Dissolve, Digit Roll and FLIP reordering (Tile Shuffle, Toast Stack).
/// Completo runs the effect; Reduzido keeps only 140 ms fades; Desativado shows the end state.
/// Every hover/focus effect animates from its current value, so it can be interrupted and reversed at any point.
/// </summary>
public static class MicroFx
{
    private static readonly Color Pink = Color.FromArgb(0xFF, 0xF3, 0x4F, 0x99);
    private static readonly Color Ink = Color.FromArgb(0xFF, 0x10, 0x11, 0x17);

    // ───────────────────────── Hover states ─────────────────────────
    // Reference (theme/hover lab, CSS):
    //   fill      .fill{transform:scaleX(0);transform-origin:left;transition:transform .6s cubic-bezier(.2,.8,.2,1)} → scaleX(1)
    //   underline ::after{height:4px;transform-origin:left;scaleX(0);transition .45s (.2,.8,.2,1)} → scaleX(1)
    //   border    ::before top origin left, ::after bottom origin right, 3px, scaleX(0) → 1 in .58s (.2,.8,.2,1)
    //   icon      .arrow{translateX(-19px);opacity:0} → translateX(0), opacity 1, pink
    // Triggered by :hover and :focus-visible (keyboard focus here).

    public static readonly DependencyProperty HoverProperty = DependencyProperty.RegisterAttached(
        "Hover", typeof(string), typeof(MicroFx), new PropertyMetadata(null, OnHoverChanged));

    public static string? GetHover(DependencyObject o) => (string?)o.GetValue(HoverProperty);
    public static void SetHover(DependencyObject o, string? v) => o.SetValue(HoverProperty, v);

    private sealed class HoverParts
    {
        public Border? Fill, Under, Top, Bottom;
        public TextBlock? Icon;
        public UIElement? Content;
        public bool On;
        public object? SavedForeground;
        public Brush? InkBrush;
    }

    private static readonly ConditionalWeakTable<Control, HoverParts> Hovers = new();
    private static readonly List<WeakReference<Control>> HoverTargets = new();

    private static void OnHoverChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Control c || e.NewValue is not string || e.OldValue is string) return;
        HoverTargets.Add(new WeakReference<Control>(c));
        c.Loaded += (_, _) => EnsureHover(c);
        c.PointerEntered += (_, a) => { if (a.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch) HoverTo(c, true); };
        c.PointerExited += (_, a) => { if (!Inside(c, a)) HoverTo(c, false); };
        c.PointerCanceled += (_, _) => HoverTo(c, false);
        c.GotFocus += (_, _) => { if (c.FocusState == FocusState.Keyboard) HoverTo(c, true); };
        c.LostFocus += (_, _) => HoverTo(c, false);
    }

    // PointerExited bubbles from template children: only leave when the pointer really left the control.
    private static bool Inside(FrameworkElement fe, PointerRoutedEventArgs a)
    {
        var p = a.GetCurrentPoint(fe).Position;
        return p.X > 0 && p.Y > 0 && p.X < fe.ActualWidth && p.Y < fe.ActualHeight;
    }

    internal static Control? FindHoverTarget(string name)
    {
        foreach (var w in HoverTargets)
        {
            if (!w.TryGetTarget(out var c) || !c.IsLoaded) continue;
            var label = Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c);
            if (string.IsNullOrEmpty(label) && c is ContentControl { Content: string s }) label = s;
            if (label == name) return c;
        }
        return null;
    }

    private static HoverParts? EnsureHover(Control c)
    {
        if (Hovers.TryGetValue(c, out var existing)) return existing;
        if (VisualTreeHelper.GetChildrenCount(c) == 0 || VisualTreeHelper.GetChild(c, 0) is not Panel root) return null;
        var kinds = (GetHover(c) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var parts = new HoverParts();
        var radius = c.CornerRadius;
        var pad = c.Padding;

        var contentIndex = root.Children.Count;
        for (var i = 0; i < root.Children.Count; i++)
            if (root.Children[i] is ContentPresenter) { contentIndex = i; parts.Content = root.Children[i]; break; }

        foreach (var kind in kinds)
        {
            switch (kind)
            {
                case "Fill":
                    parts.Fill = new Border { Background = new SolidColorBrush(Pink), CornerRadius = radius, IsHitTestVisible = false };
                    root.Children.Insert(contentIndex++, parts.Fill); // under the label
                    Visual(parts.Fill).Scale = new Vector3(0, 1, 1);
                    parts.InkBrush = new SolidColorBrush(Ink);
                    break;
                case "Underline":
                    parts.Under = Line(Math.Max(2, Math.Round(c.FontSize / 6)), VerticalAlignment.Bottom,
                        new Thickness(pad.Left, 0, pad.Right, Math.Max(0, pad.Bottom - 2)));
                    root.Children.Add(parts.Under);
                    break;
                case "Border":
                    var inset = Math.Max(radius.TopLeft, 2);
                    parts.Top = Line(2, VerticalAlignment.Top, new Thickness(inset, 0, inset, 0));
                    parts.Bottom = Line(2, VerticalAlignment.Bottom, new Thickness(inset, 0, inset, 0));
                    root.Children.Add(parts.Top);
                    root.Children.Add(parts.Bottom);
                    var bottom = parts.Bottom;
                    bottom.SizeChanged += (_, _) => Visual(bottom).CenterPoint = new Vector3((float)bottom.ActualWidth, 0, 0);
                    break;
                case "Icon":
                    parts.Icon = new TextBlock
                    {
                        Text = "↗", FontSize = c.FontSize, Foreground = new SolidColorBrush(Pink), IsHitTestVisible = false,
                        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, Math.Max(4, pad.Right - 16), 2),
                    };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(parts.Icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
                    root.Children.Add(parts.Icon);
                    Visual(parts.Icon).Opacity = 0;
                    ElementCompositionPreview.SetIsTranslationEnabled(parts.Icon, true);
                    Visual(parts.Icon).Properties.InsertVector3("Translation", new Vector3(-19, 0, 0));
                    break;
            }
        }
        Hovers.Add(c, parts);
        return parts;
    }

    private static Border Line(double height, VerticalAlignment va, Thickness margin)
    {
        var b = new Border { Height = height, VerticalAlignment = va, Margin = margin, Background = new SolidColorBrush(Pink), IsHitTestVisible = false };
        Visual(b).Scale = new Vector3(0, 1, 1);
        return b;
    }

    internal static void HoverTo(Control c, bool on)
    {
        var parts = EnsureHover(c);
        if (parts is null || parts.On == on) return;
        parts.On = on;
        var level = Motion.AnimationsEnabled ? 2 : Motion.FadesEnabled ? 1 : 0;

        void Grow(UIElement? el, int ms)
        {
            if (el is null) return;
            var v = Visual(el);
            if (level == 2) { v.Opacity = 1; ScalarTo(v, "Scale.X", on ? 1 : 0, ms, Motion.Settle(v.Compositor)); }
            else { v.Scale = Vector3.One; if (level == 1) ScalarTo(v, "Opacity", on ? 1 : 0, MotionTokens.ReducedFade, null); else v.Opacity = on ? 1 : 0; }
        }

        Grow(parts.Fill, 600);
        Grow(parts.Under, 450);
        Grow(parts.Top, 580);
        Grow(parts.Bottom, 580);

        if (parts.Fill is not null)
        {
            // The label turns ink over the pink fill; restored only if nobody changed it meanwhile.
            if (on)
            {
                parts.SavedForeground = c.ReadLocalValue(Control.ForegroundProperty);
                c.Foreground = parts.InkBrush;
            }
            else if (c.Foreground == parts.InkBrush)
            {
                if (parts.SavedForeground is Brush b) c.Foreground = b; else c.ClearValue(Control.ForegroundProperty);
            }
        }

        if (parts.Icon is not null)
        {
            var v = Visual(parts.Icon);
            if (level == 2)
            {
                ScalarTo(v, "Opacity", on ? 1 : 0, 450, Motion.Settle(v.Compositor));
                Vector3To(v, "Translation", new Vector3(on ? 0 : -19, 0, 0), 450, Motion.Settle(v.Compositor));
                if (parts.Content is { } content)
                {
                    ElementCompositionPreview.SetIsTranslationEnabled(content, true);
                    Vector3To(Visual(content), "Translation", new Vector3(on ? -7 : 0, 0, 0), 450, Motion.Settle(v.Compositor));
                }
            }
            else
            {
                v.Properties.InsertVector3("Translation", Vector3.Zero);
                if (level == 1) ScalarTo(v, "Opacity", on ? 1 : 0, MotionTokens.ReducedFade, null); else v.Opacity = on ? 1 : 0;
            }
        }
    }

    // ───────────────────────── Field focus: Border Trace + Focus Glow ─────────────────────────
    // Border Trace (reference "border"): a pink 3 px line runs along the top from the left and along the bottom
    // from the right (.58s, .2,.8,.2,1) without moving the element. Focus Glow (reference magnetic/focus state):
    // box-shadow 0 0 0 9px #f34f9915 in the reference; here 3 px (leo, 11/12: the 9 px halo was cut by field containers).

    public static readonly DependencyProperty FieldTraceProperty = DependencyProperty.RegisterAttached(
        "FieldTrace", typeof(bool), typeof(MicroFx), new PropertyMetadata(false, OnFieldTraceChanged));

    public static bool GetFieldTrace(DependencyObject o) => (bool)o.GetValue(FieldTraceProperty);
    public static void SetFieldTrace(DependencyObject o, bool v) => o.SetValue(FieldTraceProperty, v);

    private sealed class FieldParts
    {
        public Border Glow = null!, Top = null!, Bottom = null!;
        public InsetClip TopClip = null!, BottomClip = null!;
        public bool On;
    }
    private static readonly ConditionalWeakTable<Control, FieldParts> Fields = new();

    private static void OnFieldTraceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Control c || e.NewValue is not true) return;
        c.Loaded += (_, _) => EnsureField(c);
        c.GotFocus += (_, _) => FieldTo(c, true);
        c.LostFocus += (_, _) => c.DispatcherQueue.TryEnqueue(() =>
        {
            // A ComboBox moves focus into its own popup while open: keep the trace until focus really left.
            if (c is ComboBox { IsDropDownOpen: true }) return;
            if (c.FocusState == FocusState.Unfocused) FieldTo(c, false);
        });
        if (c is ComboBox combo) combo.DropDownClosed += (_, _) => combo.DispatcherQueue.TryEnqueue(() => FieldTo(combo, combo.FocusState != FocusState.Unfocused));
    }

    private static FieldParts? EnsureField(Control c)
    {
        if (Fields.TryGetValue(c, out var existing)) return existing;
        if (c.BorderThickness == default && c is not ComboBox) return null; // borderless inputs (search palette)
        if (VisualTreeHelper.GetChildrenCount(c) == 0 || VisualTreeHelper.GetChild(c, 0) is not Grid root) return null;
        FrameworkElement? frame = null;
        foreach (var child in root.Children)
            if (child is FrameworkElement { Name: "BorderElement" or "Background" } fe) { frame = fe; break; }
        if (frame is null) return null;

        var r = c.CornerRadius.TopLeft;
        var host = new Grid { IsHitTestVisible = false };
        Grid.SetRow(host, Grid.GetRow(frame)); Grid.SetRowSpan(host, Grid.GetRowSpan(frame));
        Grid.SetColumn(host, Grid.GetColumn(frame)); Grid.SetColumnSpan(host, Grid.GetColumnSpan(frame));
        var parts = new FieldParts
        {
            Glow = new Border
            {
                Margin = new Thickness(-3), BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(r + 3),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xF3, 0x4F, 0x99)), IsHitTestVisible = false,
            },
            // The trace is the field's whole rounded outline, drawn twice and revealed by clips: the upper half from
            // the left, the lower half from the right. Finished, it is one stroke of the same width on all four
            // sides, concentric with the halo (a 2 px line on top and bottom only looked heavier than the sides).
            Top = Outline(c),
            Bottom = Outline(c),
        };
        Visual(parts.Glow).Opacity = 0;
        host.Children.Add(parts.Glow);
        host.Children.Add(parts.Top);
        host.Children.Add(parts.Bottom);
        var comp = Visual(parts.Top).Compositor;
        parts.TopClip = comp.CreateInsetClip();
        parts.BottomClip = comp.CreateInsetClip();
        Visual(parts.Top).Clip = parts.TopClip;
        Visual(parts.Bottom).Clip = parts.BottomClip;
        host.SizeChanged += (_, e) => LayoutTrace(parts, (float)e.NewSize.Width, (float)e.NewSize.Height);
        root.Children.Add(host);
        Fields.Add(c, parts);
        return parts;
    }

    internal static void FieldTo(Control c, bool on)
    {
        var p = EnsureField(c);
        if (p is null || p.On == on) return;
        p.On = on;
        var full = Motion.AnimationsEnabled;
        var glow = Visual(p.Glow);
        if (full || Motion.FadesEnabled) ScalarTo(glow, "Opacity", on ? 1 : 0, full ? MotionTokens.Micro + 60 : MotionTokens.ReducedFade, Motion.Ease(glow.Compositor));
        else glow.Opacity = on ? 1 : 0;
        var w = (float)Math.Max(1, p.Top.ActualWidth);
        foreach (var (line, clip, side) in new[] { (p.Top, p.TopClip, "RightInset"), (p.Bottom, p.BottomClip, "LeftInset") })
        {
            var v = Visual(line);
            if (full)
            {
                v.Opacity = 1;
                ScalarTo(clip, side, on ? 0 : w, 580, Motion.Settle(v.Compositor));
            }
            else
            {
                clip.StopAnimation(side);
                if (side == "RightInset") clip.RightInset = 0; else clip.LeftInset = 0;
                if (Motion.FadesEnabled) ScalarTo(v, "Opacity", on ? 1 : 0, MotionTokens.ReducedFade, null); else v.Opacity = on ? 1 : 0;
            }
        }
    }

    private static Border Outline(Control c) => new()
    {
        BorderThickness = new Thickness(Math.Max(1.5, c.BorderThickness.Left)), CornerRadius = c.CornerRadius,
        BorderBrush = new SolidColorBrush(Pink), IsHitTestVisible = false,
    };

    private static void LayoutTrace(FieldParts p, float w, float h)
    {
        // Upper copy shows the top half, lower copy the bottom half; the reveal inset follows the current state.
        p.TopClip.BottomInset = h / 2; p.BottomClip.TopInset = h - h / 2;
        if (!p.On) { p.TopClip.RightInset = w; p.BottomClip.LeftInset = w; }
    }

    internal static Control? FindField(string name)
    {
        Control? hit = null;
        void Walk(DependencyObject o)
        {
            if (hit is not null) return;
            if (o is Control c && GetFieldTrace(c) && Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c) == name) { hit = c; return; }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Walk(VisualTreeHelper.GetChild(o, i));
        }
        if (MotionFx.Layer?.XamlRoot is { } xr)
        {
            Walk(xr.Content);
            foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(xr)) if (popup.Child is { } child) Walk(child);
        }
        return hit;
    }

    // ───────────────────────── Checkbox Draw ─────────────────────────
    // The tick is a stroke drawn along its path (stroke-dashoffset → 0), the same technique as the reference's
    // success tick; the native glyph is clipped away. Unchecking fades the tick out.

    public static readonly DependencyProperty DrawCheckProperty = DependencyProperty.RegisterAttached(
        "DrawCheck", typeof(bool), typeof(MicroFx), new PropertyMetadata(false, OnDrawCheckChanged));

    public static bool GetDrawCheck(DependencyObject o) => (bool)o.GetValue(DrawCheckProperty);
    public static void SetDrawCheck(DependencyObject o, bool v) => o.SetValue(DrawCheckProperty, v);

    private static readonly ConditionalWeakTable<CheckBox, Path> Ticks = new();

    private static void OnDrawCheckChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not CheckBox cb || e.NewValue is not true) return;
        cb.Loaded += (_, _) => { if (EnsureTick(cb) is { } t) { t.Opacity = cb.IsChecked == true ? 1 : 0; SyncTick(cb, t); } };
        cb.Checked += (_, _) => DrawTick(cb);
        cb.Unchecked += (_, _) => HideTick(cb);
        cb.Indeterminate += (_, _) => HideTick(cb);
    }

    private static Path? EnsureTick(CheckBox cb)
    {
        if (Ticks.TryGetValue(cb, out var t)) return t;
        if (FindByName(cb, "CheckGlyph") is not FrameworkElement glyph || VisualTreeHelper.GetParent(glyph) is not Panel parent) return null;
        var fig = new PathFigure { StartPoint = new Point(5, 10.4), IsClosed = false, IsFilled = false };
        fig.Segments.Add(new LineSegment { Point = new Point(8.6, 14) });
        fig.Segments.Add(new LineSegment { Point = new Point(15.2, 6.4) });
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        var path = new Path
        {
            Data = geo, Width = 20, Height = 20, Stretch = Stretch.None, StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
        };
        if (parent is Grid) { Grid.SetRow(path, Grid.GetRow(glyph)); Grid.SetColumn(path, Grid.GetColumn(glyph)); }
        glyph.Clip = new RectangleGeometry { Rect = new Rect(0, 0, 0, 0) };
        parent.Children.Add(path);
        Ticks.Add(cb, path);
        return path;
    }

    private static void SyncTick(CheckBox cb, Path tick)
    {
        if (FindByName(cb, "CheckGlyph") is FontIcon glyph) tick.Stroke = glyph.Foreground;
    }

    private static void DrawTick(CheckBox cb)
    {
        // After the visual state applied its colours.
        cb.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (EnsureTick(cb) is not { } tick || cb.IsChecked != true) return;
            SyncTick(cb, tick);
            tick.Opacity = 1;
            if (Motion.AnimationsEnabled) MotionFx.DrawStroke(tick, 320);
            else if (Motion.FadesEnabled) MotionFx.FadeIn(tick);
        });
    }

    private static void HideTick(CheckBox cb)
    {
        if (EnsureTick(cb) is { } tick) tick.Opacity = 0;
    }

    // ───────────────────────── Dropdown reveal + Chevron Rotation ─────────────────────────
    // Opening: the chevron turns 180° (Fast, primary ease); the list is unmasked from the top (inset clip,
    // Short) while its items arrive 6 px from above with a 25 ms stagger. Closing turns the chevron back.

    public static readonly DependencyProperty DropdownProperty = DependencyProperty.RegisterAttached(
        "Dropdown", typeof(bool), typeof(MicroFx), new PropertyMetadata(false, OnDropdownChanged));

    public static bool GetDropdown(DependencyObject o) => (bool)o.GetValue(DropdownProperty);
    public static void SetDropdown(DependencyObject o, bool v) => o.SetValue(DropdownProperty, v);

    private static void OnDropdownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ComboBox combo || e.NewValue is not true) return;

        combo.Loaded += (_, _) => EnsureChevron(combo);
        combo.DropDownOpened += (_, _) =>
        {
            RotateChevron(combo, 180);
            combo.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => RevealList(combo));
        };
        combo.DropDownClosed += (_, _) => RotateChevron(combo, 0);
    }

    private static readonly ConditionalWeakTable<ComboBox, FontIcon> Chevrons = new();

    /// <summary>
    /// The template's DropDownGlyph is an AnimatedIcon (Lottie) that ignores a transform; it is hidden and a plain
    /// chevron in the same cell takes its place, so the rotation is actually seen.
    /// </summary>
    private static FontIcon? EnsureChevron(ComboBox combo)
    {
        if (Chevrons.TryGetValue(combo, out var existing)) return existing;
        if (FindByName(combo, "DropDownGlyph") is not FrameworkElement glyph || glyph.Parent is not Grid cell) return null;
        var icon = new FontIcon
        {
            Glyph = "", FontSize = 12, Width = glyph.Width, Height = glyph.Height, Margin = glyph.Margin,
            HorizontalAlignment = glyph.HorizontalAlignment, VerticalAlignment = glyph.VerticalAlignment, IsHitTestVisible = false,
            Foreground = (glyph as IconElement)?.Foreground ?? combo.Foreground,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(icon, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        Grid.SetRow(icon, Grid.GetRow(glyph)); Grid.SetColumn(icon, Grid.GetColumn(glyph));
        cell.Children.Insert(cell.Children.IndexOf(glyph) + 1, icon);
        glyph.Opacity = 0;
        Chevrons.Add(combo, icon);
        return icon;
    }

    private static void RotateChevron(ComboBox combo, float to)
    {
        if (EnsureChevron(combo) is not FrameworkElement glyph) return;
        // A XAML RotateTransform, not composition: Rotation/visual animations on the template glyph while the
        // ComboBox opens its (windowed) popup crashed natively with E_ACCESSDENIED.
        glyph.RenderTransformOrigin = new Windows.Foundation.Point(.5, .5);
        if (glyph.RenderTransform is not RotateTransform rotate) glyph.RenderTransform = rotate = new RotateTransform();
        if (!Motion.AnimationsEnabled) { rotate.Angle = to; return; }
        var frames = new DoubleAnimationUsingKeyFrames();
        frames.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            Value = to, KeyTime = TimeSpan.FromMilliseconds(MotionTokens.Fast), KeySpline = Motion.EaseSpline(),
        });
        Storyboard.SetTarget(frames, rotate);
        Storyboard.SetTargetProperty(frames, "Angle");
        var sb = new Storyboard();
        sb.Children.Add(frames);
        sb.Begin();
    }

    private static void RevealList(ComboBox combo)
    {
        if (combo.XamlRoot is null || !combo.IsDropDownOpen) return;
        FrameworkElement? list = null;
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(combo.XamlRoot))
            if (popup.Child is FrameworkElement { Name: "PopupBorder" } fe) { list = fe; break; }
        if (list is null) return;
        if (!Motion.AnimationsEnabled) { if (Motion.FadesEnabled) MotionFx.FadeIn(list); return; }

        var v = Visual(list);
        var c = v.Compositor;
        var h = (float)Math.Max(1, list.ActualHeight);
        var clip = c.CreateInsetClip(0, 0, 0, h);
        v.Clip = clip;
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0f, h);
        a.InsertKeyFrame(1f, 0f, Motion.Ease(c));
        a.Duration = TimeSpan.FromMilliseconds(MotionTokens.Short);
        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        clip.StartAnimation("BottomInset", a);
        batch.End();
        batch.Completed += (_, _) => { if (v.Clip == clip) v.Clip = null; };
        for (var i = 0; i < combo.Items.Count && i < 14; i++)
        {
            if (combo.ContainerFromIndex(i) is not UIElement item) continue;
            MotionFx.Translate(item, new Vector3(0, -6, 0), Vector3.Zero, 300, i * 25);
            var iv = Visual(item);
            var f = c.CreateScalarKeyFrameAnimation();
            f.InsertKeyFrame(0f, 0f);
            f.InsertKeyFrame(1f, 1f, Motion.Ease(c));
            f.Duration = TimeSpan.FromMilliseconds(300);
            f.DelayTime = TimeSpan.FromMilliseconds(i * 25);
            f.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            iv.StartAnimation("Opacity", f);
        }
    }

    // ───────────────────────── Tooltip reveal ─────────────────────────
    // The tooltip rises 6 px and scales from .96 around its lower edge while fading in (Fast, primary ease).

    public static readonly DependencyProperty TooltipRevealProperty = DependencyProperty.RegisterAttached(
        "TooltipReveal", typeof(bool), typeof(MicroFx), new PropertyMetadata(false, OnTooltipRevealChanged));

    public static bool GetTooltipReveal(DependencyObject o) => (bool)o.GetValue(TooltipRevealProperty);
    public static void SetTooltipReveal(DependencyObject o, bool v) => o.SetValue(TooltipRevealProperty, v);

    private static void OnTooltipRevealChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ToolTip tip && e.NewValue is true) tip.Opened += (_, _) => RevealTooltip(tip);
    }

    internal static void RevealTooltip(ToolTip tip)
    {
        if (!Motion.FadesEnabled) return;
        var v = Visual(tip);
        var c = v.Compositor;
        var ms = Motion.AnimationsEnabled ? MotionTokens.Fast : MotionTokens.ReducedFade;
        var f = c.CreateScalarKeyFrameAnimation();
        f.InsertKeyFrame(0f, 0f);
        f.InsertKeyFrame(1f, 1f, Motion.Ease(c));
        f.Duration = TimeSpan.FromMilliseconds(ms);
        v.StartAnimation("Opacity", f);
        if (!Motion.AnimationsEnabled) return;
        tip.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            v.CenterPoint = new Vector3((float)tip.ActualWidth / 2, (float)tip.ActualHeight, 0);
            var s = c.CreateVector3KeyFrameAnimation();
            s.InsertKeyFrame(0f, new Vector3(.96f, .96f, 1));
            s.InsertKeyFrame(1f, Vector3.One, Motion.Ease(c));
            s.Duration = TimeSpan.FromMilliseconds(ms);
            v.StartAnimation("Scale", s);
        });
        MotionFx.Translate(tip, new Vector3(0, 6, 0), Vector3.Zero, ms);
    }

    // ───────────────────────── Dock magnification ─────────────────────────
    // Only the icon under the pointer grows (1.22×, around its centre); its neighbours never move or grow (leo, 11/12).
    // Crisp at every size: each icon is laid out and rasterised at its magnified size (vector Viewbox), with
    // negative margins so its layout footprint stays 22 px, and rests scaled DOWN to 1/1.22. Hovering animates the
    // scale up to 1, so the pixels are never enlarged. Visual only: layout and hit areas never change.

    private const double MagnifyFactor = 1.22;
    private static readonly ConditionalWeakTable<FrameworkElement, object> MagnifyReady = new();

    public static void AttachDockMagnify(Panel items)
    {
        foreach (var child in items.Children)
        {
            if (child is not Button b) continue;
            b.PointerEntered += (_, a) => { if (a.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch) MagnifyTo(b, true); };
            b.PointerExited += (_, _) => MagnifyTo(b, false);
            b.PointerCanceled += (_, _) => MagnifyTo(b, false);
            b.LostFocus += (_, _) => MagnifyTo(b, false);
            if (DockIcon(b) is { } icon) PrepareIcon(icon);
        }
    }

    private static FrameworkElement? DockIcon(Button b) =>
        b.Content switch { StackPanel { Children.Count: > 0 } sp => sp.Children[0] as FrameworkElement, FrameworkElement fe => fe, _ => null };

    private static void PrepareIcon(FrameworkElement icon)
    {
        if (MagnifyReady.TryGetValue(icon, out _) || double.IsNaN(icon.Width) || double.IsNaN(icon.Height)) return;
        MagnifyReady.Add(icon, new object());
        double w = icon.Width, h = icon.Height, bigW = w * MagnifyFactor, bigH = h * MagnifyFactor;
        var m = icon.Margin;
        icon.Width = bigW; icon.Height = bigH;
        icon.Margin = new Thickness(m.Left - (bigW - w) / 2, m.Top - (bigH - h) / 2, m.Right - (bigW - w) / 2, m.Bottom - (bigH - h) / 2);
        var v = Visual(icon);
        v.CenterPoint = new Vector3((float)bigW / 2, (float)bigH / 2, 0);
        var rest = (float)(1 / MagnifyFactor);
        v.Scale = new Vector3(rest, rest, 1);
    }

    private static void MagnifyTo(Button b, bool on)
    {
        if (DockIcon(b) is not { } icon || !MagnifyReady.TryGetValue(icon, out _)) return;
        var v = Visual(icon);
        var s = on && Motion.AnimationsEnabled ? 1f : (float)(1 / MagnifyFactor);
        if (!Motion.AnimationsEnabled) { v.StopAnimation("Scale"); v.Scale = new Vector3(s, s, 1); return; }
        Vector3To(v, "Scale", new Vector3(s, s, 1), on ? 200 : 300, Motion.Settle(v.Compositor));
    }

    /// <summary>Probe: magnifies only the dock button under x (null = none), like the pointer would.</summary>
    internal static void Magnify(Panel items, double? x)
    {
        foreach (var child in items.Children)
        {
            if (child is not Button b) continue;
            var left = b.TransformToVisual(items).TransformPoint(new Point(0, 0)).X;
            MagnifyTo(b, x is { } px && px >= left && px < left + b.ActualWidth);
        }
    }

    // ───────────────────────── Soft Dissolve (page transition) ─────────────────────────
    // Reference (page lab "dissolve"): the current page leaves with opacity 1 → 0, blur 0 → 10 px and y 0 → −18
    // in d · .48; the next page enters with opacity 0 → 1, blur 10 → 0 and y 18 → 0 in d · .52.
    // WinUI has no blur without Win2D: the outgoing page is a bitmap, and a 1/12-scale copy of it, stretched
    // with linear filtering, is cross-faded over the sharp one to build the blur. The incoming page fades and rises.

    public const int SoftDissolveDuration = 640;
    private static Grid? _dissolve;
    private static int _dissolveSeq;

    public static async void SoftDissolve(FrameworkElement host, Action swap, int d = SoftDissolveDuration)
    {
        var layer = MotionFx.Layer;
        var seq = ++_dissolveSeq;
        if (_dissolve is { Parent: Panel oldParent }) { oldParent.Children.Remove(_dissolve); _dissolve = null; Visual(host).Opacity = 1; }
        if (layer is null || !Motion.AnimationsEnabled || host.ActualWidth <= 0 || host.XamlRoot is null)
        {
            swap();
            if (Motion.FadesEnabled && !Motion.AnimationsEnabled) MotionFx.FadeIn(host);
            return;
        }

        var w = (int)Math.Ceiling(host.ActualWidth); var h = (int)Math.Ceiling(host.ActualHeight);
        var sharp = new RenderTargetBitmap();
        try { await sharp.RenderAsync(host); }
        catch (Exception) { swap(); return; }
        if (seq != _dissolveSeq) return; // a newer navigation took over

        // The bitmap goes right above the page and below the shell chrome (top bar, dock), in the page's cell.
        if (host.Parent is not Panel parent) { swap(); return; }
        var box = new Grid { IsHitTestVisible = false };
        Grid.SetRow(box, Grid.GetRow(host)); Grid.SetColumn(box, Grid.GetColumn(host));
        Grid.SetRowSpan(box, Grid.GetRowSpan(host)); Grid.SetColumnSpan(box, Grid.GetColumnSpan(host));
        // Blur without Win2D: eight copies of the page offset 7 px around a circle, averaged by opacity.
        var softImg = new Grid();
        for (var k = 0; k < 8; k++)
        {
            var ang = k * Math.PI / 4;
            softImg.Children.Add(new Image
            {
                Source = sharp, Width = w, Height = h, Stretch = Stretch.Fill, Opacity = 1.0 / (k + 1),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                RenderTransform = new TranslateTransform { X = 7 * Math.Cos(ang), Y = 7 * Math.Sin(ang) },
            });
        }
        var sharpImg = new Image { Source = sharp, Width = w, Height = h, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        box.Children.Add(softImg);
        box.Children.Add(sharpImg);
        parent.Children.Insert(parent.Children.IndexOf(host) + 1, box);
        _dissolve = box;
        layer = null; // not used: the box lives in the page's parent
        var hv = Visual(host);
        var c = hv.Compositor;
        hv.Opacity = 0; // the bitmap stands in for the outgoing page

        var outMs = (int)(d * .48); var inMs = d - outMs;
        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        var sv = Visual(sharpImg); var bv = Visual(softImg);
        var sharpOut = c.CreateScalarKeyFrameAnimation();
        sharpOut.InsertKeyFrame(0f, 1f); sharpOut.InsertKeyFrame(.55f, 0f, Motion.Ease(c)); sharpOut.InsertKeyFrame(1f, 0f);
        sharpOut.Duration = TimeSpan.FromMilliseconds(outMs);
        var softOut = c.CreateScalarKeyFrameAnimation();
        softOut.InsertKeyFrame(0f, 0f); softOut.InsertKeyFrame(.4f, .9f, Motion.Ease(c)); softOut.InsertKeyFrame(1f, 0f, Motion.Ease(c));
        softOut.Duration = TimeSpan.FromMilliseconds(outMs);
        sv.StartAnimation("Opacity", sharpOut);
        bv.StartAnimation("Opacity", softOut);
        MotionFx.Translate(box, Vector3.Zero, new Vector3(0, -18, 0), outMs);
        batch.End();
        batch.Completed += (_, _) =>
        {
            if (seq != _dissolveSeq) return;
            parent.Children.Remove(box);
            if (_dissolve == box) _dissolve = null;
            swap();
            var fade = c.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0f, 0f); fade.InsertKeyFrame(1f, 1f, Motion.Ease(c));
            fade.Duration = TimeSpan.FromMilliseconds(inMs);
            hv.StartAnimation("Opacity", fade);
            MotionFx.Translate(host, new Vector3(0, 18, 0), Vector3.Zero, inMs);
        };
    }

    // ───────────────────────── Palette Dissolve ─────────────────────────
    // Reference (theme lab "dissolve"): the composition in the next mode cross-fades over the current one
    // (opacity 0 → 1 for d) without moving anything. Here the current look is a bitmap fading out over the
    // already-updated page. Used for the privacy mode (values shown ↔ hidden), the app's one live display mode.

    public static bool DissolveActive { get; private set; }

    public static async void PaletteDissolve(FrameworkElement host, Action apply, int d = 620)
    {
        var layer = MotionFx.Layer;
        if (layer is null || !Motion.FadesEnabled || host.ActualWidth <= 0 || host.XamlRoot is null) { apply(); return; }
        var shot = new RenderTargetBitmap();
        try { await shot.RenderAsync(host); }
        catch (Exception) { apply(); return; }
        var origin = host.TransformToVisual(layer).TransformPoint(new Point(0, 0));
        var img = new Image
        {
            Source = shot, Width = host.ActualWidth, Height = host.ActualHeight, Stretch = Stretch.Fill, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(origin.X, origin.Y, 0, 0),
        };
        layer.Children.Insert(0, img);
        DissolveActive = true;
        apply();
        var v = Visual(img);
        var c = v.Compositor;
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0f, 1f);
        a.InsertKeyFrame(1f, 0f, c.CreateCubicBezierEasingFunction(new Vector2(.4f, 0f), new Vector2(.2f, 1f)));
        a.Duration = TimeSpan.FromMilliseconds(Motion.AnimationsEnabled ? d : MotionTokens.ReducedFade);
        // One frame for the pages to re-render the values under the bitmap before it starts fading.
        a.DelayTime = TimeSpan.FromMilliseconds(34);
        a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        v.StartAnimation("Opacity", a);
        batch.End();
        batch.Completed += (_, _) => { layer.Children.Remove(img); DissolveActive = false; };
    }

    // ───────────────────────── Digit Roll ─────────────────────────
    // A changed figure rolls: the old value leaves through the top of its line box while the new one rises from
    // below (or the reverse when the value went down), both masked by the line (Short, primary ease).

    private static readonly ConditionalWeakTable<TextBlock, Grid> Rolls = new();

    public static async void RollText(TextBlock text, string value, int direction)
    {
        if (text.Text == value) return;
        var layer = MotionFx.Layer;
        if (layer is null || !Motion.AnimationsEnabled || text.ActualWidth <= 0 || text.XamlRoot is null || !text.IsLoaded)
        {
            text.Text = value;
            if (Motion.FadesEnabled && !Motion.AnimationsEnabled) MotionFx.FadeIn(text);
            return;
        }
        if (Rolls.TryGetValue(text, out var running)) { layer.Children.Remove(running); Rolls.Remove(text); }
        var shot = new RenderTargetBitmap();
        try { await shot.RenderAsync(text); }
        catch (Exception) { text.Text = value; return; }

        var w = (float)text.ActualWidth; var h = (float)text.ActualHeight;
        var origin = text.TransformToVisual(layer).TransformPoint(new Point(0, 0));
        var box = new Grid
        {
            Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(origin.X, origin.Y, 0, 0), IsHitTestVisible = false, Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) },
        };
        var img = new Image { Source = shot, Width = w, Height = h, Stretch = Stretch.Fill };
        box.Children.Add(img);
        layer.Children.Add(box);
        Rolls.AddOrUpdate(text, box);

        text.Text = value;
        var dir = direction >= 0 ? 1f : -1f; // 1: new value rises from below
        var tv = Visual(text);
        var c = tv.Compositor;
        var clip = c.CreateInsetClip();
        tv.Clip = clip;
        var ms = MotionTokens.Short + 40;
        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        MotionFx.Translate(text, new Vector3(0, dir * h, 0), Vector3.Zero, ms);
        MotionFx.Translate(img, Vector3.Zero, new Vector3(0, -dir * h, 0), ms);
        var inset = c.CreateScalarKeyFrameAnimation();
        inset.InsertKeyFrame(0f, h);
        inset.InsertKeyFrame(1f, 0f, Motion.Ease(c));
        inset.Duration = TimeSpan.FromMilliseconds(ms);
        clip.StartAnimation(dir > 0 ? "BottomInset" : "TopInset", inset);
        batch.End();
        batch.Completed += (_, _) =>
        {
            layer.Children.Remove(box);
            if (Rolls.TryGetValue(text, out var b) && b == box) Rolls.Remove(text);
            if (tv.Clip == clip) tv.Clip = null;
        };
    }

    /// <summary>First signed number in a string ("Histórico +4,21% ·" → 4.21), for the roll direction.</summary>
    public static double? NumberIn(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(s, @"([+−-])?\s?(\d[\d.]*(,\d+)?)");
        if (!m.Success || !double.TryParse(m.Groups[2].Value.Replace(".", "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) return null;
        return m.Groups[1].Value is "−" or "-" ? -v : v;
    }

    // ───────────────────────── FLIP (Tile Shuffle, Toast Stack) ─────────────────────────
    // Reference (objects lab "Tile Shuffle"): blocks that change position are animated First-Last-Invert-Play:
    // each keeps its old place as an offset and glides to the new one; new blocks scale in from .96.

    public static Dictionary<object, Point> CapturePositions(Panel panel)
    {
        var map = new Dictionary<object, Point>();
        foreach (var child in panel.Children)
            if (child is FrameworkElement { Tag: { } key } fe && fe.ActualWidth > 0)
                map[key] = fe.TransformToVisual(panel).TransformPoint(new Point(0, 0));
        return map;
    }

    public static void Flip(Panel panel, Dictionary<object, Point> before, int ms = MotionTokens.Medium, bool enterNew = true)
    {
        if (before.Count == 0 || !Motion.FadesEnabled) return;
        panel.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            panel.UpdateLayout();
            var i = 0;
            foreach (var child in panel.Children)
            {
                if (child is not FrameworkElement { Tag: { } key } fe) continue;
                if (before.TryGetValue(key, out var old))
                {
                    var now = fe.TransformToVisual(panel).TransformPoint(new Point(0, 0));
                    var dx = (float)(old.X - now.X); var dy = (float)(old.Y - now.Y);
                    if (Math.Abs(dx) < 1 && Math.Abs(dy) < 1) continue;
                    if (Motion.AnimationsEnabled) MotionFx.Translate(fe, new Vector3(dx, dy, 0), Vector3.Zero, ms);
                    else MotionFx.FadeIn(fe);
                }
                else if (enterNew)
                {
                    if (!Motion.AnimationsEnabled) { MotionFx.FadeIn(fe); continue; }
                    var v = Visual(fe);
                    var c = v.Compositor;
                    v.CenterPoint = new Vector3((float)fe.ActualWidth / 2, (float)fe.ActualHeight / 2, 0);
                    var s = c.CreateVector3KeyFrameAnimation();
                    s.InsertKeyFrame(0f, new Vector3(.96f, .96f, 1));
                    s.InsertKeyFrame(1f, Vector3.One, Motion.Ease(c));
                    s.Duration = TimeSpan.FromMilliseconds(ms);
                    s.DelayTime = TimeSpan.FromMilliseconds(i * 40);
                    s.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
                    v.StartAnimation("Scale", s);
                    MotionFx.FadeInOver(fe, ms, i * 40);
                    i++;
                }
            }
        });
    }

    // ───────────────────────── helpers ─────────────────────────

    private static Visual Visual(UIElement el) => ElementCompositionPreview.GetElementVisual(el);

    private static void ScalarTo(CompositionObject v, string prop, float to, int ms, CompositionEasingFunction? ease)
    {
        var a = v.Compositor.CreateScalarKeyFrameAnimation();
        if (ease is null) a.InsertKeyFrame(1f, to); else a.InsertKeyFrame(1f, to, ease);
        a.Duration = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        v.StartAnimation(prop, a);
    }

    private static void Vector3To(Visual v, string prop, Vector3 to, int ms, CompositionEasingFunction ease)
    {
        var a = v.Compositor.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(1f, to, ease);
        a.Duration = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        v.StartAnimation(prop, a);
    }

    internal static DependencyObject? FindByName(DependencyObject root, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Name: var n } && n == name) return child;
            if (FindByName(child, name) is { } hit) return hit;
        }
        return null;
    }
}