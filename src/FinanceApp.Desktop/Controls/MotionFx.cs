using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Procedural and geometric effects ported from compose_system_microanimations_v09.html
/// (docs/motion/audit.md maps each one to its reference code). Everything honours
/// <see cref="Motion.Level"/>: Completo runs the effect, Reduzido a 140 ms fade at most, Desativado the final state.
/// Each entry point cancels a run already in progress on the same element before starting.
/// </summary>
public static class MotionFx
{
    /// <summary>Full-window overlay layer (MainWindow.FxLayer) used by the curtain, track and shared highlight.</summary>
    public static Grid? Layer { get; set; }

    /// <summary>Reference durations: the demo default speed of the page lab (820 ms).</summary>
    public const int PageTransition = 820;

    private static readonly Color Pink = Color.FromArgb(0xFF, 0xF3, 0x4F, 0x99);
    private static readonly Color Ink = Color.FromArgb(0xFF, 0x10, 0x11, 0x17);

    // ───────────────────────── Glyph Decode ─────────────────────────
    // Reference (micro-lab "glyph"): every 42 ms each character i shows a random kanji until the run's progress q
    // reaches threshold .16 + (i / (n − 1)) · .67, then it locks to its final character; spaces stay spaces.
    // Unlocked glyphs are soft grey (#cfd1db), locked ones take the final colour.

    private const string Kanji = "設計未来情報変換探索技術世界信号知識電力機構質感動作速度方法運転管理光線星海形態創造形状研究分析透明黒白緑青赤色流体図形音波粒子統合開発最適化山川水空心花鳥夢語文字東京";
    private static readonly ConditionalWeakTable<TextBlock, DispatcherQueueTimer> TextTimers = new();
    private static readonly Random Rng = new();

