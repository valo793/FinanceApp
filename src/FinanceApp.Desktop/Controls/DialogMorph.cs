using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Container transform for designed dialogs: the button that opened a dialog grows into it (position, size,
/// corner radius and fill), the dialog's content fades in late, and a soft light runs once around the border at
/// the end. Closing reverses it back into the button. The button stays hidden while the dialog is open, so it
/// reads as the same object. Composition only (translation + rounded geometric clip): no layout per frame, no
/// scaling of text. Completo only; Reduzido and Desativado keep the existing fade / instant open.
/// </summary>
public static class DialogMorph
{
    public const int OpenMs = 460;
    public const int CloseMs = 300;
    private const int GlowMs = 600;

    private static readonly ConditionalWeakTable<ContentDialog, Button> Sources = new();

    /// <summary>Remembers the button that is opening <paramref name="dialog"/> (the focused one, after its click).</summary>
    public static void Capture(ContentDialog dialog, XamlRoot root)
    {
        try
        {
            // Only a button the user has just pressed (pointer or Enter/Space) counts: a dialog opened from a
            // keyboard shortcut must not grow out of whatever button happened to hold focus. DEBUG builds accept the
            // focused button as is, for the capture tool (UIA focus: then invoke:).
            if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) is not Button b || !Usable(b, root)) return;
            var recent = ReferenceEquals(_lastPressed?.Target, b) && DateTime.UtcNow - _lastPressedAt < TimeSpan.FromSeconds(1.5);
#if DEBUG
            recent = true; // capture tool: UIA focus + invoke, which never presses
#endif
            if (recent)
                Sources.AddOrUpdate(dialog, b);
        }
        catch (Exception) { }
    }

    private static WeakReference<Button>? _lastPressedRef;
    private static DateTime _lastPressedAt;
    private static (Button? Target, int _)? _lastPressed => _lastPressedRef is not null && _lastPressedRef.TryGetTarget(out var t) ? (t, 0) : null;

    /// <summary>Records the button under a pointer press / Enter / Space anywhere in the window (MainWindow hooks it).</summary>
    public static void NotePress(object? originalSource)
    {
        for (var d = originalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
        {
            if (d is Button b) { _lastPressedRef = new WeakReference<Button>(b); _lastPressedAt = DateTime.UtcNow; return; }
        }
    }

    private static bool Usable(Button b, XamlRoot root)
    {
        if (!b.IsLoaded || b.XamlRoot != root || b.ActualWidth < 8 || b.ActualHeight < 8 || b.Visibility != Visibility.Visible) return false;
        var r = Bounds(b);
        return r.Right > 0 && r.Bottom > 0 && r.Left < root.Size.Width && r.Top < root.Size.Height;
    }

    private static Windows.Foundation.Rect Bounds(FrameworkElement e) =>
        e.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));

    private static Border? Card(DependencyObject from)
    {
        for (var p = VisualTreeHelper.GetParent(from); p is not null; p = VisualTreeHelper.GetParent(p))
            if (p is Border { Name: "BackgroundElement" } card) return card;
        return null;
    }

    private static Color FillOf(Button b) => b.Background is SolidColorBrush s ? s.Color : Color.FromArgb(0xFF, 0x25, 0x26, 0x30);

    private sealed class State
    {
        public required Button Source;
        public required Border CardBorder;
        public required Visual Card;
        public required CompositionRoundedRectangleGeometry Shape;
        public required SpriteVisual Tint;
        public required ShapeVisual Glow;
        public required ContainerVisual Layer;
        public bool Closing;
    }

    private static readonly ConditionalWeakTable<ContentDialog, State> States = new();

    /// <summary>
    /// Runs the open morph if a source button was captured for <paramref name="dialog"/>. Returns false when it
    /// cannot (no source, reduced motion, card not measured): the caller then uses its regular entrance.
    /// </summary>
    public static bool TryOpen(ContentDialog dialog, FrameworkElement content)
    {
        if (!Motion.AnimationsEnabled || !Sources.TryGetValue(dialog, out var source)) return false;
        Sources.Remove(dialog);
        if (content.XamlRoot is null || !Usable(source, content.XamlRoot) || Card(content) is not { } cardBorder) return false;
        if (cardBorder.ActualWidth < 40 || cardBorder.ActualHeight < 40) return false;

        var b = Bounds(source);
        var s = Bounds(cardBorder);
        var card = ElementCompositionPreview.GetElementVisual(cardBorder);
        var c = card.Compositor;
        float sw = (float)cardBorder.ActualWidth, sh = (float)cardBorder.ActualHeight;
        var sourceRadius = (float)Math.Min(source.CornerRadius.TopLeft > 0 ? source.CornerRadius.TopLeft : b.Height / 2, b.Height / 2);
        var cardRadius = (float)cardBorder.CornerRadius.TopLeft;

        // Clip: a rounded rectangle centred in the card, growing from the button's size to the card's.
        var shape = c.CreateRoundedRectangleGeometry();
        card.Clip = c.CreateGeometricClip(shape);
        ElementCompositionPreview.SetIsTranslationEnabled(cardBorder, true);

        // Overlay above the card's content: the button's fill (fades out) and the border light (runs at the end).
        var layer = c.CreateContainerVisual();
        layer.Size = new Vector2(sw, sh);
        var tint = c.CreateSpriteVisual();
        tint.Size = new Vector2(sw, sh);
        tint.Brush = c.CreateColorBrush(FillOf(source));
        layer.Children.InsertAtTop(tint);
        var glow = BuildGlow(c, sw, sh, cardRadius);
        layer.Children.InsertAtTop(glow);
        ElementCompositionPreview.SetElementChildVisual(cardBorder, layer);

        // The card's own shadow is not clipped by the morph clip and showed as a full-size ghost: drop it while the
        // card is morphing and give it back once it has settled.
        var savedShadow = cardBorder.Shadow;
        cardBorder.Shadow = null;
        var state = new State { Source = source, CardBorder = cardBorder, Card = card, Shape = shape, Tint = tint, Glow = glow, Layer = layer };
        States.AddOrUpdate(dialog, state);
        dialog.Closing += Dialog_Closing;

        ElementCompositionPreview.GetElementVisual(source).Opacity = 0; // the button "is" the dialog now

        var from = new Morph(b, s, sw, sh, sourceRadius, cardRadius);
        Animate(state, content, from, opening: true, OpenMs, onDone: () => { if (!state.Closing) cardBorder.Shadow = savedShadow; RunGlow(state); });
        return true;
    }

    private readonly record struct Morph(Windows.Foundation.Rect Button, Windows.Foundation.Rect Card, float W, float H, float ButtonRadius, float CardRadius)
    {
        public Vector3 StartTranslation => new(
            (float)(Button.X + Button.Width / 2 - (Card.X + Card.Width / 2)),
            (float)(Button.Y + Button.Height / 2 - (Card.Y + Card.Height / 2)), 0);
        public Vector2 StartSize => new((float)Button.Width, (float)Button.Height);
        public Vector2 StartOffset => new((W - (float)Button.Width) / 2, (H - (float)Button.Height) / 2);
    }

    private static void Animate(State st, FrameworkElement content, Morph m, bool opening, int ms, Action? onDone)
    {
        var c = st.Card.Compositor;
        // Container transform: an in-out curve, so the first frames stay near the button (the template is still
        // fading the dialog in) and the card settles softly; fades keep the reference ease.
        var ease = Motion.Ease(c);
        var travel = c.CreateCubicBezierEasingFunction(new Vector2(.6f, 0), new Vector2(.2f, 1));
        var dur = TimeSpan.FromMilliseconds(ms);

        Vector2KeyFrameAnimation V2(Vector2 a, Vector2 b)
        {
            var k = c.CreateVector2KeyFrameAnimation();
            k.InsertKeyFrame(0f, opening ? a : b);
            k.InsertKeyFrame(1f, opening ? b : a, travel);
            k.Duration = dur;
            return k;
        }

        ScalarKeyFrameAnimation Fade(float from, float to, float t0, float t1)
        {
            var k = c.CreateScalarKeyFrameAnimation();
            k.InsertKeyFrame(0f, from);
            k.InsertKeyFrame(t0, from);
            k.InsertKeyFrame(t1, to, ease);
            k.InsertKeyFrame(1f, to);
            k.Duration = dur;
            return k;
        }

        var full = new Vector2(m.W, m.H);
        var move = c.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(0f, opening ? m.StartTranslation : Vector3.Zero);
        move.InsertKeyFrame(1f, opening ? Vector3.Zero : m.StartTranslation, travel);
        move.Duration = dur;

        var batch = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        st.Card.StartAnimation("Translation", move);
        st.Shape.StartAnimation("Size", V2(m.StartSize, full));
        st.Shape.StartAnimation("Offset", V2(m.StartOffset, Vector2.Zero));
        st.Shape.StartAnimation("CornerRadius", V2(new Vector2(m.ButtonRadius), new Vector2(m.CardRadius)));
        var contentVisual = ElementCompositionPreview.GetElementVisual(content);
        if (opening)
        {
            // Button fill gives way between 15 % and 60 %; the content arrives from 35 % to 90 %.
            st.Tint.StartAnimation("Opacity", Fade(1, 0, .15f, .6f));
            contentVisual.StartAnimation("Opacity", Fade(0, 1, .35f, .9f));
        }
        else
        {
            contentVisual.StartAnimation("Opacity", Fade(1, 0, 0, .35f));
            st.Tint.StartAnimation("Opacity", Fade(0, 1, .2f, .7f));
        }
        batch.End();
        batch.Completed += (_, _) => onDone?.Invoke();
    }

    // ───── border light ─────

    private static ShapeVisual BuildGlow(Compositor c, float w, float h, float radius)
    {
        var rect = c.CreateRoundedRectangleGeometry();
        rect.Size = new Vector2(w - 1.5f, h - 1.5f);
        rect.Offset = new Vector2(.75f, .75f);
        rect.CornerRadius = new Vector2(Math.Max(0, radius - .75f));
        rect.TrimStart = 0;
        rect.TrimEnd = .2f;
        var stroke = c.CreateLinearGradientBrush();
        stroke.MappingMode = CompositionMappingMode.Relative;
        stroke.StartPoint = new Vector2(0, 0);
        stroke.EndPoint = new Vector2(1, 1);
        stroke.ColorStops.Add(c.CreateColorGradientStop(0f, Color.FromArgb(0xFF, 0xFF, 0xB8, 0xD8)));
        stroke.ColorStops.Add(c.CreateColorGradientStop(.5f, Color.FromArgb(0xFF, 0xF3, 0x4F, 0x99)));
        stroke.ColorStops.Add(c.CreateColorGradientStop(1f, Color.FromArgb(0xFF, 0xFF, 0xD9, 0xEA)));
        var sprite = c.CreateSpriteShape(rect);
        sprite.StrokeBrush = stroke;
        sprite.StrokeThickness = 1.5f;
        sprite.StrokeStartCap = CompositionStrokeCap.Round;
        sprite.StrokeEndCap = CompositionStrokeCap.Round;
        var visual = c.CreateShapeVisual();
        visual.Size = new Vector2(w, h);
        visual.Shapes.Add(sprite);
        visual.Opacity = 0;
        visual.Comment = "glow";
        return visual;
    }

    private static void RunGlow(State st)
    {
        if (st.Closing || st.Glow.Shapes.Count == 0 || st.Glow.Shapes[0] is not CompositionSpriteShape { Geometry: CompositionRoundedRectangleGeometry g }) return;
        var c = st.Glow.Compositor;
        var dur = TimeSpan.FromMilliseconds(GlowMs);
        var travel = c.CreateScalarKeyFrameAnimation();
        travel.InsertKeyFrame(0f, 0f);
        travel.InsertKeyFrame(1f, 1f, c.CreateCubicBezierEasingFunction(new Vector2(.45f, 0), new Vector2(.55f, 1)));
        travel.Duration = dur;
        var shine = c.CreateScalarKeyFrameAnimation();
        shine.InsertKeyFrame(0f, 0f);
        shine.InsertKeyFrame(.2f, .55f);
        shine.InsertKeyFrame(.7f, .45f);
        shine.InsertKeyFrame(1f, 0f);
        shine.Duration = dur;
        g.StartAnimation("TrimOffset", travel);
        st.Glow.StartAnimation("Opacity", shine);
    }

    // ───── close ─────

    private static void Dialog_Closing(ContentDialog dialog, ContentDialogClosingEventArgs args)
    {
        dialog.Closing -= Dialog_Closing;
        if (!States.TryGetValue(dialog, out var st)) return;
        States.Remove(dialog);
        st.Closing = true;
        var content = dialog.Content as FrameworkElement;
        var root = st.CardBorder.XamlRoot;
        var sourceVisual = ElementCompositionPreview.GetElementVisual(st.Source);

        void Restore()
        {
            try
            {
                sourceVisual.Opacity = 1;
                ElementCompositionPreview.SetElementChildVisual(st.CardBorder, null);
                st.Card.Clip = null;
                st.Card.Properties.InsertVector3("Translation", Vector3.Zero);
            }
            catch (Exception) { }
        }

        if (!Motion.AnimationsEnabled || content is null || root is null || !Usable(st.Source, root))
        {
            sourceVisual.Opacity = 1;
            return; // regular close; the button simply comes back
        }

        var deferral = args.GetDeferral();
        st.CardBorder.Shadow = null;
        var m = new Morph(Bounds(st.Source), Bounds(st.CardBorder), (float)st.CardBorder.ActualWidth, (float)st.CardBorder.ActualHeight,
            (float)Math.Min(st.Source.CornerRadius.TopLeft > 0 ? st.Source.CornerRadius.TopLeft : st.Source.ActualHeight / 2, st.Source.ActualHeight / 2),
            (float)st.CardBorder.CornerRadius.TopLeft);
        // The card ends exactly on the button: hand back to the real button and close without the template fade.
        Animate(st, content, m, opening: false, CloseMs, onDone: () =>
        {
            sourceVisual.Opacity = 1;
            st.Card.Opacity = 0;
            dialog.Closed += Reset;
            deferral.Complete();
        });

        void Reset(ContentDialog d, ContentDialogClosedEventArgs _)
        {
            d.Closed -= Reset;
            Restore();
            st.Card.Opacity = 1; // a dialog instance shown again starts clean
        }
    }
}
