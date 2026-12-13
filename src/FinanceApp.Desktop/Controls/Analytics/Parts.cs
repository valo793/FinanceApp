using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Controls.Charts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>Pieces of the analytics screens (docs/design/figma/analytics).</summary>
internal static class Parts
{
    public const double ColumnGap = 16;

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    public static string SignBrush(decimal value) => Math.Round(value) switch { > 0 => "FaGreenBrush", < 0 => "FaSoftBrush", _ => "FaInkBrush" };

    public static string SignBrush(double? value) => value is null ? "FaMutedBrush" : value >= 0 ? "FaGreenBrush" : "FaSoftBrush";

    public static TextBlock Text(string text, string style = "FaMutedText", double? size = null, string? brush = null)
    {
        var block = new TextBlock { Text = text, Style = Style(style) };
        if (size is { } value) block.FontSize = value;
        if (brush is not null) block.Foreground = Brush(brush);
        return block;
    }

    /// <summary>Elements side by side, with the given proportions.</summary>
    public static Grid Columns(double gap, params (double Stars, FrameworkElement Element)[] columns)
    {
        var grid = new Grid { ColumnSpacing = gap };
        foreach (var (stars, element) in columns)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = stars > 0 ? new GridLength(stars, GridUnitType.Star) : GridLength.Auto });
            Grid.SetColumn(element, grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(element);
        }
        return grid;
    }

    public static StackPanel Stack(double spacing, params UIElement[] children)
    {
        var stack = new StackPanel { Spacing = spacing };
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    public static Grid Row(string label, string value, string valueBrush = "FaInkBrush", double size = 15)
    {
        var name = Text(label, size: size);
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var amount = Text(value, "FaBodyText", size, valueBrush);
        amount.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        amount.TextWrapping = TextWrapping.NoWrap;
        var row = Columns(12, (1, name), (0, amount));
        AutomationProperties.SetName(row, $"{label}: {value}");
        return row;
    }

    public static Border Note(string title, string text, string titleBrush = "FaSoftBrush")
    {
        var heading = Text(title, "FaEyebrowText", 12, titleBrush);
        heading.TextWrapping = TextWrapping.Wrap;
        return new Border
        {
            Background = Brush("FaRaisedBrush"), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 11, 14, 13),
            Child = Stack(5, heading, Text(AnalyticsText.Prose(text), "FaBodyText", 14))
        };
    }

    /// <summary>Colour key of a bar, cell or ring segment.</summary>
    public static Border Swatch(Brush color) => new() { Width = 9, Height = 9, CornerRadius = new CornerRadius(3), Background = color, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Colour marks with what they mean: dashes for lines, squares for bars and cells. <paramref name="more"/> follows as plain text.</summary>
    public static StackPanel Legend(IEnumerable<ChartSeries> series, string? more = null, bool squares = false) =>
        Legend(series.Select(x => (x.Name, Brush(x.BrushKey), x.Dashed)), more, squares);

    /// <summary>Lines, then the events marked on them.</summary>
    public static StackPanel Legend(IEnumerable<ChartSeries> series, IEnumerable<(string Name, Brush Color)> markers)
    {
        var legend = Legend(series);
        legend.Children.Add(Legend(markers.Select(x => (x.Name, x.Color, false)), squares: true));
        return legend;
    }

    public static StackPanel Legend(IEnumerable<(string Name, Brush Color, bool Dashed)> entries, string? more = null, bool squares = false)
    {
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
        foreach (var (name, color, dashed) in entries)
        {
            var mark = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
            if (squares)
                mark.Children.Add(Swatch(color));
            else
                foreach (var width in dashed ? new[] { 5d, 5d } : [12d])
                    mark.Children.Add(new Border { Width = width, Height = 4, CornerRadius = new CornerRadius(2), Background = color });
            var entry = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            entry.Children.Add(mark);
            entry.Children.Add(Text(name, "FaLabelText"));
            legend.Children.Add(entry);
        }
        if (more is not null) legend.Children.Add(Text(more, "FaLabelText"));
        return legend;
    }

    /// <summary>One line with every warning of the API; null when there is nothing to say.</summary>
    public static string? Warnings(IReadOnlyList<DataWarningDto> warnings) =>
        warnings.Count == 0 ? null : string.Join("  ·  ", warnings.Select(x => x.Message).Distinct().Take(3)) + (warnings.Count > 3 ? $"  ·  mais {warnings.Count - 3}" : "");

}

/// <summary>Indicator card at the top of a screen.</summary>
internal sealed class KpiCard
{
    private readonly TextBlock _title, _value, _caption;
    private readonly string _key;

