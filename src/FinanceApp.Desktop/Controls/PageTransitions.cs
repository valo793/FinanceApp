using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace FinanceApp.Desktop.Controls;

/// <summary>Dock page transitions offered in Configurações › Aparência (Page Lab of the COMPOSE reference).</summary>
public enum PageTransitionKind { Diagonal, Shared, Curtain, Iris, Mosaic, Type, Stack, Track, Dissolve, Cascade }

/// <summary>
/// Catalogue of page transitions between dock pages, faithful to the reference "Page Lab" (compose_system_microanimations_v09.html).
/// Every overlay lives in the page's own grid cell, right above the page and below the shell chrome, so the top bar
/// and the dock stay sharp; nothing is hit-testable, so input is never blocked. The new page is swapped in as early
/// as the effect allows and runs its own entrance underneath. Below Completo every kind becomes a 140 ms fade
/// (Reduzido) or an instant swap (Desativado). The choice is local to the device, like the motion preference.
/// </summary>
public static class PageTransitions
{
    public static readonly (PageTransitionKind Kind, string Label)[] Catalog =
    [
        (PageTransitionKind.Diagonal, "Corte diagonal (padrão)"),
        (PageTransitionKind.Shared, "Destaque rosa"),
        (PageTransitionKind.Curtain, "Cortina dividida"),
        (PageTransitionKind.Iris, "Íris radial"),
        (PageTransitionKind.Mosaic, "Mosaico"),
        (PageTransitionKind.Type, "Tipografia"),
        (PageTransitionKind.Stack, "Pilha em profundidade"),
        (PageTransitionKind.Track, "Trilho contínuo"),
        (PageTransitionKind.Dissolve, "Dissolver suave"),
        (PageTransitionKind.Cascade, "Só a entrada em cascata"),
    ];

    private static readonly string PreferencePath = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinanceApp", "transition.txt");

    private static PageTransitionKind? _preference;

