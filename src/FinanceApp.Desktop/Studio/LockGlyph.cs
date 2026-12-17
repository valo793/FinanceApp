using FinanceApp.Desktop.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FinanceApp.Desktop.Studio;

/// <summary>Padlock in the line icon style. Opening lifts and swings the shackle; closing drops it back.</summary>
internal sealed partial class LockGlyph : UserControl
{
    private readonly Path _body = Stroke("M6,11 L18,11 A1.5,1.5 0 0 1 19.5,12.5 L19.5,19 A1.5,1.5 0 0 1 18,20.5 L6,20.5 A1.5,1.5 0 0 1 4.5,19 L4.5,12.5 A1.5,1.5 0 0 1 6,11 Z M12,14.6 L12,16.9");
    private readonly Path _shackle = Stroke("M8,11 L8,7.6 A4,4 0 0 1 16,7.6 L16,11");
    private readonly TranslateTransform _lift = new();
    private readonly RotateTransform _swing = new() { CenterX = 16, CenterY = 11 };

    public LockGlyph()
    {
        IsHitTestVisible = false;
        IsTabStop = false;
        Width = Height = 18;
        _shackle.RenderTransform = new TransformGroup { Children = { _swing, _lift } };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(_shackle);
        canvas.Children.Add(_body);
        Content = new Viewbox { Child = canvas };
        RegisterPropertyChangedCallback(ForegroundProperty, (_, _) => _body.Stroke = _shackle.Stroke = Foreground);
        Loaded += (_, _) => _body.Stroke = _shackle.Stroke = Foreground;
    }

    public bool IsOpen { get; private set; }

    public void Set(bool open, bool animate)
    {
        IsOpen = open;
        double lift = open ? -2.6 : 0, swing = open ? -22 : 0;
        if (!animate || !Motion.AnimationsEnabled)
        {
            _lift.Y = lift;
            _swing.Angle = swing;
            return;
        }
        var story = new Storyboard();
        var up = Motion.EasedTo(lift, MotionTokens.Short);
        Storyboard.SetTarget(up, _lift);
        Storyboard.SetTargetProperty(up, "Y");
        var turn = Motion.EasedTo(swing, MotionTokens.Short + 80);
        turn.BeginTime = TimeSpan.FromMilliseconds(open ? 90 : 0);
        Storyboard.SetTarget(turn, _swing);
        Storyboard.SetTargetProperty(turn, "Angle");
        story.Children.Add(up);
        story.Children.Add(turn);
        story.Begin();
    }

    private static Path Stroke(string data) => new()
    {
        StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), data)
    };
}