    /// <summary>
    /// Decodes <paramref name="target"/> into <paramref name="text"/>. Only for short display titles and highlights:
    /// never money, inputs, errors or long text (more than 48 characters falls back to a plain set).
    /// </summary>
    public static void GlyphDecode(TextBlock text, string? target = null, int durationMs = 1000)
    {
        target ??= text.Text;
        StopText(text);
        if (!Motion.AnimationsEnabled || target.Length is 0 or > 48)
        {
            text.Text = target;
            if (Motion.FadesEnabled && !Motion.AnimationsEnabled) FadeIn(text);
            return;
        }

        var softGrey = new SolidColorBrush(Color.FromArgb(0xFF, 0xCF, 0xD1, 0xDB));
        if (text.Foreground is SolidColorBrush { Color: var fg } && fg.R + fg.G + fg.B < 300)
            softGrey = new SolidColorBrush(Color.FromArgb(0xFF, 0x6E, 0x69, 0x76)); // dark text on paper
        var saved = (text.TextWrapping, text.LineHeight, text.LineStackingStrategy);
        var lineHeight = text.ActualHeight > 0 ? text.ActualHeight : text.FontSize * 1.3;
        text.TextWrapping = TextWrapping.NoWrap;
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        text.LineHeight = saved.LineHeight > 0 ? saved.LineHeight : lineHeight;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(text, target);

        var n = target.Length;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = text.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(42);
        void Render()
        {
            var q = clock.ElapsedMilliseconds / (double)durationMs;
            if (q >= 1)
            {
                timer.Stop();
                TextTimers.Remove(text);
                text.Inlines.Clear();
                text.Text = target;
                (text.TextWrapping, text.LineHeight, text.LineStackingStrategy) = saved;
                text.ClearValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty);
                return;
            }
            text.Inlines.Clear();
            var locked = new System.Text.StringBuilder();
            for (var i = 0; i < n; i++)
            {
                var ch = target[i];
                var threshold = .16 + (i / (double)Math.Max(1, n - 1)) * .67;
                if (ch == ' ' || q >= threshold) { locked.Append(ch); continue; }
                if (locked.Length > 0) { text.Inlines.Add(new Run { Text = locked.ToString() }); locked.Clear(); }
                // Kanji are full-width: drawn at .62 em so the transient line keeps roughly the final width.
                text.Inlines.Add(new Run { Text = Kanji[Rng.Next(Kanji.Length)].ToString(), Foreground = softGrey, FontSize = text.FontSize * .58 });
            }
            if (locked.Length > 0) text.Inlines.Add(new Run { Text = locked.ToString() });
        }
        timer.Tick += (_, _) => Render();
        TextTimers.AddOrUpdate(text, timer);
        Render();
        timer.Start();
    }

    // ───────────────────────── Glyph Scramble ─────────────────────────
    // Reference (hover "scramble"): on pointerenter / focus, 16 frames 37 ms apart; character i resolves once
    // frame / 15 > i / length, otherwise it shows a random glyph from 森月和空山光川風星水音.

    private const string ScrambleGlyphs = "森月和空山光川風星水音";

    public static readonly DependencyProperty ScrambleProperty = DependencyProperty.RegisterAttached(
        "Scramble", typeof(bool), typeof(MotionFx), new PropertyMetadata(false, OnScrambleChanged));
    public static bool GetScramble(DependencyObject o) => (bool)o.GetValue(ScrambleProperty);
    public static void SetScramble(DependencyObject o, bool v) => o.SetValue(ScrambleProperty, v);

    private static readonly List<WeakReference<FrameworkElement>> ScrambleTargets = [];

    private static void OnScrambleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.PointerEntered -= Scramble_Enter;
        fe.GotFocus -= Scramble_Focus;
        if (e.NewValue is true)
        {
            fe.PointerEntered += Scramble_Enter;
            fe.GotFocus += Scramble_Focus;
            ScrambleTargets.Add(new WeakReference<FrameworkElement>(fe));
        }
    }

    private static void Scramble_Enter(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => Scramble((FrameworkElement)sender);

    private static void Scramble_Focus(object sender, RoutedEventArgs e)
    {
        if (sender is Control { FocusState: FocusState.Keyboard } c) Scramble(c);
    }

    /// <summary>Finds a scramble target by its text or automation name (used by the DEBUG motion probe).</summary>
    internal static FrameworkElement? FindScrambleTarget(string name)
    {
        foreach (var w in ScrambleTargets)
            if (w.TryGetTarget(out var fe) && fe.XamlRoot is not null &&
                (Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(fe) == name || (fe as ContentControl)?.Content as string == name || (fe as TextBlock)?.Text == name))
                return fe;
        return null;
    }

    /// <summary>Scrambles a TextBlock, or a button whose content is a string, keeping its size (the hitbox never changes).</summary>
    public static void Scramble(FrameworkElement element)
    {
        if (!Motion.AnimationsEnabled) return;
        TextBlock? text = element as TextBlock;
        string? final = text?.Text;
        ContentControl? host = null;
        if (text is null && element is ContentControl { Content: string s } cc && s.Length > 0)
        {
            host = cc; final = s;
            text = new TextBlock { Text = s, TextWrapping = TextWrapping.NoWrap };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(cc, s);
            cc.MinWidth = Math.Max(cc.MinWidth, cc.ActualWidth);
            cc.MaxWidth = cc.ActualWidth; // the hitbox never changes while the glyphs run
            cc.Content = text;
        }
        if (text is null || string.IsNullOrEmpty(final) || TextTimers.TryGetValue(text, out _)) return;

        var frame = 0;
        var len = final.Length;
        var timer = text.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(37);
        var glyphSize = text.FontSize * .56; // full-width glyphs at ~.56 em keep the label at its own width
        void Render()
        {
            text.Inlines.Clear();
            var done = new System.Text.StringBuilder();
            for (var i = 0; i < len; i++)
            {
                var ch = final[i];
                if (ch == ' ' || frame / 15.0 > i / (double)len) { done.Append(ch); continue; }
                if (done.Length > 0) { text.Inlines.Add(new Run { Text = done.ToString() }); done.Clear(); }
                text.Inlines.Add(new Run { Text = ScrambleGlyphs[Rng.Next(ScrambleGlyphs.Length)].ToString(), FontSize = glyphSize });
            }
            if (done.Length > 0) text.Inlines.Add(new Run { Text = done.ToString() });
        }
        timer.Tick += (_, _) =>
        {
            frame++;
            if (frame > 15)
            {
                timer.Stop();
                TextTimers.Remove(text);
                text.Inlines.Clear();
                text.Text = final;
                if (host is not null) { host.Content = final; host.ClearValue(FrameworkElement.MinWidthProperty); host.ClearValue(FrameworkElement.MaxWidthProperty); }
                return;
            }
            Render();
        };
        TextTimers.AddOrUpdate(text, timer);
        Render();
        timer.Start();
    }

    private static void StopText(TextBlock text)
    {
        if (TextTimers.TryGetValue(text, out var t)) { t.Stop(); TextTimers.Remove(text); }
    }

    // ───────────────────────── Editorial Type Wipe ─────────────────────────
    // Reference (micro-lab "wipe"): each line sits in an overflow:hidden box; the text rises from translateY(120%)
    // to 0 between 15 % and 60 % of the run; the second line starts duration · .13 later. Here the mask is a real
    // composition inset clip on the line whose bottom edge moves with the text, so the window stays fixed in
    // the parent while the glyphs travel up through it.

    public static void TypeWipe(FrameworkElement line, int delayMs = 0, int durationMs = 1300)
    {
        if (!Motion.FadesEnabled) return;
        var v = ElementCompositionPreview.GetElementVisual(line);
        var c = v.Compositor;
        if (!Motion.AnimationsEnabled) { FadeIn(line, delayMs); return; }

        ElementCompositionPreview.SetIsTranslationEnabled(line, true);
        var h = (float)(line.ActualHeight > 0 ? line.ActualHeight : line.DesiredSize.Height);
        if (h <= 0) return;
        var off = 1.2f * h;
        var clip = c.CreateInsetClip(-40, -8, -40, off - 2);
        v.Clip = clip;

        var move = c.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(0f, new Vector3(0, off, 0));
        move.InsertKeyFrame(.15f, new Vector3(0, off, 0));
        move.InsertKeyFrame(.60f, Vector3.Zero, Motion.Ease(c));
        move.InsertKeyFrame(1f, Vector3.Zero);
        move.Duration = TimeSpan.FromMilliseconds(durationMs);
        move.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        move.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

        var mask = c.CreateScalarKeyFrameAnimation();
        mask.InsertKeyFrame(0f, off - 2);
        mask.InsertKeyFrame(.15f, off - 2);
        mask.InsertKeyFrame(.60f, -2, Motion.Ease(c));
        mask.InsertKeyFrame(1f, -2);
        mask.Duration = move.Duration;
        mask.DelayTime = move.DelayTime;
        mask.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        v.StartAnimation("Translation", move);
        clip.StartAnimation("BottomInset", mask);
        batch.End();
        batch.Completed += (_, _) =>
        {
            if (v.Clip == clip) v.Clip = null;
        };
    }

    /// <summary>
    /// Page header entrance: Glyph Decode (kanji resolving into the text) on the title and on its eyebrow, and the
    /// remaining header items (actions, selectors) staggered in. The title no longer rises from below (leo, 11/12:
    /// the decode belongs on titles and subtitles, not on buttons).
    /// </summary>
    public static void EditorialHeader(Panel header, TextBlock headline, string key)
    {
        var others = new List<UIElement>();
        TextBlock? eyebrow = null;
        var eyebrowStyle = Application.Current.Resources.TryGetValue("FaEyebrowText", out var s) ? s as Style : null;
        DependencyObject node = headline;
        while (VisualTreeHelper.GetParent(node) is Panel parent)
        {
            foreach (var child in parent.Children)
            {
                if (child == node) continue;
                if (eyebrow is null && child is TextBlock tb && tb.Style == eyebrowStyle) eyebrow = tb;
                else others.Add(child);
            }
            node = parent;
            if (parent == header) break;
        }
        if (eyebrow is not null) GlyphDecode(eyebrow, null, 700);
        GlyphDecode(headline, null, 900);
        Motion.Stagger(others, 55, 12);
    }

    // ───────────────────────── Grid Stagger ─────────────────────────
    // Reference (micro-lab "mosaic", mosaicIn): opacity 0, translateY(22px) scale(.96) held for the first 13 % of the
    // run, settled at 57 %; tile i starts i · step later.

    public static void GridStagger(IEnumerable<UIElement> tiles, int stepMs = 55, int durationMs = 900)
    {
        var i = 0;
        foreach (var tile in tiles)
        {
            var delay = i++ * stepMs;
            if (!Motion.FadesEnabled) continue;
            if (!Motion.AnimationsEnabled) { FadeIn(tile, Math.Min(delay, 60)); continue; }
            ElementCompositionPreview.SetIsTranslationEnabled(tile, true);
            var v = ElementCompositionPreview.GetElementVisual(tile);
            var c = v.Compositor;
            if (tile is FrameworkElement fe) v.CenterPoint = new Vector3((float)fe.ActualWidth / 2, (float)fe.ActualHeight / 2, 0);
            ScalarKeyFrameAnimation op = c.CreateScalarKeyFrameAnimation();
            op.InsertKeyFrame(0f, 0f); op.InsertKeyFrame(.13f, 0f); op.InsertKeyFrame(.57f, 1f, Motion.Ease(c)); op.InsertKeyFrame(1f, 1f);
            var mv = c.CreateVector3KeyFrameAnimation();
            mv.InsertKeyFrame(0f, new Vector3(0, 22, 0)); mv.InsertKeyFrame(.13f, new Vector3(0, 22, 0)); mv.InsertKeyFrame(.57f, Vector3.Zero, Motion.Ease(c)); mv.InsertKeyFrame(1f, Vector3.Zero);
            var sc = c.CreateVector3KeyFrameAnimation();
            sc.InsertKeyFrame(0f, new Vector3(.96f, .96f, 1)); sc.InsertKeyFrame(.13f, new Vector3(.96f, .96f, 1)); sc.InsertKeyFrame(.57f, Vector3.One, Motion.Ease(c)); sc.InsertKeyFrame(1f, Vector3.One);
            foreach (KeyFrameAnimation a in new KeyFrameAnimation[] { op, mv, sc })
            {
                a.Duration = TimeSpan.FromMilliseconds(durationMs);
                a.DelayTime = TimeSpan.FromMilliseconds(delay);
                a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            }
            v.StartAnimation("Opacity", op);
            v.StartAnimation("Translation", mv);
            v.StartAnimation("Scale", sc);
        }
    }

    /// <summary>Rule under an editorial title: scaleX 0 → 1 from the left between 38 % and 75 % of the run.</summary>
    public static void RuleDraw(FrameworkElement rule, int delayMs = 0, int durationMs = 1300)
    {
        if (!Motion.FadesEnabled) return;
        if (!Motion.AnimationsEnabled) { FadeIn(rule, delayMs); return; }
        var v = ElementCompositionPreview.GetElementVisual(rule);
        var c = v.Compositor;
        v.CenterPoint = Vector3.Zero;
        var a = c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(0f, new Vector3(0, 1, 1));
        a.InsertKeyFrame(.38f, new Vector3(0, 1, 1));
        a.InsertKeyFrame(.75f, Vector3.One, Motion.Ease(c));
        a.InsertKeyFrame(1f, Vector3.One);
        a.Duration = TimeSpan.FromMilliseconds(durationMs);
        a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        v.StartAnimation("Scale", a);
    }

    // ───────────────────────── Split Curtain ─────────────────────────
    // Reference (page transition "curtain"): two half-width panes (left #101117, right pink) close from
    // translateY(∓110 %) to 0 in d · .48, the page is swapped while covered, then they leave to ±110 % in d · .52.

    private static Grid? _curtain;

    public static void SplitCurtain(Action swap, int d = PageTransition, Action? covered = null)
    {
        var layer = Layer;
        if (layer is null || !Motion.AnimationsEnabled || layer.ActualHeight <= 0) { swap(); covered?.Invoke(); return; }
        if (_curtain is not null) { layer.Children.Remove(_curtain); _curtain = null; }

        var h = (float)layer.ActualHeight;
        var grid = new Grid { IsHitTestVisible = true };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new Border { Background = new SolidColorBrush(Ink) };
        var right = new Border { Background = new SolidColorBrush(Pink) };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        layer.Children.Add(grid);
        _curtain = grid;

        var panes = new[] { (left, -1.1f * h), (right, 1.1f * h) };
        foreach (var (pane, y) in panes)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(pane, true);
            ElementCompositionPreview.GetElementVisual(pane).Properties.InsertVector3("Translation", new Vector3(0, y, 0));
        }

        var c = ElementCompositionPreview.GetElementVisual(grid).Compositor;
        var close = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        foreach (var (pane, y) in panes) Translate(pane, new Vector3(0, y, 0), Vector3.Zero, (int)(d * .48));
        close.End();
        close.Completed += (_, _) =>
        {
            swap();
            covered?.Invoke();
            // One frame for the new page to lay out under the panes before they open.
            grid.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                var open = c.CreateScopedBatch(CompositionBatchTypes.Animation);
                foreach (var (pane, y) in panes) Translate(pane, Vector3.Zero, new Vector3(0, -y, 0), (int)(d * .52));
                open.End();
                open.Completed += (_, _) =>
                {
                    layer.Children.Remove(grid);
                    if (_curtain == grid) _curtain = null;
                };
            });
        };
    }

    // ───────────────────────── Continuous Track ─────────────────────────
    // Reference (page transition "track"): the current page moves translateX(0 → −100 %) while the next one,
    // on the same horizontal rail, moves translateX(100 % → 0), both on the primary ease for d.
    // The outgoing content is a bitmap of the host taken just before the swap; the host itself carries
    // the incoming content, clipped to its own bounds while it travels.

    private static readonly ConditionalWeakTable<FrameworkElement, FrameworkElement> Tracks = new();

    /// <summary>Height of the floating dock and its margin, from the bottom of the window.</summary>
    public const double DockBand = 96;

    /// <param name="scroller">The page that holds a host taller than the window, in a Grid shared with its tabs. It returns to the top, and the leaving panel travels under the tabs and the dock.</param>
    public static async void TrackSwap(FrameworkElement host, Action swap, int direction, int d = PageTransition, ScrollViewer? scroller = null)
    {
        var layer = Layer;
        if (layer is null || !Motion.AnimationsEnabled || host.ActualWidth <= 0 || host.XamlRoot is null)
        {
            swap();
            scroller?.ChangeView(null, 0, null, disableAnimation: true);
            if (Motion.FadesEnabled && !Motion.AnimationsEnabled) FadeIn(host);
            return;
        }
        if (Tracks.TryGetValue(host, out var running)) { Detach(running); Tracks.Remove(host); }

        var rtb = new RenderTargetBitmap();
        try { await rtb.RenderAsync(host); }
        catch (Exception) { swap(); scroller?.ChangeView(null, 0, null, disableAnimation: true); return; }

        var w = (float)host.ActualWidth;
        var hh = (float)host.ActualHeight;
        var origin = host.TransformToVisual(layer).TransformPoint(new Point(0, 0));
        var box = new Grid
        {
            Width = w, Height = hh, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(origin.X, origin.Y, 0, 0), IsHitTestVisible = false,
            Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, hh) },
        };
        var shot = new Image { Source = rtb, Width = w, Height = hh, Stretch = Stretch.Fill };
        box.Children.Add(shot);
        // Beside the host the bitmap stays below the tabs, which hide the panel's top line under the selected one; the
        // window's layer is above everything. The canvas takes no space, whatever the height of the leaving panel.
        var page = scroller is null ? null : host.Parent as Grid;
        FrameworkElement carrier = box;
        if (page is null)
        {
            layer.Children.Add(box);
        }
        else
        {
            carrier = new Canvas { IsHitTestVisible = false, Children = { box } };
            Grid.SetRow(carrier, Grid.GetRow(host));
            page.Children.Add(carrier);
        }
        Tracks.AddOrUpdate(host, carrier);

        swap();

        // The swap may move the host (a header with one more line): the leaving bitmap rides at the new height.
        host.UpdateLayout();
        var top = host.TransformToVisual(layer).TransformPoint(new Point(0, 0)).Y;
        box.Margin = new Thickness(origin.X, top, 0, 0);
        if (scroller is { Content: UIElement content } && page is not null)
        {
            // The new panel starts at the top of the page. The bitmap keeps the rows that were on screen and is cut
            // to the area below the tabs and above the dock.
            var settled = scroller.TransformToVisual(layer).TransformPoint(new Point(0, 0)).Y + host.TransformToVisual(content).TransformPoint(new Point(0, 0)).Y;
            var bottom = host.XamlRoot.Size.Height - DockBand;
            box.Margin = new Thickness(0, top - settled, 0, 0);
            box.Clip.Rect = new Rect(0, Math.Max(0, settled - top), w, Math.Max(0, bottom - Math.Max(settled, top)));
            scroller.ChangeView(null, 0, null, disableAnimation: true);
        }

        var dir = direction >= 0 ? 1f : -1f;
        var hv = ElementCompositionPreview.GetElementVisual(host);
        var c = hv.Compositor;
        ElementCompositionPreview.SetIsTranslationEnabled(host, true);
        ElementCompositionPreview.SetIsTranslationEnabled(shot, true);
        hv.Properties.InsertVector3("Translation", new Vector3(dir * w, 0, 0));
        var clip = c.CreateInsetClip();
        hv.Clip = clip;

        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        Translate(host, new Vector3(dir * w, 0, 0), Vector3.Zero, d);
        Translate(shot, Vector3.Zero, new Vector3(-dir * w, 0, 0), d);
        var inset = c.CreateScalarKeyFrameAnimation();
        inset.InsertKeyFrame(0f, w);
        inset.InsertKeyFrame(1f, 0f, Motion.Ease(c));
        inset.Duration = TimeSpan.FromMilliseconds(d);
        clip.StartAnimation(dir > 0 ? "RightInset" : "LeftInset", inset);
        batch.End();
        batch.Completed += (_, _) =>
        {
            Detach(carrier);
            if (Tracks.TryGetValue(host, out var b) && b == carrier) Tracks.Remove(host);
            if (hv.Clip == clip) hv.Clip = null;
        };
    }

    private static void Detach(FrameworkElement element) => (element.Parent as Panel)?.Children.Remove(element);

    // ───────────────────────── Shared Highlight ─────────────────────────
    // Reference (page transition "shared"): a pink tile labelled "<PAGE> ↗" grows from the card's rectangle
    // (radius 2 px) to the whole view (radius 0) in d · .47; the page is swapped under it; then the tile
    // leaves upwards (translateY 0 → −105 %) in d · .53.

    public static void SharedHighlight(FrameworkElement source, string label, Action navigate, int d = PageTransition)
    {
        var layer = Layer;
        if (layer is null || !Motion.AnimationsEnabled || source.XamlRoot is null || layer.ActualWidth <= 0) { navigate(); return; }

        var W = (float)layer.ActualWidth; var H = (float)layer.ActualHeight;
        var p = source.TransformToVisual(layer).TransformPoint(new Point(0, 0));
        var r = new Vector2((float)p.X, (float)p.Y);
        var size = new Vector2((float)source.ActualWidth, (float)source.ActualHeight);
        var radius = source is Control ctl ? (float)ctl.CornerRadius.TopLeft : source is Border b ? (float)b.CornerRadius.TopLeft : 2f;

        var tile = new Grid { Background = new SolidColorBrush(Pink), IsHitTestVisible = true };
        var text = new TextBlock
        {
            Text = label.ToUpperInvariant() + " ↗", Foreground = new SolidColorBrush(Ink), FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            CharacterSpacing = 120, Margin = new Thickness(22, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        tile.Children.Add(text);
        layer.Children.Add(tile);

        var tv = ElementCompositionPreview.GetElementVisual(tile);
        var c = tv.Compositor;
        var geo = c.CreateRoundedRectangleGeometry();
        geo.Offset = r; geo.Size = size; geo.CornerRadius = new Vector2(radius);
        tv.Clip = c.CreateGeometricClip(geo);
        ElementCompositionPreview.SetIsTranslationEnabled(text, true);
        ElementCompositionPreview.GetElementVisual(text).Properties.InsertVector3("Translation", new Vector3(r, 0));

        var grow = (int)(d * .47);
        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        geo.StartAnimation("Offset", V2(c, r, Vector2.Zero, grow));
        geo.StartAnimation("Size", V2(c, size, new Vector2(W, H), grow));
        geo.StartAnimation("CornerRadius", V2(c, new Vector2(radius), Vector2.Zero, grow));
        Translate(text, new Vector3(r, 0), Vector3.Zero, grow);
        batch.End();
        batch.Completed += (_, _) =>
        {
            navigate();
            tile.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                ElementCompositionPreview.SetIsTranslationEnabled(tile, true);
                var leave = c.CreateScopedBatch(CompositionBatchTypes.Animation);
                Translate(tile, Vector3.Zero, new Vector3(0, -1.05f * H, 0), (int)(d * .53));
                leave.End();
                leave.Completed += (_, _) => layer.Children.Remove(tile);
            });
        };
    }

    // ───────────────────────── Path Reveal ─────────────────────────
    // Reference (micro "path"): stroke-dasharray 1 / stroke-dashoffset 1 → 0 on cubic-bezier(.2,.8,.2,1).
    // XAML dashes are in stroke-thickness units, so the geometry's length is measured first.

    public static void DrawStroke(Shape shape, int durationMs = 900, int delayMs = 0, double? length = null)
    {
        if (!Motion.FadesEnabled) return;
        if (!Motion.AnimationsEnabled) { FadeIn(shape, delayMs); return; }
        var geometry = (shape as Path)?.Data;
        var len = length ?? (geometry is null ? 0 : GeometryLength(geometry));
        if (len <= 0) return;
        var units = len / Math.Max(.1, shape.StrokeThickness) + 2;
        shape.StrokeDashArray = new DoubleCollection { units, units };
        shape.StrokeDashOffset = units;
        var a = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = true, BeginTime = TimeSpan.FromMilliseconds(delayMs) };
        a.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(durationMs)), Value = 0,
            KeySpline = new KeySpline { ControlPoint1 = new Point(.2, .8), ControlPoint2 = new Point(.2, 1) },
        });
        var sb = new Storyboard();
        Storyboard.SetTarget(a, shape);
        Storyboard.SetTargetProperty(a, "StrokeDashOffset");
        sb.Children.Add(a);
        sb.Completed += (_, _) => { shape.ClearValue(Shape.StrokeDashArrayProperty); shape.ClearValue(Shape.StrokeDashOffsetProperty); };
        sb.Begin();
    }

    /// <summary>Length of the longest figure (dashes restart on every figure).</summary>
    public static double GeometryLength(Geometry g)
    {
        if (g is GeometryGroup group) return group.Children.Select(GeometryLength).DefaultIfEmpty(0).Max();
        if (g is not PathGeometry pg) return 0;
        double best = 0;
        foreach (var fig in pg.Figures)
        {
            double len = 0; var cur = fig.StartPoint;
            foreach (var seg in fig.Segments)
            {
                switch (seg)
                {
                    case LineSegment l: len += Dist(cur, l.Point); cur = l.Point; break;
                    case PolyLineSegment pl: foreach (var pt in pl.Points) { len += Dist(cur, pt); cur = pt; } break;
                    case BezierSegment bz:
                        len += Sample(cur, t => Cubic(cur, bz.Point1, bz.Point2, bz.Point3, t)); cur = bz.Point3; break;
                    case QuadraticBezierSegment qb:
                        { var s = cur; len += Sample(cur, t => Quad(s, qb.Point1, qb.Point2, t)); cur = qb.Point2; } break;
                    case PolyBezierSegment pb:
                        for (var i = 0; i + 2 < pb.Points.Count; i += 3)
                        { var s = cur; var (a1, a2, a3) = (pb.Points[i], pb.Points[i + 1], pb.Points[i + 2]); len += Sample(s, t => Cubic(s, a1, a2, a3, t)); cur = a3; }
                        break;
                }
            }
            best = Math.Max(best, len);
        }
        return best;

        static double Dist(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        static double Sample(Point start, Func<double, Point> f)
        {
            double l = 0; var prev = start;
            for (var k = 1; k <= 24; k++) { var p = f(k / 24.0); l += Dist(prev, p); prev = p; }
            return l;
        }
        static Point Cubic(Point p0, Point p1, Point p2, Point p3, double t)
        {
            var u = 1 - t;
            return new Point(u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X,
                             u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y);
        }
        static Point Quad(Point p0, Point p1, Point p2, double t)
        {
            var u = 1 - t;
            return new Point(u * u * p0.X + 2 * u * t * p1.X + t * t * p2.X, u * u * p0.Y + 2 * u * t * p1.Y + t * t * p2.Y);
        }
    }

    // ───────────────────────── Sheet Lift ─────────────────────────
    // Reference (page transition "sheet"): translateY(106 %) scale(.96) → translateY(0) scale(1) on the primary ease.

    public static void SheetLift(FrameworkElement sheet, int durationMs = 520)
    {
        if (!Motion.FadesEnabled) return;
        if (!Motion.AnimationsEnabled) { FadeIn(sheet); return; }
        var v = ElementCompositionPreview.GetElementVisual(sheet);
        var c = v.Compositor;
        var h = (float)Math.Max(sheet.ActualHeight, 200);
        v.CenterPoint = new Vector3((float)sheet.ActualWidth / 2, 0, 0);
        Translate(sheet, new Vector3(0, 1.06f * h, 0), Vector3.Zero, durationMs);
        var s = c.CreateVector3KeyFrameAnimation();
        s.InsertKeyFrame(0f, new Vector3(.96f, .96f, 1));
        s.InsertKeyFrame(1f, Vector3.One, Motion.Ease(c));
        s.Duration = TimeSpan.FromMilliseconds(durationMs);
        v.StartAnimation("Scale", s);
    }

    // ───────────────────────── Shake ─────────────────────────

    /// <summary>Validation shake: x 0 → −7 → 6 → −4 → 2 → 0 in 360 ms. Completo only.</summary>
    public static void Shake(UIElement element)
    {
        if (!Motion.AnimationsEnabled) return;
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var v = ElementCompositionPreview.GetElementVisual(element);
        var c = v.Compositor;
        var a = c.CreateScalarKeyFrameAnimation();
        float[] xs = [0, -7, 6, -4, 2, 0];
        for (var i = 0; i < xs.Length; i++) a.InsertKeyFrame(i / (float)(xs.Length - 1), xs[i]);
        a.Duration = TimeSpan.FromMilliseconds(360);
        v.StartAnimation("Translation.X", a);
    }

    // ───────────────────────── Magnetic Attraction ─────────────────────────
    // Reference (hover "magnetic"): the control follows the pointer by translate((x − .5)·18px, (y − .5)·14px),
    // easing back to rest on leave. Composition translation only, so the layout box stays where it is.

    // Subtle pull (leo, 11/12: the old ±9 × ±7 px "followed too hard" and hit the edges of its box): ±3 × ±2 px.
    internal const float MagnetX = 6, MagnetY = 4;

    public static readonly DependencyProperty MagneticProperty = DependencyProperty.RegisterAttached(
        "Magnetic", typeof(bool), typeof(MotionFx), new PropertyMetadata(false, OnMagneticChanged));
    public static bool GetMagnetic(DependencyObject o) => (bool)o.GetValue(MagneticProperty);
    public static void SetMagnetic(DependencyObject o, bool v) => o.SetValue(MagneticProperty, v);

    private static void OnMagneticChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        fe.PointerMoved += (_, a) =>
        {
            if (!Motion.AnimationsEnabled || a.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Touch) return;
            var p = a.GetCurrentPoint(fe).Position;
            MagnetTo(fe, (float)((p.X / Math.Max(1, fe.ActualWidth) - .5) * MagnetX), (float)((p.Y / Math.Max(1, fe.ActualHeight) - .5) * MagnetY), 320);
        };
        fe.PointerExited += (_, _) => MagnetTo(fe, 0, 0, 400);
        fe.PointerCanceled += (_, _) => MagnetTo(fe, 0, 0, 400);
        fe.Unloaded += (_, _) =>
        {
            // StopAnimation throws if Translation was never enabled (the pointer never touched the control).
            ElementCompositionPreview.SetIsTranslationEnabled(fe, true);
            try { ElementCompositionPreview.GetElementVisual(fe).StopAnimation("Translation"); } catch (ArgumentException) { }
        };
    }

    internal static void MagnetTo(FrameworkElement fe, float x, float y, int ms)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(fe, true);
        var v = ElementCompositionPreview.GetElementVisual(fe);
        var c = v.Compositor;
        var a = c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(1f, new Vector3(x, y, 0), c.CreateCubicBezierEasingFunction(new Vector2(.2f, .8f), new Vector2(.2f, 1f)));
        a.Duration = TimeSpan.FromMilliseconds(ms);
        v.StartAnimation("Translation", a);
    }

    // ───────────────────────── Universal Skeleton ─────────────────────────
    // Reference (micro-lab "dashboard"): a ghost layer with the same geometry as the live layer, placeholders shimmering
    // (background-position sweep, 1.15 s linear, infinite). When the data arrives the ghost leaves (opacity 1 → 0 between
    // 43 % and 69 %) and the live layer arrives (opacity 0, y + 7 → 1, 0 between 48 % and 74 %). Here the placeholders
    // are measured from the real text and figures of each card, so the skeleton is exactly the page that will appear.

    private sealed class SkeletonRun(Grid ghost, List<UIElement> live, CompositionScopedBatch? loop)
    {
        public Grid Ghost { get; } = ghost; public List<UIElement> Live { get; } = live; public CompositionScopedBatch? Loop { get; } = loop;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, SkeletonRun> Skeletons = new();

    public static void ShowSkeleton(FrameworkElement page, IEnumerable<Border> cards)
    {
        var layer = Layer;
        if (layer is null || !Motion.FadesEnabled || Skeletons.TryGetValue(page, out _)) return;
        var ghost = new Grid { IsHitTestVisible = false };
        var live = new List<UIElement>();
        var c = ElementCompositionPreview.GetElementVisual(layer).Compositor;
        var sweep = c.CreateLinearGradientBrush();
        sweep.MappingMode = CompositionMappingMode.Absolute;
        sweep.StartPoint = new Vector2(0, 0); sweep.EndPoint = new Vector2(220, 0);
        sweep.ColorStops.Add(c.CreateColorGradientStop(0f, Color.FromArgb(0xFF, 0x22, 0x23, 0x2B)));
        sweep.ColorStops.Add(c.CreateColorGradientStop(.5f, Color.FromArgb(0xFF, 0x34, 0x35, 0x40)));
        sweep.ColorStops.Add(c.CreateColorGradientStop(1f, Color.FromArgb(0xFF, 0x22, 0x23, 0x2B)));
        sweep.ExtendMode = CompositionGradientExtendMode.Wrap;
        var w = (float)layer.ActualWidth;

        foreach (var card in cards)
        {
            if (card.Child is not UIElement content || card.ActualWidth <= 0) continue;
            live.Add(content);
            ElementCompositionPreview.GetElementVisual(content).Opacity = 0f;
            foreach (var piece in Leaves(content))
            {
                var p = piece.TransformToVisual(layer).TransformPoint(new Point(0, 0));
                var ph = piece is TextBlock tb ? Math.Max(6, tb.FontSize * .72) : piece.ActualHeight;
                var pw = piece is TextBlock t2 ? Math.Min(piece.ActualWidth, MeasureText(t2)) : piece.ActualWidth;
                if (pw < 4 || ph < 4) continue;
                var bar = new Border
                {
                    Width = pw, Height = ph, CornerRadius = new CornerRadius(Math.Min(8, ph / 2)),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(p.X, p.Y + (piece.ActualHeight - ph) / 2, 0, 0),
                };
                var sprite = c.CreateSpriteVisual();
                sprite.Size = new Vector2((float)pw, (float)ph);
                sprite.Brush = sweep;
                // Every placeholder runs its own background-position sweep, as in the reference.
                bar.Background = new SolidColorBrush(Color.FromArgb(0xFF, 0x22, 0x23, 0x2B));
                ElementCompositionPreview.SetElementChildVisual(bar, sprite);
                ghost.Children.Add(bar);
            }
        }
        layer.Children.Insert(0, ghost);

        // Shimmer: background-position sweep, 1.15 s linear, forever (stopped when the ghost leaves).
        var run = c.CreateVector2KeyFrameAnimation();
        run.InsertKeyFrame(0f, new Vector2(-220, 0));
        run.InsertKeyFrame(1f, new Vector2(w + 220, 0), c.CreateLinearEasingFunction());
        run.Duration = TimeSpan.FromMilliseconds(Motion.AnimationsEnabled ? 1150 * Math.Max(1, w / 900) : 1150);
        run.IterationBehavior = AnimationIterationBehavior.Forever;
        if (Motion.AnimationsEnabled) sweep.StartAnimation("Offset", run);
        Skeletons.AddOrUpdate(page, new SkeletonRun(ghost, live, null));
    }

    /// <summary>Data arrived: the ghost leaves and the real content takes its place. No artificial delay.</summary>
    public static void HideSkeleton(FrameworkElement page)
    {
        if (!Skeletons.TryGetValue(page, out var run)) return;
        Skeletons.Remove(page);
        var layer = Layer;
        var gv = ElementCompositionPreview.GetElementVisual(run.Ghost);
        var c = gv.Compositor;
        const int d = 760;
        if (!Motion.FadesEnabled)
        {
            layer?.Children.Remove(run.Ghost);
            foreach (var l in run.Live) ElementCompositionPreview.GetElementVisual(l).Opacity = 1f;
            return;
        }
        var gone = c.CreateScalarKeyFrameAnimation();
        gone.InsertKeyFrame(0f, 1f); gone.InsertKeyFrame(.43f, 1f); gone.InsertKeyFrame(.69f, 0f, Motion.Ease(c)); gone.InsertKeyFrame(1f, 0f);
        gone.Duration = TimeSpan.FromMilliseconds(Motion.AnimationsEnabled ? d : MotionTokens.ReducedFade);
        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        gv.StartAnimation("Opacity", gone);
        foreach (var l in run.Live)
        {
            var lv = ElementCompositionPreview.GetElementVisual(l);
            var op = c.CreateScalarKeyFrameAnimation();
            op.InsertKeyFrame(0f, 0f); op.InsertKeyFrame(.48f, 0f); op.InsertKeyFrame(.74f, 1f, Motion.Ease(c)); op.InsertKeyFrame(1f, 1f);
            op.Duration = gone.Duration;
            lv.StartAnimation("Opacity", op);
            if (Motion.AnimationsEnabled)
            {
                ElementCompositionPreview.SetIsTranslationEnabled(l, true);
                var mv = c.CreateVector3KeyFrameAnimation();
                mv.InsertKeyFrame(0f, new Vector3(0, 7, 0)); mv.InsertKeyFrame(.48f, new Vector3(0, 7, 0)); mv.InsertKeyFrame(.74f, Vector3.Zero, Motion.Ease(c)); mv.InsertKeyFrame(1f, Vector3.Zero);
                mv.Duration = gone.Duration;
                lv.StartAnimation("Translation", mv);
            }
        }
        batch.End();
        batch.Completed += (_, _) =>
        {
            layer?.Children.Remove(run.Ghost);
            foreach (var l in run.Live) { var lv = ElementCompositionPreview.GetElementVisual(l); lv.StopAnimation("Opacity"); lv.Opacity = 1f; }
        };
    }

    // Visible leaves of a card that carry its geometry: text runs, figures, bars and charts.
    private static IEnumerable<FrameworkElement> Leaves(DependencyObject root)
    {
        var n = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            if (VisualTreeHelper.GetChild(root, i) is not FrameworkElement child || child.Visibility != Visibility.Visible || child.ActualWidth <= 0) continue;
            if (child is TextBlock { Text.Length: > 0 } or Shape or Image or Button or WaveLines) { yield return child; continue; }
            foreach (var leaf in Leaves(child)) yield return leaf;
        }
    }

    private static double MeasureText(TextBlock tb)
    {
        var probe = new TextBlock { Text = tb.Text, FontSize = tb.FontSize, FontFamily = tb.FontFamily, FontWeight = tb.FontWeight, CharacterSpacing = tb.CharacterSpacing };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

    // ───────────────────────── helpers ─────────────────────────

    internal static void Translate(UIElement element, Vector3 from, Vector3 to, int ms, int delayMs = 0)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var v = ElementCompositionPreview.GetElementVisual(element);
        var c = v.Compositor;
        var a = c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(0f, from);
        a.InsertKeyFrame(1f, to, Motion.Ease(c));
        a.Duration = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        v.StartAnimation("Translation", a);
    }

    private static Vector2KeyFrameAnimation V2(Compositor c, Vector2 from, Vector2 to, int ms)
    {
        var a = c.CreateVector2KeyFrameAnimation();
        a.InsertKeyFrame(0f, from);
        a.InsertKeyFrame(1f, to, Motion.Ease(c));
        a.Duration = TimeSpan.FromMilliseconds(ms);
        return a;
    }

    internal static void FadeInOver(UIElement element, int ms, int delayMs = 0)
    {
        var v = ElementCompositionPreview.GetElementVisual(element);
        var c = v.Compositor;
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0f, 0f);
        a.InsertKeyFrame(1f, 1f, Motion.Ease(c));
        a.Duration = TimeSpan.FromMilliseconds(ms);
        a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        v.StartAnimation("Opacity", a);
    }

    /// <summary>The Reduzido substitute: 140 ms opacity fade.</summary>
    internal static void FadeIn(UIElement element, int delayMs = 0)
    {
        var v = ElementCompositionPreview.GetElementVisual(element);
        var c = v.Compositor;
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0f, 0f);
        a.InsertKeyFrame(1f, 1f, Motion.Ease(c));
        a.Duration = TimeSpan.FromMilliseconds(MotionTokens.ReducedFade);
        a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        v.StartAnimation("Opacity", a);
    }
}
