using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Stroke icon drawn from vector geometry on a 24×24 grid. Reproduces the line icon set shown in
/// docs/design/figma/Sistema de componentes.png (no SVG export was supplied, so the paths are redrawn).
/// The stroke follows the inherited Foreground, so icons pick up hover / selected colours from their host.
/// </summary>
public sealed partial class LineIcon : UserControl
{
    private static readonly Dictionary<string, string> Paths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["home"] = "M3.5,10.6 L12,3.6 L20.5,10.6 L20.5,20.4 L14.6,20.4 L14.6,14.2 L9.4,14.2 L9.4,20.4 L3.5,20.4 Z",
        ["transfer"] = "M4,8 L19.5,8 M15.5,4 L19.5,8 L15.5,12 M20,16 L4.5,16 M8.5,12 L4.5,16 L8.5,20",
        ["card"] = "M5,5.5 L19,5.5 A2,2 0 0 1 21,7.5 L21,16.5 A2,2 0 0 1 19,18.5 L5,18.5 A2,2 0 0 1 3,16.5 L3,7.5 A2,2 0 0 1 5,5.5 Z M3,10 L21,10 M14.5,14.6 L18,14.6",
        ["recurring"] = "M19.6,9.4 A8,8 0 1 0 20,13.2 M20.3,4.2 L20.3,9.6 L14.9,9.6 M12,8 L12,12.6 L14.8,14.2",
        ["trend"] = "M3,20.5 L21,20.5 M3.8,16.5 L9,11.3 L12.2,14 L19.6,6.6 M14.6,6.2 L19.9,6.2 L19.9,11.5",
        ["chart"] = "M3,20.5 L21,20.5 M6.5,16.5 L6.5,11.5 M12,16.5 L12,4.5 M17.5,16.5 L17.5,8.5",
        ["compare"] = "M3.5,17 C8,17 9,6.5 20.5,6.5 M3.5,12.5 C9,12.5 12,17.5 20.5,17.5",
        ["target"] = "M12,3.5 A8.5,8.5 0 1 1 11.99,3.5 Z M12,8 A4,4 0 1 1 11.99,8 Z M12,12 L12.01,12",
        ["settings"] = "M12,8 A4,4 0 1 1 11.99,8 Z M12,1.8 L12,4.2 M12,19.8 L12,22.2 M1.8,12 L4.2,12 M19.8,12 L22.2,12 M4.8,4.8 L6.5,6.5 M17.5,17.5 L19.2,19.2 M4.8,19.2 L6.5,17.5 M17.5,6.5 L19.2,4.8",
        ["search"] = "M10.5,3.8 A6.7,6.7 0 1 1 10.49,3.8 Z M15.4,15.4 L20.6,20.6",
        ["user"] = "M12,3.6 A4.2,4.2 0 1 1 11.99,3.6 Z M4.4,20.8 C4.9,16.6 8,14.4 12,14.4 C16,14.4 19.1,16.6 19.6,20.8",
        ["plus"] = "M12,4 L12,20 M4,12 L20,12",
        ["close"] = "M5.5,5.5 L18.5,18.5 M18.5,5.5 L5.5,18.5",
        ["arrow-right"] = "M4,12 L20,12 M14,6 L20,12 L14,18",
        ["chevron-down"] = "M6,9 L12,15 L18,9",
        ["chevron-left"] = "M15,6 L9,12 L15,18",
        ["chevron-right"] = "M9,6 L15,12 L9,18",
        ["check"] = "M5,12.5 L10,17.5 L19,7",
        ["shield"] = "M12,3 L19.5,6 L19.5,11.5 C19.5,16 16.5,19.4 12,21 C7.5,19.4 4.5,16 4.5,11.5 L4.5,6 Z",
        ["food"] = "M5,3 L5,8.8 C5,10.6 6.3,11.8 8,11.8 C9.7,11.8 11,10.6 11,8.8 L11,3 M8,3 L8,21 M18,21 L18,3 C15.8,3.6 14.6,6.2 14.6,9.6 C14.6,12.1 15.9,13.2 18,13.2",
        ["star"] = "M12,3.4 L14.6,8.9 L20.6,9.6 L16.1,13.7 L17.3,19.6 L12,16.6 L6.7,19.6 L7.9,13.7 L3.4,9.6 L9.4,8.9 Z",
        ["eye"] = "M2.4,12 C4.9,7.1 8.3,5 12,5 C15.7,5 19.1,7.1 21.6,12 C19.1,16.9 15.7,19 12,19 C8.3,19 4.9,16.9 2.4,12 Z M12,9 A3,3 0 1 1 11.99,9 Z",
        ["calendar"] = "M6,5 L18,5 A1.5,1.5 0 0 1 19.5,6.5 L19.5,19 A1.5,1.5 0 0 1 18,20.5 L6,20.5 A1.5,1.5 0 0 1 4.5,19 L4.5,6.5 A1.5,1.5 0 0 1 6,5 Z M4.5,9.8 L19.5,9.8 M8.5,2.8 L8.5,7 M15.5,2.8 L15.5,7",
        ["edit"] = "M4,20 L5,15.5 L15.9,4.6 A1.7,1.7 0 0 1 18.3,4.6 L19.4,5.7 A1.7,1.7 0 0 1 19.4,8.1 L8.5,19 Z M14,6.5 L17.5,10",
        ["trash"] = "M4,6.5 L20,6.5 M9,6.5 L9,3.8 L15,3.8 L15,6.5 M6,6.5 L7,20.2 L17,20.2 L18,6.5 M10,10.2 L10,16.6 M14,10.2 L14,16.6",
        ["upload"] = "M12,15 L12,4 M7.5,8.5 L12,4 L16.5,8.5 M4,14 L4,20 L20,20 L20,14",
        ["logout"] = "M14,4 L19,4 L19,20 L14,20 M10,8 L6,12 L10,16 M6,12 L15,12",
        ["more"] = "M5,12 L5.01,12 M12,12 L12.01,12 M19,12 L19.01,12",
        ["filter"] = "M4,6 L20,6 M7,12 L17,12 M10,18 L14,18",
        ["refresh"] = "M19.5,8 A8,8 0 1 0 20,13 M20,3.8 L20,8.4 L15.4,8.4",
        ["keyboard"] = "M4,6.5 L20,6.5 A1.5,1.5 0 0 1 21.5,8 L21.5,16 A1.5,1.5 0 0 1 20,17.5 L4,17.5 A1.5,1.5 0 0 1 2.5,16 L2.5,8 A1.5,1.5 0 0 1 4,6.5 Z M6.5,10.5 L6.51,10.5 M10,10.5 L10.01,10.5 M13.5,10.5 L13.51,10.5 M17,10.5 L17.01,10.5 M8,14 L16,14",
        ["undo"] = "M8.5,5.5 L4,10 L8.5,14.5 M4,10 L14,10 A5.25,5.25 0 0 1 14,20.5 L10,20.5",
        ["redo"] = "M15.5,5.5 L20,10 L15.5,14.5 M20,10 L10,10 A5.25,5.25 0 0 0 10,20.5 L14,20.5",
        ["grid"] = "M4,4 L20,4 L20,20 L4,20 Z M4,12 L20,12 M12,4 L12,20",
        ["copy"] = "M8.5,8.5 L19.5,8.5 L19.5,20 L8.5,20 Z M4.5,16 L4.5,4 L15.5,4",
        ["eye-off"] = "M2.4,12 C4.9,7.1 8.3,5 12,5 C15.7,5 19.1,7.1 21.6,12 C19.1,16.9 15.7,19 12,19 C8.3,19 4.9,16.9 2.4,12 Z M4,4 L20,20",
        ["layers"] = "M12,3.5 L21,8.5 L12,13.5 L3,8.5 Z M3,12.5 L12,17.5 L21,12.5 M3,16.5 L12,21.5 L21,16.5",
        ["align"] = "M4,3 L4,21 M7.5,6.5 L17,6.5 L17,10.5 L7.5,10.5 Z M7.5,13.5 L20,13.5 L20,17.5 L7.5,17.5 Z",
        ["distribute"] = "M3,4 L3,20 M21,4 L21,20 M7,8 L10,8 L10,16 L7,16 Z M14,8 L17,8 L17,16 L14,16 Z",
        ["save"] = "M5,4 L16,4 L20,8 L20,20 L4,20 L4,5 Z M8,4 L8,9 L15,9 L15,4 M7.5,20 L7.5,14 L16.5,14 L16.5,20",
        ["download"] = "M12,4 L12,15 M7.5,10.5 L12,15 L16.5,10.5 M4,14 L4,20 L20,20 L20,14",
        ["sliders"] = "M4,7 L20,7 M4,17 L20,17 M9,4.5 L9,9.5 M15,14.5 L15,19.5",
        ["brush"] = "M14.5,4.5 L19.5,9.5 L11,18 L6,13 Z M6,13 C3.5,15 4,18.5 3.5,20.5 C5.5,20 9,20.5 11,18",
        ["palette"] = "M12,3.5 C7.3,3.5 3.5,7.3 3.5,12 C3.5,16.7 7.3,20.5 12,20.5 C13.2,20.5 13.7,19.6 13.2,18.7 C12.6,17.6 13.3,16.5 14.5,16.5 L16.5,16.5 C18.7,16.5 20.5,14.7 20.5,12.5 C20.5,7.5 16.7,3.5 12,3.5 Z M8,11 L8.01,11 M11,7.5 L11.01,7.5 M15.5,8.5 L15.51,8.5",
    };

    private readonly Microsoft.UI.Xaml.Shapes.Path _path;

    public LineIcon()
    {
        IsTabStop = false;
        IsHitTestVisible = false;
        Width = 22;
        Height = 22;
        _path = new Microsoft.UI.Xaml.Shapes.Path
        {
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(_path);
        Content = new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
        RegisterPropertyChangedCallback(ForegroundProperty, (_, _) => _path.Stroke = Foreground);
        Loaded += (_, _) => _path.Stroke = Foreground;
    }

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(LineIcon), new PropertyMetadata(null, OnKindChanged));

    public string? Kind
    {
        get => (string?)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(LineIcon), new PropertyMetadata(1.6, (d, e) => ((LineIcon)d)._path.StrokeThickness = (double)e.NewValue));

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public static bool IsKnown(string? kind) => kind is not null && Paths.ContainsKey(kind);

    public static IReadOnlyCollection<string> Kinds => Paths.Keys;

    private static void OnKindChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var icon = (LineIcon)d;
        var key = e.NewValue as string;
        if (key is null || !Paths.TryGetValue(key, out var data))
        {
            icon._path.Data = null;
            return;
        }

        icon._path.Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), data);
    }
}
