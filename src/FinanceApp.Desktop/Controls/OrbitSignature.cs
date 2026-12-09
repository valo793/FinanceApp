using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Composition;
using System.Numerics;
using Windows.UI.ViewManagement;
using Windows.UI;

namespace FinanceApp.Desktop.Controls;

/// <summary>Decorative signature; never represents a financial metric.</summary>
public sealed class OrbitSignature : UserControl
{
    private readonly Grid _art = new();
    private readonly UISettings _settings = new();
    private Window? _window;
    public OrbitSignature()
    {
        IsHitTestVisible = false;
        _art.Children.Add(new Ellipse { Width=160, Height=160, Stroke=new SolidColorBrush(ResourceColor("AccentCyan", Color.FromArgb(255,243,79,153))), StrokeThickness=20 });
        _art.Children.Add(new Ellipse { Width=65, Height=65, Margin=new Thickness(100,70,0,0), Stroke=new SolidColorBrush(ResourceColor("BorderMuted", Color.FromArgb(100,85,80,90))), StrokeThickness=1 });
        Content=_art;
        Loaded += (_,_) => { _window=App.MainWindow; if (_window is not null) _window.Activated += Activation; _settings.AnimationsEnabledChanged += SettingsChanged; Start(); };
        Unloaded += (_,_) => { if (_window is not null) _window.Activated -= Activation; _settings.AnimationsEnabledChanged -= SettingsChanged; Stop(); _window=null; };
    }
    private static Color ResourceColor(string key, Color fallback)
        => Application.Current.Resources.TryGetValue(key, out var value) && value is Color color ? color : fallback;
    private void SettingsChanged(UISettings sender, object args) => DispatcherQueue.TryEnqueue(() => { Stop(); Start(); });
    private void Activation(object sender, WindowActivatedEventArgs args) { Stop(); if(args.WindowActivationState != WindowActivationState.Deactivated) Start(); }
    private void Stop() { var visual=ElementCompositionPreview.GetElementVisual(_art); visual.StopAnimation("RotationAngleInDegrees"); }
    private void Start()
    {
        if (!IsLoaded || !_settings.AnimationsEnabled) return;
        var visual=ElementCompositionPreview.GetElementVisual(_art);
        visual.CenterPoint=new Vector3((float)ActualWidth/2,(float)ActualHeight/2,0);
        var animation=visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0,-12); animation.InsertKeyFrame(1,12);
        animation.Duration=TimeSpan.FromSeconds(18); animation.IterationBehavior=AnimationIterationBehavior.Forever;
        animation.Direction=AnimationDirection.Alternate;
        visual.StartAnimation("RotationAngleInDegrees",animation);
    }
}