    /// <param name="key">Remembers the last figure shown, so the count never restarts from zero.</param>
    public KpiCard(string key, string cardStyle = "FaCard")
    {
        _key = key;
        var paper = cardStyle == "FaPaperCard";
        _title = Parts.Text("", "FaEyebrowText", 11, paper ? "FaOnPaperBrush" : cardStyle == "FaPlumCard" ? "FaSoftBrush" : "FaMutedBrush");
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _value = Parts.Text(AnalyticsText.Missing, "FaNumberText", 32, paper ? "FaOnPaperBrush" : null);
        _caption = Parts.Text("", "FaLabelText", 13, paper ? "FaOnPaperBrush" : null);
        _caption.TextTrimming = TextTrimming.CharacterEllipsis;
        Element = new Border { Style = Parts.Style(cardStyle), Padding = new Thickness(20, 18, 16, 17), Child = Parts.Stack(3, _title, _value, _caption) };
        Motion.SetHoverLift(Element, true);
    }

    public Border Element { get; }

    public void Show(string title, string value, string caption)
    {
        _title.Text = title.ToUpper(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        _caption.Text = caption;
        ToolTipService.SetToolTip(_caption, caption);
        _value.Text = value;
        AutomationProperties.SetName(_value, $"{title}: {value}");
        Motion.CountUp(_value, _key);
    }
}

/// <summary>Card with a title, a subtitle and a body that fills the rest.</summary>
internal sealed class SectionCard
{
    private readonly TextBlock _title, _subtitle;
    private readonly Grid _body = new();

    public SectionCard(string title, string subtitle = "", UIElement? body = null, double height = 0)
    {
        _title = Parts.Text(title, "FaSectionText", 21);
        _subtitle = Parts.Text(subtitle, "FaLabelText", 12.5);
        _subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        var layout = new Grid { RowSpacing = 11 };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.Children.Add(Parts.Stack(2, _title, _subtitle));
        Grid.SetRow(_body, 1);
        layout.Children.Add(_body);
        Element = new Border { Style = Parts.Style("FaCard"), Padding = new Thickness(20, 18, 20, 18), MinHeight = height, Child = layout };
        if (body is not null) Body = body;
    }

    public Border Element { get; }

    public UIElement Body
    {
        set
        {
            if (_body.Children.Count == 1 && _body.Children[0] == value) return;
            _body.Children.Clear();
            _body.Children.Add(value);
        }
    }

    public void Title(string title, string subtitle)
    {
        _title.Text = title;
        _subtitle.Text = subtitle;
        ToolTipService.SetToolTip(_subtitle, subtitle);
    }
}

/// <summary>Table with striped rows. A row with an action opens its detail.</summary>
internal sealed class DataTable
{
    private readonly double[] _stars;
    private readonly StackPanel _rows = new() { Spacing = 5 };

    public DataTable(params (string Header, double Stars)[] columns)
    {
        _stars = columns.Select(x => x.Stars).ToArray();
        var header = Cells(columns.Select(x => (UIElement)Parts.Text(x.Header, "FaEyebrowText", 10.5, "FaMutedBrush")));
        header.Margin = new Thickness(12, 0, 12, 0);
        Element = Parts.Stack(8, header, _rows);
    }

    public StackPanel Element { get; }

    public void Clear() => _rows.Children.Clear();

    public Button Add(string name, Action? open, params (string Text, string Brush)[] cells)
    {
        var row = new Button
        {
            Style = Parts.Style("FaButtonBase"), MinHeight = 34, Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(10), FontWeight = Microsoft.UI.Text.FontWeights.Normal,
            Background = Parts.Brush(_rows.Children.Count % 2 == 0 ? "FaRaisedBrush" : "FaTransparentBrush"),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = Cells(cells.Select((cell, i) =>
            {
                var text = Parts.Text(cell.Text, "FaBodyText", 13.5, cell.Brush);
                text.TextWrapping = TextWrapping.NoWrap;
                text.TextTrimming = TextTrimming.CharacterEllipsis;
                if (i == 0) ToolTipService.SetToolTip(text, cell.Text);
                return (UIElement)text;
            }))
        };
        AutomationProperties.SetName(row, name);
        if (open is null) { row.IsHitTestVisible = false; row.IsTabStop = false; }
        else row.Click += (_, _) => open();
        _rows.Children.Add(row);
        return row;
    }

    private Grid Cells(IEnumerable<UIElement> cells) =>
        Parts.Columns(10, cells.Select((x, i) => (_stars[i], (FrameworkElement)x)).ToArray());
}
