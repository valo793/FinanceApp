using System;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// The fan of thin wave lines used as artwork on the Saldo card and the Login paper card
/// (Figma 01 Login, 03 Visão geral). No SVG export was provided, so the curves are
/// generated: N cubic waves that converge on the left and open on the right, plus one
/// accent line in pink. Geometry is rebuilt on resize so it never stretches or clips.
/// </summary>
public sealed class WaveLines : Grid
{
    public static readonly DependencyProperty LineCountProperty = DependencyProperty.Register(
        nameof(LineCount), typeof(int), typeof(WaveLines), new PropertyMetadata(14, (d, _) => ((WaveLines)d).Rebuild()));

    public static readonly DependencyProperty LineColorProperty = DependencyProperty.Register(
        nameof(LineColor), typeof(Color), typeof(WaveLines), new PropertyMetadata(Color.FromArgb(0x55, 0xB1, 0xAB, 0xB8), (d, _) => ((WaveLines)d).Rebuild()));

    public static readonly DependencyProperty AccentColorProperty = DependencyProperty.Register(
        nameof(AccentColor), typeof(Color), typeof(WaveLines), new PropertyMetadata(Color.FromArgb(0xB0, 0xC9, 0x7A, 0xA6), (d, _) => ((WaveLines)d).Rebuild()));

    /// <summary>0 = fan opening to the right (Saldo card); 1 = vertical ribbon (Login art).</summary>
    public static readonly DependencyProperty AmplitudeProperty = DependencyProperty.Register(
        nameof(Amplitude), typeof(double), typeof(WaveLines), new PropertyMetadata(0.42, (d, _) => ((WaveLines)d).Rebuild()));

    private readonly Path _lines = new() { StrokeThickness = 1 };
    private readonly Path _accent = new() { StrokeThickness = 1.4 };

    public WaveLines()
    {
        IsHitTestVisible = false;
        Children.Add(_lines);
        Children.Add(_accent);
        SizeChanged += (_, _) => Rebuild();
    }

    public int LineCount { get => (int)GetValue(LineCountProperty); set => SetValue(LineCountProperty, value); }
    public Color LineColor { get => (Color)GetValue(LineColorProperty); set => SetValue(LineColorProperty, value); }
    public Color AccentColor { get => (Color)GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }
    public double Amplitude { get => (double)GetValue(AmplitudeProperty); set => SetValue(AmplitudeProperty, value); }

    private void Rebuild()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 4 || h < 4) return;

        var group = new GeometryGroup();
        int n = Math.Max(2, LineCount);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)(n - 1);
            group.Children.Add(Wave(w, h, t));
        }
        _lines.Data = group;
        _lines.Stroke = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5),
            GradientStops =
            {
                new GradientStop { Color = WithAlpha(LineColor, 0.35), Offset = 0 },
                new GradientStop { Color = LineColor, Offset = 0.55 },
                new GradientStop { Color = WithAlpha(LineColor, 0.55), Offset = 1 }
            }
        };

        _accent.Data = Wave(w, h, 0.97, accent: true);
        _accent.Stroke = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5),
            GradientStops =
            {
                new GradientStop { Color = WithAlpha(AccentColor, 0.0), Offset = 0.12 },
                new GradientStop { Color = AccentColor, Offset = 0.45 },
                new GradientStop { Color = WithAlpha(AccentColor, 0.0), Offset = 0.85 }
            }
        };
    }

    // One line of the fan. Lines share the start on the lower left, rise through a swell in
    // the middle and settle into evenly spaced strands on the right, like the Figma artwork.
    private PathGeometry Wave(double w, double h, double t, bool accent = false)
    {
        double amp = Amplitude;
        double spreadLeft = h * 0.30 * (1 - t);
        double startY = h * 0.80 + spreadLeft * 0.6;
        double endY = h * (0.25 + 0.70 * t);
        double swell = h * amp * (0.55 + 0.45 * Math.Sin(t * Math.PI));

        var figure = new PathFigure { StartPoint = new Point(0, startY), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new BezierSegment
        {
            Point1 = new Point(w * 0.22, startY - (accent ? 0 : h * 0.05 * t)),
            Point2 = new Point(w * 0.42, h * 0.95 - swell),
            Point3 = new Point(w * 0.66, h * (0.18 + 0.55 * t))
        });
        figure.Segments.Add(new BezierSegment
        {
            Point1 = new Point(w * 0.80, h * (0.08 + 0.55 * t)),
            Point2 = new Point(w * 0.92, endY - h * 0.06),
            Point3 = new Point(w, endY)
        });
        var g = new PathGeometry();
        g.Figures.Add(figure);
        return g;
    }

    private static Color WithAlpha(Color c, double factor) => Color.FromArgb((byte)(c.A * factor), c.R, c.G, c.B);
}
