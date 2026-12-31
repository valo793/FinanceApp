using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <param name="Hint">Muted text on the right of the option.</param>
internal sealed record FilterOption<T>(string Label, T Value, string Hint = "");

/// <summary>Pill that shows the chosen option and opens the list of options.</summary>
internal sealed class FilterPill<T>
{
    private readonly string _eyebrow, _name;
    private readonly TextBlock _value = Parts.Text("", "FaLabelText", 13, "FaInkBrush");
    private readonly Flyout _flyout;
    private IReadOnlyList<FilterOption<T>> _options = [];

    public FilterPill(string eyebrow, string name, string allLabel, T all, Action changed)
    {
        (_eyebrow, _name, Value) = (eyebrow, name, all);
        Changed = changed;
        _value.MaxWidth = 150;
        _value.TextTrimming = TextTrimming.CharacterEllipsis;
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        content.Children.Add(Parts.Text(name, "FaLabelText", 13));
        content.Children.Add(_value);
        content.Children.Add(new LineIcon { Kind = "chevron-down", Width = 13, Height = 13, Margin = new Thickness(2, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        _flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft, FlyoutPresenterStyle = Parts.Style("FaFlyoutPresenterStyle") };
        _flyout.Opening += (_, _) => _flyout.Content = List();
        Element = new Button
        {
            Style = Parts.Style("FaRaisedButton"), BorderBrush = Parts.Brush("FaEdgeBrush"), BorderThickness = new Thickness(1), FontWeight = Microsoft.UI.Text.FontWeights.Normal,
            MinHeight = 34, Height = 34, Padding = new Thickness(13, 0, 11, 0), CornerRadius = new CornerRadius(8), Content = content, Flyout = _flyout
        };
        SetOptions([new(allLabel, all)]);
    }

    public Button Element { get; }

    public T Value { get; private set; }

    private Action Changed { get; }

    private bool IsChosen(FilterOption<T> option) => EqualityComparer<T>.Default.Equals(option.Value, Value);

    /// <summary>A chosen value that is no longer offered goes back to the first option, without raising a change.</summary>
    public void SetOptions(IReadOnlyList<FilterOption<T>> options)
    {
        _options = options;
        if (_pending is not null && options.FirstOrDefault(x => Text(x.Value) == _pending) is { } pending)
        {
            Value = pending.Value;
            _pending = null;
        }
        if (!options.Any(IsChosen)) Value = options[0].Value;
        ShowValue();
    }

    private string? _pending;

    private static string? Text(T value) => value is null ? null : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The chosen value as text, for a widget's saved filters; null is the first ("all") option.</summary>
    public string? Saved => Text(Value);

    /// <summary>Chooses a saved value without raising a change. One the list doesn't offer yet is chosen when it does.</summary>
    public void Load(string? text)
    {
        if (_options.FirstOrDefault(x => Text(x.Value) == text) is { } option)
        {
            Value = option.Value;
            _pending = null;
            ShowValue();
        }
        else _pending = text;
    }

    private void ShowValue()
    {
        _value.Text = _options.First(IsChosen).Label;
        AutomationProperties.SetName(Element, $"{_name}: {_value.Text}");
    }

    private ScrollViewer List()
    {
        var rows = new StackPanel { Spacing = 5 };
        foreach (var option in _options)
        {
            var chosen = IsChosen(option);
            var hint = Parts.Text(chosen && option.Hint.Length == 0 ? "Filtro ativo" : option.Hint, "FaLabelText", 12);
            var row = new Button
            {
                Style = Parts.Style("FaButtonBase"), MinHeight = 36, Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(8), FontWeight = Microsoft.UI.Text.FontWeights.Normal,
                Background = Parts.Brush(chosen ? "FaDarkBrush" : "FaSurfaceBrush"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = Parts.Columns(16, (1, Parts.Text(option.Label, "FaLabelText", 14, chosen ? "FaSoftBrush" : "FaInkBrush")), (0, hint))
            };
            AutomationProperties.SetName(row, option.Label);
            AutomationProperties.SetItemStatus(row, chosen ? "Selecionada" : "");
            row.Click += (_, _) =>
            {
                _flyout.Hide();
                if (chosen) return;
                Value = option.Value;
                ShowValue();
                Changed();
            };
            rows.Children.Add(row);
        }
        Motion.Stagger(rows.Children, 22, 6);
        return new ScrollViewer
        {
            MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = Parts.Stack(12, Parts.Text(_eyebrow, "FaEyebrowText"), Parts.Text(_name, "FaSectionText", 20), rows), Width = 330
        };
    }
}

/// <summary>Two choices side by side; the highlight slides to the chosen one.</summary>
internal sealed class Segmented
{
    private readonly Button[] _choices;
    private readonly Border _highlight = new() { Background = Parts.Brush("FaDarkBrush"), CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Grid _layout = new();

    public Segmented(string first, string second, int selected, Action changed) : this([first, second], selected, changed) { }

    public Segmented(string[] labels, int selected, Action changed)
    {
        SelectedIndex = selected;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        _choices = labels.Select((label, index) =>
        {
            var choice = new Button
            {
                Style = Parts.Style("FaChipButton"), Content = label, FontSize = 13, MinHeight = 26, Padding = new Thickness(11, 0, 11, 1), CornerRadius = new CornerRadius(6)
            };
            AutomationProperties.SetName(choice, label);
            choice.Click += (_, _) =>
            {
                if (SelectedIndex == index) return;
                SelectedIndex = index;
                Place(animate: true);
                changed();
            };
            row.Children.Add(choice);
            return choice;
        }).ToArray();
        _layout.Children.Add(_highlight);
        _layout.Children.Add(row);
        _layout.SizeChanged += (_, _) => Place(animate: false);
        Element = new Border
        {
            Background = Parts.Brush("FaBgBrush"), BorderBrush = Parts.Brush("FaEdgeBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Padding = new Thickness(3), Height = 34, Child = _layout
        };
        Place(animate: false);
    }

    public Border Element { get; }

    public int SelectedIndex { get; private set; }

    /// <summary>Chooses without raising a change (a widget's saved filters).</summary>
    public void Set(int index)
    {
        if (index == SelectedIndex || index < 0 || index >= _choices.Length) return;
        SelectedIndex = index;
        Place(animate: false);
    }

    private void Place(bool animate)
    {
        for (var i = 0; i < _choices.Length; i++)
        {
            _choices[i].Foreground = Parts.Brush(i == SelectedIndex ? "FaSoftBrush" : "FaMutedBrush");
            AutomationProperties.SetItemStatus(_choices[i], i == SelectedIndex ? "Selecionada" : "");
        }
        var target = _choices[SelectedIndex];
        if (target.ActualWidth <= 0) return;
        var from = (float)_highlight.Margin.Left;
        var to = _choices.Take(SelectedIndex).Sum(c => c.ActualWidth);
        _highlight.Width = target.ActualWidth;
        _highlight.Margin = new Thickness(to, 0, 0, 0);
        ElementCompositionPreview.SetIsTranslationEnabled(_highlight, true);
        if (animate && Motion.AnimationsEnabled)
            MotionFx.Translate(_highlight, new System.Numerics.Vector3(from - (float)to, 0, 0), System.Numerics.Vector3.Zero, MotionTokens.Short);
    }
}
