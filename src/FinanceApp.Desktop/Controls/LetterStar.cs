using System.Diagnostics;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FinanceApp.Desktop.Controls;

/// <summary>The AI Lab star in letters. It turns only while its owner says so: an ambient loop must stop when nobody sees it.</summary>
public sealed partial class LetterStar : Grid
{
    private const int Rows = 24, Tints = 3, Strengths = 3, FramesPerSecond = 12;
    private const float TurnSeconds = 24, RestYaw = 2.66f, RestTime = 9; // the pose of the AI Lab icon
    private const double Advance = .586; // width of a Cascadia Mono letter, in font sizes

    // One text with the whole grid for each colour: a text per letter would be over a thousand elements.
    private readonly TextBlock[] _layers = new TextBlock[Tints * Strengths];
    private readonly Stopwatch _turned = new();
    private DispatcherQueueTimer? _timer;

    public LetterStar()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        Color white = Color.FromArgb(255, 246, 243, 238), rose = ((SolidColorBrush)Application.Current.Resources["FaPinkBrush"]).Color;
        for (var i = 0; i < _layers.Length; i++)
        {
            float pink = i / Strengths / (Tints - 1f), strength = .5f + .5f * (i % Strengths) / (Strengths - 1);
            byte Mix(byte from, byte to) => (byte)(from + (to - from) * pink);
            _layers[i] = new TextBlock
            {
                FontFamily = (FontFamily)Application.Current.Resources["FaFontMono"], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight, TextWrapping = TextWrapping.NoWrap,
                Foreground = new SolidColorBrush(Color.FromArgb((byte)(255 * strength), Mix(white.R, rose.R), Mix(white.G, rose.G), Mix(white.B, rose.B)))
            };
            AutomationProperties.SetAccessibilityView(_layers[i], AccessibilityView.Raw);
            Children.Add(_layers[i]);
        }
        Size = 220;
        Draw();
        Unloaded += (_, _) => Turning = false;
    }

    /// <summary>Side of the square, in DIP.</summary>
    public double Size
    {
        get => Width;
        set
        {
            if (Width == value) return;
            Width = Height = value;
            foreach (var layer in _layers)
            {
                layer.LineHeight = value / Rows;
                layer.FontSize = value / Rows / 2 / Advance;
            }
        }
    }

    public bool Turning
    {
        get => _timer is not null;
        set
        {
            if (value == Turning) return;
            if (!value)
            {
                _timer!.Stop();
                _timer = null;
                _turned.Stop();
                return;
            }
            _turned.Start();
            _timer = DispatcherQueue.CreateTimer();
            _timer.Interval = TimeSpan.FromMilliseconds(1000d / FramesPerSecond);
            _timer.Tick += (_, _) => Draw();
            _timer.Start();
        }
    }

    private void Draw()
    {
        var time = (float)_turned.Elapsed.TotalSeconds;
        var letters = StarDrawing.Draw(Rows, RestYaw + time * MathF.Tau / TurnSeconds, RestTime + time);
        var texts = new StringBuilder[_layers.Length];
        int[] rows = new int[texts.Length], starts = new int[texts.Length]; // where each text stopped writing
        for (var i = 0; i < texts.Length; i++) texts[i] = new StringBuilder();
        for (var i = 0; i < letters.Length; i++)
        {
            var (glyph, pink, strength) = letters[i];
            var layer = (int)MathF.Round(pink * (Tints - 1)) * Strengths + (int)MathF.Round(strength * (Strengths - 1));
            var (row, column) = (i / (Rows * 2), i % (Rows * 2));
            if (column == 0 && row > 0) foreach (var text in texts) text.Append('\n');
            if (glyph == ' ') continue;
            // Spaces only up to the letter: laying out the empty end of each line was most of the cost.
            starts[layer] = column == 0 || rows[layer] != row ? 0 : starts[layer];
            rows[layer] = row;
            texts[layer].Append(' ', column - starts[layer]).Append(glyph);
            starts[layer] = column + 1;
        }
        for (var i = 0; i < texts.Length; i++) _layers[i].Text = texts[i].ToString();
    }
}
