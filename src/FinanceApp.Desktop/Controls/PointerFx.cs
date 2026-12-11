using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Pointer-driven surface effects from the hover lab of compose_system_microanimations_v09.html:
/// <list type="bullet">
/// <item><b>Cursor Spotlight</b> — <c>radial-gradient(170px circle at var(--mx) var(--my), #f34f9957, transparent 80%)</c>
/// on a layer under the content, opacity 0 → 1 in .3 s on enter; the centre follows the pointer.</item>
/// <item><b>Perspective Tilt</b> — <c>perspective(900px) rotateX((.5 − y)·10deg) rotateY((x − .5)·14deg)</c>,
/// eased over .4 s on cubic-bezier(.2,.8,.2,1); back to flat on leave.</item>
/// </list>
/// The tilt is a composition <c>TransformMatrix</c> built by an ExpressionAnimation from two animated angles, so
/// the layout box (and the hitbox) never changes. Completo only; Reduzido and Desativado leave the card still.
/// Positions can also be fed by the DEBUG motion probe (<see cref="Simulate"/>), never by synthetic input.
/// </summary>
public sealed class PointerFx
{
    private static readonly List<WeakReference<PointerFx>> Registry = [];

    private readonly FrameworkElement _target;
    private readonly FrameworkElement? _spotHost;
    private readonly bool _tilt;
    private readonly float _radius;
    private SpriteVisual? _sprite;
    private CompositionRadialGradientBrush? _brush;
    private CompositionRoundedRectangleGeometry? _clipGeometry;
    private CompositionPropertySet? _props;
    private bool _inside;
    private DispatcherQueueTimer? _simTimer;

    private PointerFx(FrameworkElement target, FrameworkElement? spotHost, bool tilt, float radius)
    {
        _target = target; _spotHost = spotHost; _tilt = tilt; _radius = radius;
        target.PointerEntered += (_, e) => { if (IsMouseLike(e)) Enter(e.GetCurrentPoint(target).Position); };
        target.PointerMoved += (_, e) => { if (_inside) Move(e.GetCurrentPoint(target).Position); else if (IsMouseLike(e)) Enter(e.GetCurrentPoint(target).Position); };
        target.PointerExited += (_, _) => Leave();
        target.PointerCanceled += (_, _) => Leave();
        target.PointerCaptureLost += (_, _) => Leave();
        target.SizeChanged += (_, _) => Resize();
        target.Unloaded += (_, _) => { _simTimer?.Stop(); Reset(); };
        Registry.Add(new WeakReference<PointerFx>(this));
    }

    /// <summary>Attaches the spotlight (drawn into <paramref name="spotHost"/>) and/or the tilt to <paramref name="target"/>.</summary>
    public static PointerFx Attach(FrameworkElement target, FrameworkElement? spotHost, bool tilt, float cornerRadius) =>
        new(target, spotHost, tilt, cornerRadius);

    private static bool IsMouseLike(PointerRoutedEventArgs e) =>
        e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch;

    private void EnsureVisuals()
    {
        if (_props is not null) return;
        var v = ElementCompositionPreview.GetElementVisual(_target);
        var c = v.Compositor;
        _props = c.CreatePropertySet();
        _props.InsertScalar("rx", 0f);
        _props.InsertScalar("ry", 0f);
        _props.InsertScalar("cx", (float)_target.ActualWidth / 2);
        _props.InsertScalar("cy", (float)_target.ActualHeight / 2);

        if (_spotHost is not null)
        {
            _brush = c.CreateRadialGradientBrush();
            _brush.MappingMode = CompositionMappingMode.Absolute;
            _brush.EllipseRadius = new Vector2(170, 170);
            _brush.ColorStops.Add(c.CreateColorGradientStop(0f, Color.FromArgb(0x57, 0xF3, 0x4F, 0x99)));
            _brush.ColorStops.Add(c.CreateColorGradientStop(.8f, Color.FromArgb(0x00, 0xF3, 0x4F, 0x99)));
            _sprite = c.CreateSpriteVisual();
            _sprite.Brush = _brush;
            _sprite.Opacity = 0f;
            _clipGeometry = c.CreateRoundedRectangleGeometry();
            _clipGeometry.CornerRadius = new Vector2(_radius);
            _sprite.Clip = c.CreateGeometricClip(_clipGeometry);
            ElementCompositionPreview.SetElementChildVisual(_spotHost, _sprite);
        }
        if (_tilt)
        {
            var persp = Matrix4x4.Identity;
            persp.M34 = -1f / 900f;
            var e = c.CreateExpressionAnimation(
                "Matrix4x4.CreateFromTranslation(Vector3(-p.cx, -p.cy, 0)) * Matrix4x4.CreateFromAxisAngle(Vector3(1, 0, 0), p.rx) * " +
                "Matrix4x4.CreateFromAxisAngle(Vector3(0, 1, 0), p.ry) * persp * Matrix4x4.CreateFromTranslation(Vector3(p.cx, p.cy, 0))");
            e.SetReferenceParameter("p", _props);
            e.SetMatrix4x4Parameter("persp", persp);
            v.StartAnimation("TransformMatrix", e);
        }
        Resize();
    }