    public static PageTransitionKind Preference
    {
        get
        {
            if (_preference is { } p) return p;
            try
            {
                if (File.Exists(PreferencePath) && Enum.TryParse<PageTransitionKind>(File.ReadAllText(PreferencePath).Trim(), out var saved))
                    return (_preference = saved).Value;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return (_preference = PageTransitionKind.Diagonal).Value;
        }
        set
        {
            _preference = value;
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PreferencePath)!);
                File.WriteAllText(PreferencePath, value.ToString());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static readonly Color Pink = Color.FromArgb(0xFF, 0xF3, 0x4F, 0x99);
    private static readonly Color PinkDeep = Color.FromArgb(0xFF, 0xCE, 0x31, 0x77);
    private static readonly Color Ink = Color.FromArgb(0xFF, 0x0D, 0x0F, 0x14);
    private static readonly Color Tile = Color.FromArgb(0xFF, 0x11, 0x12, 0x19);
    private static readonly Color Paper = Color.FromArgb(0xFF, 0xF6, 0xF3, 0xEE);

    private static int _seq;
    private static Action? _cleanup;

    /// <param name="host">The page frame.</param>
    /// <param name="swap">Navigates to the next page.</param>
    /// <param name="direction">+1 when the destination is to the right of the current page in the dock, −1 otherwise.</param>
    /// <param name="label">Destination name (Type Takeover, Shared Highlight).</param>
    /// <param name="origin">The dock item that was used (focal point of the iris, start of the shared highlight).</param>
    public static void Run(FrameworkElement host, Action swap, int direction, string label, FrameworkElement? origin)
        => Run(Preference, host, swap, direction, label, origin);

    public static async void Run(PageTransitionKind kind, FrameworkElement host, Action swap, int direction, string label, FrameworkElement? origin)
    {
        var seq = ++_seq;
        _cleanup?.Invoke();
        _cleanup = null;

        if (!Motion.AnimationsEnabled || host.ActualWidth <= 0 || host.XamlRoot is null || host.Parent is not Panel)
        {
            swap();
            if (Motion.FadesEnabled && !Motion.AnimationsEnabled) MotionFx.FadeIn(host);
            return;
        }

        switch (kind)
        {
            case PageTransitionKind.Cascade: swap(); return;
            case PageTransitionKind.Dissolve: MicroFx.SoftDissolve(host, swap); return;
            case PageTransitionKind.Curtain: MotionFx.SplitCurtain(swap); return;
            case PageTransitionKind.Shared when origin is not null: MotionFx.SharedHighlight(origin, label.ToUpperInvariant(), swap); return;
            case PageTransitionKind.Shared: MotionFx.SplitCurtain(swap); return;
            case PageTransitionKind.Mosaic: Mosaic(host, swap, seq); return;
            case PageTransitionKind.Type: TypeTakeover(host, swap, label, seq); return;
        }

        // The remaining kinds need a picture of the outgoing page.
        var shot = new RenderTargetBitmap();
        try { await shot.RenderAsync(host); }
        catch (Exception) { swap(); return; }
        if (seq != _seq) return; // a newer navigation took over

        switch (kind)
        {
            case PageTransitionKind.Diagonal: Diagonal(host, swap, shot, seq); break;
            case PageTransitionKind.Iris: Iris(host, swap, shot, origin, seq); break;
            case PageTransitionKind.Stack: Stack(host, swap, shot, seq); break;
            case PageTransitionKind.Track: Track(host, swap, shot, direction, seq); break;
            default: swap(); break;
        }
    }

    // ───────────── helpers ─────────────

    private static Visual V(UIElement e) => ElementCompositionPreview.GetElementVisual(e);

    /// <summary>A clipped, non-interactive grid in the page's cell, just above (or below) the page.</summary>
    private static Grid Box(FrameworkElement host, bool above)
    {
        var parent = (Panel)host.Parent;
        var box = new Grid { IsHitTestVisible = false, Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, host.ActualWidth, host.ActualHeight) } };
        Grid.SetRow(box, Grid.GetRow(host)); Grid.SetColumn(box, Grid.GetColumn(host));
        Grid.SetRowSpan(box, Grid.GetRowSpan(host)); Grid.SetColumnSpan(box, Grid.GetColumnSpan(host));
        parent.Children.Insert(parent.Children.IndexOf(host) + (above ? 1 : 0), box);
        return box;
    }

    private static Image Picture(ImageSource src, double w, double h) => new()
    {
        Source = src, Width = w, Height = h, Stretch = Stretch.Fill,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };

    private static void Finish(int seq, FrameworkElement host, Grid box, Action? extra = null)
    {
        void Clean()
        {
            if (box.Parent is Panel p) p.Children.Remove(box);
            var hv = V(host);
            // Translation exists only once enabled (StopAnimation throws otherwise): enable it before resetting.
            ElementCompositionPreview.SetIsTranslationEnabled(host, true);
            foreach (var prop in new[] { "Translation", "Opacity", "RotationAngleInDegrees" })
                try { hv.StopAnimation(prop); } catch (ArgumentException) { }
            hv.Properties.InsertVector3("Translation", Vector3.Zero);
            hv.Opacity = 1; hv.RotationAngleInDegrees = 0; hv.Clip = null;
            extra?.Invoke();
        }
        if (seq == _seq) _cleanup = Clean;
        _ = seq;
    }

    private static void Done(int seq)
    {
        if (seq != _seq) return;
        _cleanup?.Invoke();
        _cleanup = null;
    }

    private static CompositionScopedBatch Batch(Compositor c) => c.CreateScopedBatch(CompositionBatchTypes.Animation);

    private static ScalarKeyFrameAnimation Scalar(Compositor c, float from, float to, double ms, double delay = 0, CompositionEasingFunction? ease = null)
    {
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0f, from);
        a.InsertKeyFrame(1f, to, ease ?? Motion.Ease(c));
        a.Duration = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        if (delay > 0) { a.DelayTime = TimeSpan.FromMilliseconds(delay); a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay; }
        return a;
    }

    private static Vector3KeyFrameAnimation Vector(Compositor c, Vector3 from, Vector3 to, double ms, double delay = 0)
    {
        var a = c.CreateVector3KeyFrameAnimation();
        a.InsertKeyFrame(0f, from);
        a.InsertKeyFrame(1f, to, Motion.Ease(c));
        a.Duration = TimeSpan.FromMilliseconds(Math.Max(1, ms));
        if (delay > 0) { a.DelayTime = TimeSpan.FromMilliseconds(delay); a.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay; }
        return a;
    }

    // ───────────── Diagonal Wipe ─────────────
    // Reference: a diagonal band (top edge leaning right, ~20 % wide) sweeps from left to right across the scene,
    // clip-path polygon(-15% 0,-15% 0,-55% 100%,-55% 100%) → polygon(130% 0,150% 0,110% 100%,90% 100%), and the
    // page changes behind it. Here the band is the accent pink (the "pink wash"), the next page is already in place
    // behind it and the outgoing page is a picture clipped along the diagonal just ahead of the band. 600 ms.

    public const int DiagonalDuration = 600;

    private static void Diagonal(FrameworkElement host, Action swap, RenderTargetBitmap shot, int seq)
    {
        double w = host.ActualWidth, h = host.ActualHeight;
        var angle = Math.Clamp(Math.Atan(.4 * w / h) * 180 / Math.PI, 18, 36);
        var d = Math.Sqrt(w * w + h * h) * 1.08; // square that covers the page at any rotation
        var band = w * .2;

        var box = Box(host, above: true);
        swap();

        // Rotated square → its local x axis runs across the band. The picture inside is counter-rotated upright.
        Grid Rotated()
        {
            var g = new Grid
            {
                Width = d, Height = d, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness((w - d) / 2, (h - d) / 2, 0, 0),
            };
            var gv = V(g);
            gv.CenterPoint = new Vector3((float)d / 2, (float)d / 2, 0);
            gv.RotationAngleInDegrees = (float)angle;
            return g;
        }

        var mask = Rotated();
        var upright = new Grid { Width = d, Height = d };
        var uv = V(upright);
        uv.CenterPoint = new Vector3((float)d / 2, (float)d / 2, 0);
        uv.RotationAngleInDegrees = (float)-angle;
        var pic = Picture(shot, w, h);
        pic.Margin = new Thickness((d - w) / 2, (d - h) / 2, 0, 0);
        upright.Children.Add(pic);
        mask.Children.Add(upright);

        var bandRot = Rotated();
        var stripe = new Grid { Width = band, HorizontalAlignment = HorizontalAlignment.Left };
        stripe.Children.Add(new Border { Background = new SolidColorBrush(Pink) });
        stripe.Children.Add(new Border { Background = new SolidColorBrush(PinkDeep), Width = Math.Max(6, band * .06), HorizontalAlignment = HorizontalAlignment.Left });
        bandRot.Children.Add(stripe);

        box.Children.Add(mask);
        box.Children.Add(bandRot);

        var mv = V(mask);
        var c = mv.Compositor;
        var clip = c.CreateInsetClip();
        mv.Clip = clip;
        // Only the page's own extent along the band's axis is swept, so the band enters and leaves exactly at the edges.
        var rad = angle * Math.PI / 180;
        var extent = w * Math.Cos(rad) + h * Math.Sin(rad);
        var s0 = (float)(d / 2 - extent / 2 - band); var s1 = (float)(d / 2 + extent / 2);
        // The cut follows the band's trailing third: pink first, then the new page.
        var cut = (float)(band * .5); // the old page is cut under the middle of the band
        ElementCompositionPreview.SetIsTranslationEnabled(stripe, true);
        var sv = V(stripe);

        var batch = Batch(c);
        clip.StartAnimation("LeftInset", Scalar(c, s0 + cut, s1 + cut, DiagonalDuration));
        sv.StartAnimation("Translation", Vector(c, new Vector3(s0, 0, 0), new Vector3(s1, 0, 0), DiagonalDuration));
        batch.End();
        Finish(seq, host, box);
        batch.Completed += (_, _) => Done(seq);
    }

    // ───────────── Radial Iris ─────────────
    // Reference: the next page grows out of a focal point, clip-path circle(0% at 58% 43%) → circle(130%), d = 820.
    // The focal point is the dock item that was used.

    private static void Iris(FrameworkElement host, Action swap, RenderTargetBitmap shot, FrameworkElement? origin, int seq)
    {
        double w = host.ActualWidth, h = host.ActualHeight;
        var box = Box(host, above: false);
        box.Children.Add(Picture(shot, w, h));
        swap();

        var center = new Vector2((float)(w * .58), (float)(h * .43));
        if (origin is not null && origin.XamlRoot == host.XamlRoot)
        {
            var p = origin.TransformToVisual(host).TransformPoint(new Windows.Foundation.Point(origin.ActualWidth / 2, origin.ActualHeight / 2));
            center = new Vector2((float)Math.Clamp(p.X, 0, w), (float)Math.Clamp(p.Y, 0, h));
        }
        var far = new[] { Vector2.Zero, new Vector2((float)w, 0), new Vector2(0, (float)h), new Vector2((float)w, (float)h) }.Max(k => Vector2.Distance(k, center));

        var hv = V(host);
        var c = hv.Compositor;
        var circle = c.CreateEllipseGeometry();
        circle.Center = center;
        circle.Radius = Vector2.Zero;
        hv.Clip = c.CreateGeometricClip(circle);
        var batch = Batch(c);
        var grow = c.CreateVector2KeyFrameAnimation();
        grow.InsertKeyFrame(0f, Vector2.Zero);
        grow.InsertKeyFrame(1f, new Vector2(far * 1.02f, far * 1.02f), Motion.Ease(c));
        grow.Duration = TimeSpan.FromMilliseconds(MotionFx.PageTransition);
        circle.StartAnimation("Radius", grow);
        batch.End();
        Finish(seq, host, box);
        batch.Completed += (_, _) => Done(seq);
    }

    // ───────────── Depth Stack ─────────────
    // Reference: the current page recedes (scale .87, x −12 %, brightness .58) while the next one slides over it
    // from x 110 % with a 1.5° tilt that straightens, shadow −30px 0 65px #0007; d = 820.

    private static void Stack(FrameworkElement host, Action swap, RenderTargetBitmap shot, int seq)
    {
        double w = host.ActualWidth, h = host.ActualHeight;
        var box = Box(host, above: false);
        var pic = Picture(shot, w, h);
        var dim = new Border { Background = new SolidColorBrush(Colors.Black), Opacity = 0 };
        var back = new Grid();
        back.Children.Add(pic);
        back.Children.Add(dim);
        box.Children.Add(back);
        // Shadow on the incoming page's leading edge (a soft dark gradient that travels with it).
        var shade = new Border
        {
            Width = 65, HorizontalAlignment = HorizontalAlignment.Left,
            Background = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 0),
                GradientStops = { new GradientStop { Color = Color.FromArgb(0, 0, 0, 0), Offset = 0 }, new GradientStop { Color = Color.FromArgb(0x77, 0, 0, 0), Offset = 1 } },
            },
        };
        box.Children.Add(shade);
        swap();

        var d = MotionFx.PageTransition;
        var bv = V(back);
        var c = bv.Compositor;
        bv.CenterPoint = new Vector3((float)w / 2, (float)h / 2, 0);
        ElementCompositionPreview.SetIsTranslationEnabled(back, true);
        ElementCompositionPreview.SetIsTranslationEnabled(host, true);
        ElementCompositionPreview.SetIsTranslationEnabled(shade, true);
        var hv = V(host);
        hv.CenterPoint = new Vector3((float)w / 2, (float)h / 2, 0);

        var batch = Batch(c);
        bv.StartAnimation("Scale", Vector(c, Vector3.One, new Vector3(.87f, .87f, 1), d));
        bv.StartAnimation("Translation", Vector(c, Vector3.Zero, new Vector3((float)(-.12 * w), 0, 0), d));
        V(dim).StartAnimation("Opacity", Scalar(c, 0, .42f, d));
        hv.StartAnimation("Translation", Vector(c, new Vector3((float)(1.1 * w), 0, 0), Vector3.Zero, d));
        hv.StartAnimation("RotationAngleInDegrees", Scalar(c, 1.5f, 0, d));
        V(shade).StartAnimation("Translation", Vector(c, new Vector3((float)(1.1 * w) - 65, 0, 0), new Vector3(-65, 0, 0), d));
        batch.End();
        Finish(seq, host, box);
        batch.Completed += (_, _) => Done(seq);
    }

    // ───────────── Continuous Track ─────────────
    // Reference: both pages share one horizontal rail; the current one leaves to −100 % while the next arrives from
    // 100 % (shadow −24px 0 60px #0005), d = 820. The rail follows the dock: going right comes in from the right.

    private static void Track(FrameworkElement host, Action swap, RenderTargetBitmap shot, int direction, int seq)
    {
        double w = host.ActualWidth, h = host.ActualHeight;
        var dir = direction >= 0 ? 1 : -1;
        var box = Box(host, above: false);
        var pic = Picture(shot, w, h);
        box.Children.Add(pic);
        swap();

        var d = MotionFx.PageTransition;
        ElementCompositionPreview.SetIsTranslationEnabled(pic, true);
        ElementCompositionPreview.SetIsTranslationEnabled(host, true);
        var pv = V(pic);
        var c = pv.Compositor;
        var batch = Batch(c);
        pv.StartAnimation("Translation", Vector(c, Vector3.Zero, new Vector3((float)(-dir * w), 0, 0), d));
        V(host).StartAnimation("Translation", Vector(c, new Vector3((float)(dir * w), 0, 0), Vector3.Zero, d));
        batch.End();
        Finish(seq, host, box);
        batch.Completed += (_, _) => Done(seq);
    }

    // ───────────── Mosaic Reveal ─────────────
    // Reference: 7 × 4 tiles (every 4th diagonal pink, the rest #111219) cover the scene in a diagonal wave
    // (opacity 0 → 1, scale .7 → 1 over half·.8, delay (r+c)·half·.2/9, half = d·.46), the page changes, then they
    // clear in the opposite wave (opacity → 0, scale → .75 over d·.44, delay (rows+cols−r−c)·18 ms).

    private static void Mosaic(FrameworkElement host, Action swap, int seq)
    {
        double w = host.ActualWidth, h = host.ActualHeight;
        const int cols = 7, rows = 4;
        var d = MotionFx.PageTransition;
        var half = d * .46;
        var box = Box(host, above: true);
        var tiles = new List<(Border b, int r, int c)>();
        for (var r = 0; r < rows; r++)
            for (var col = 0; col < cols; col++)
            {
                var t = new Border
                {
                    Width = w / cols + 1, Height = h / rows + 1,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(col * w / cols, r * h / rows, 0, 0),
                    Background = new SolidColorBrush((col + r) % 4 == 0 ? Pink : Tile),
                };
                var tv = V(t);
                tv.Opacity = 0;
                tv.CenterPoint = new Vector3((float)(w / cols / 2), (float)(h / rows / 2), 0);
                box.Children.Add(t);
                tiles.Add((t, r, col));
            }
        var c = V(box).Compositor;
        var inBatch = Batch(c);
        foreach (var (t, r, col) in tiles)
        {
            var delay = (r + col) * half * .2 / 9;
            V(t).StartAnimation("Opacity", Scalar(c, 0, 1, half * .8, delay));
            V(t).StartAnimation("Scale", Vector(c, new Vector3(.7f, .7f, 1), Vector3.One, half * .8, delay));
        }
        inBatch.End();
        Finish(seq, host, box);
        inBatch.Completed += (_, _) =>
        {
            if (seq != _seq) return;
            swap();
            var outBatch = Batch(c);
            foreach (var (t, r, col) in tiles)
            {
                var delay = (rows + cols - r - col) * 18;
                V(t).StartAnimation("Opacity", Scalar(c, 1, 0, d * .44, delay));
                V(t).StartAnimation("Scale", Vector(c, Vector3.One, new Vector3(.75f, .75f, 1), d * .44, delay));
            }
            outBatch.End();
            outBatch.Completed += (_, _) => Done(seq);
        };
    }

    // ───────────── Type Takeover ─────────────
    // Reference: the destination's word, huge (weight 950, tracking −.085em, last two letters pink) on #0d0f14,
    // rises over the scene (translateY 102 % → 0, d·.37), the page changes, holds min(180, d·.17) and leaves
    // upward (0 → −102 %, d·.42).

    private static void TypeTakeover(FrameworkElement host, Action swap, string label, int seq)
    {
        double w = host.ActualWidth, h = host.ActualHeight;
        var d = MotionFx.PageTransition;
        var word = label.ToUpperInvariant();
        var cut = Math.Max(1, word.Length - 2);
        var text = new TextBlock
        {
            FontSize = Math.Clamp(w * .1, 35, 133), FontWeight = new Windows.UI.Text.FontWeight { Weight = 900 }, CharacterSpacing = -85,
            Foreground = new SolidColorBrush(Paper), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            TextLineBounds = TextLineBounds.Tight,
        };
        text.Inlines.Add(new Run { Text = word[..cut] });
        if (cut < word.Length) text.Inlines.Add(new Run { Text = word[cut..], Foreground = new SolidColorBrush(Pink) });
        var panel = new Grid { Background = new SolidColorBrush(Ink) };
        panel.Children.Add(text);
        var box = Box(host, above: true);
        box.Children.Add(panel);
        ElementCompositionPreview.SetIsTranslationEnabled(panel, true);
        var pv = V(panel);
        var c = pv.Compositor;
        pv.Properties.InsertVector3("Translation", new Vector3(0, (float)(1.02 * h), 0));
        var up = Batch(c);
        pv.StartAnimation("Translation", Vector(c, new Vector3(0, (float)(1.02 * h), 0), Vector3.Zero, d * .37));
        up.End();
        Finish(seq, host, box);
        up.Completed += (_, _) =>
        {
            if (seq != _seq) return;
            swap();
            var hold = Math.Min(180, d * .17);
            var away = Batch(c);
            pv.StartAnimation("Translation", Vector(c, Vector3.Zero, new Vector3(0, (float)(-1.02 * h), 0), d * .42, hold));
            away.End();
            away.Completed += (_, _) => Done(seq);
        };
    }
}