    private void Resize()
    {
        if (_props is null) return;
        _props.InsertScalar("cx", (float)_target.ActualWidth / 2);
        _props.InsertScalar("cy", (float)_target.ActualHeight / 2);
        if (_sprite is not null && _spotHost is not null && _clipGeometry is not null)
        {
            var s = new Vector2((float)_spotHost.ActualWidth, (float)_spotHost.ActualHeight);
            _sprite.Size = s;
            _clipGeometry.Size = s;
        }
    }

    private void Enter(Point p)
    {
        if (!Motion.AnimationsEnabled) return;
        EnsureVisuals();
        _inside = true;
        Resize();
        if (_sprite is not null) Animate(_sprite, "Opacity", 1f, 300);
        Move(p);
    }

    private void Move(Point p)
    {
        if (!_inside || _props is null) return;
        var w = Math.Max(1, _target.ActualWidth); var h = Math.Max(1, _target.ActualHeight);
        var x = Math.Clamp(p.X / w, 0, 1); var y = Math.Clamp(p.Y / h, 0, 1);
        if (_brush is not null && _spotHost is not null)
        {
            var local = _target == _spotHost ? p : _target.TransformToVisual(_spotHost).TransformPoint(p);
            _brush.EllipseCenter = new Vector2((float)local.X, (float)local.Y);
        }
        if (_tilt)
        {
            Animate(_props, "rx", (float)((.5 - y) * 10 * Math.PI / 180), 400);
            Animate(_props, "ry", (float)((x - .5) * 14 * Math.PI / 180), 400);
        }
    }

    private void Leave()
    {
        if (!_inside) return;
        _inside = false;
        if (_sprite is not null) Animate(_sprite, "Opacity", 0f, 300);
        if (_props is not null && _tilt) { Animate(_props, "rx", 0f, 400); Animate(_props, "ry", 0f, 400); }
    }

    private void Reset()
    {
        _inside = false;
        if (_sprite is not null) { _sprite.StopAnimation("Opacity"); _sprite.Opacity = 0f; }
        if (_props is not null) { _props.StopAnimation("rx"); _props.StopAnimation("ry"); _props.InsertScalar("rx", 0f); _props.InsertScalar("ry", 0f); }
    }

    private static void Animate(CompositionObject o, string property, float to, int ms)
    {
        var c = o.Compositor;
        var a = c.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(1f, to, c.CreateCubicBezierEasingFunction(new Vector2(.2f, .8f), new Vector2(.2f, 1f)));
        a.Duration = TimeSpan.FromMilliseconds(ms);
        o.StartAnimation(property, a);
    }

    // ───────────── DEBUG probe support: simulated pointer positions, no OS input ─────────────

    internal static PointerFx? Find(string name)
    {
        foreach (var w in Registry)
            if (w.TryGetTarget(out var fx) && fx._target.XamlRoot is not null &&
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(fx._target) == name)
                return fx;
        return null;
    }

    internal static PointerFx? First()
    {
        foreach (var w in Registry)
            if (w.TryGetTarget(out var fx) && fx._target.XamlRoot is not null && fx._target.ActualWidth > 0) return fx;
        return null;
    }

    /// <summary>Moves a simulated pointer from (x0, y0) to (x1, y1) (fractions of the card) over <paramref name="ms"/>, then leaves after <paramref name="holdMs"/> (negative: stays).</summary>
    internal void Simulate(double x0, double y0, double x1, double y1, int ms, int holdMs)
    {
        _simTimer?.Stop();
        var w = _target.ActualWidth; var h = _target.ActualHeight;
        Enter(new Point(x0 * w, y0 * h));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = _target.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) =>
        {
            var t = Math.Min(1, clock.ElapsedMilliseconds / (double)ms);
            Move(new Point((x0 + (x1 - x0) * t) * w, (y0 + (y1 - y0) * t) * h));
            if (t >= 1 && (holdMs < 0 || clock.ElapsedMilliseconds >= ms + holdMs))
            {
                timer.Stop();
                if (holdMs >= 0) Leave();
            }
        };
        _simTimer = timer;
        timer.Start();
    }

    internal void SimulateLeave() { _simTimer?.Stop(); Leave(); }
}
