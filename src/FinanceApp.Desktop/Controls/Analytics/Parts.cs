using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Controls.Charts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using FinanceApp.Desktop.Controls;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>Pieces of the analytics screens (docs/design/figma/analytics).</summary>
internal static class Parts
{
    public const double ColumnGap = 16;

    /// <summary>Marks legends, so the dashboard studio can find and restyle them.</summary>
    public const string LegendTag = "legend";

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
            Background = Brush("FaRaisedBrush"), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11, 14, 13),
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
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Tag = LegendTag };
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
    private readonly LineIcon _icon = new() { Width = 15, Height = 15, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _trend = new() { FontSize = 18, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Microsoft.UI.Xaml.Shapes.Path _spark = new() { StrokeThickness = 1.8, Height = 30, HorizontalAlignment = HorizontalAlignment.Stretch, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0),
        StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    private KpiDecor _decor = new();
    private Brush? _plain;

    /// <param name="key">Remembers the last figure shown, so the count never restarts from zero.</param>
    public KpiCard(string key, string cardStyle = "FaCard")
    {
        _key = key;
        var paper = cardStyle == "FaPaperCard";
        _title = Parts.Text("", "FaEyebrowText", 11, paper ? "FaOnPaperBrush" : cardStyle == "FaPlumCard" ? "FaSoftBrush" : "FaMutedBrush");
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _value = Parts.Text(AnalyticsText.Missing, "FaNumberText", 28, paper ? "FaOnPaperBrush" : null);
        _caption = Parts.Text("", "FaLabelText", 13, paper ? "FaOnPaperBrush" : null);
        _caption.TextTrimming = TextTrimming.CharacterEllipsis;
        var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
        heading.Children.Add(_icon);
        heading.Children.Add(_title);
        var figure = new StackPanel { Orientation = Orientation.Horizontal };
        figure.Children.Add(_value);
        figure.Children.Add(_trend);
        Layout = Parts.Stack(3, heading, figure, _caption, _spark);
        _spark.SizeChanged += (_, _) => Spark();
        Element = new Border { Style = Parts.Style(cardStyle), Padding = new Thickness(20, 18, 16, 17), Child = Layout };
        Motion.SetHoverLift(Element, true);
    }

    public Border Element { get; }

    public StackPanel Layout { get; }

    public TextBlock TitleText => _title;
    public TextBlock ValueText => _value;
    public TextBlock CaptionText => _caption;

    /// <summary>Monthly values behind the figure, when the screen has them; drawn as a sparkline on request.</summary>
    public IReadOnlyList<double>? Series { get; set; }

    public void Decorate(KpiDecor decor)
    {
        _decor = decor;
        _icon.Kind = decor.Icon;
        _icon.Visibility = decor.Icon is null ? Visibility.Collapsed : Visibility.Visible;
        _icon.Foreground = _title.Foreground;
        Paint();
    }

    /// <summary>Sign of the figure on screen: the arrow and the conditional colours follow it.</summary>
    private int Sign => _value.Text.TrimStart().FirstOrDefault() switch { '+' => 1, '−' or '-' => -1, _ => 0 };

    private void Paint()
    {
        var sign = Sign;
        _trend.Visibility = _decor.Trend && sign != 0 ? Visibility.Visible : Visibility.Collapsed;
        _trend.Text = sign > 0 ? "↗" : "↘";
        var tone = sign > 0 ? _decor.Positive : sign < 0 ? _decor.Negative : _decor.Neutral;
        _trend.Foreground = tone ?? Parts.Brush(sign > 0 ? "FaGreenBrush" : "FaSoftBrush");
        if (_decor.Colorize)
        {
            _plain ??= _value.Foreground;
            _value.Foreground = tone ?? Parts.Brush(sign > 0 ? "FaGreenBrush" : sign < 0 ? "FaSoftBrush" : "FaInkBrush");
        }
        else if (_plain is not null)
        {
            _value.Foreground = _plain;
            _plain = null;
        }
        var points = Series;
        _spark.Visibility = _decor.Spark && points is { Count: > 1 } ? Visibility.Visible : Visibility.Collapsed;
        if (_spark.Visibility == Visibility.Collapsed || points is null) return;
        Spark();
        _spark.Stroke = tone ?? Parts.Brush("FaPinkBrush");
    }

    /// <summary>The sparkline in the pixels of its row, so it spans the card at any width.</summary>
    private void Spark()
    {
        if (Series is not { Count: > 1 } points || _spark.ActualWidth <= 0) return;
        double width = _spark.ActualWidth, height = _spark.Height - 3, min = points.Min(), max = points.Max(), span = Math.Max(1e-9, max - min);
        Windows.Foundation.Point At(int i) => new(i * width / (points.Count - 1), 1.5 + height * (1 - (points[i] - min) / span));
        var figure = new PathFigure { StartPoint = At(0), IsFilled = false };
        for (var i = 1; i < points.Count; i++) figure.Segments.Add(new LineSegment { Point = At(i) });
        _spark.Data = new PathGeometry { Figures = { figure } };
    }

    public void Show(string title, string value, string caption)
    {
        _title.Text = title.ToUpper(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        _caption.Text = caption;
        ToolTipService.SetToolTip(_caption, caption);
        _value.Text = value;
        AutomationProperties.SetName(_value, $"{title}: {value}");
        Motion.CountUp(_value, _key);
        Paint();
    }
}

/// <summary>What the dashboard studio adds to an indicator: icon, trend arrow, colours by sign, sparkline.</summary>
internal sealed record KpiDecor(string? Icon = null, bool Trend = false, bool Colorize = false, Brush? Positive = null, Brush? Negative = null, Brush? Neutral = null, bool Spark = false);

/// <summary>Card with a title, a subtitle and a body that fills the rest.</summary>
internal sealed class SectionCard
{
    private readonly TextBlock _title, _subtitle;
    private readonly Grid _body = new();

    public SectionCard(string title, string subtitle = "", UIElement? body = null, double height = 0)
    {
        _title = Parts.Text(title, "FaSectionText", 17);
        _subtitle = Parts.Text(subtitle, "FaLabelText", 12.5);
        _subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        var layout = Layout = new Grid { RowSpacing = 11 };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.Children.Add(Parts.Stack(2, _title, _subtitle));
        Grid.SetRow(_body, 1);
        layout.Children.Add(_body);
        Element = new Border { Style = Parts.Style("FaCard"), Padding = new Thickness(20, 18, 20, 18), MinHeight = height, Child = layout };
        if (body is not null) Body = body;
    }

    public Border Element { get; }

    public Grid Layout { get; }

    public TextBlock TitleText => _title;
    public TextBlock SubtitleText => _subtitle;

    /// <summary>The body on display (the screen replaces it as the data changes).</summary>
    public UIElement? Content => _body.Children.Count > 0 ? _body.Children[0] : null;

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

/// <summary>How a table looks in the dashboard studio; nulls keep the design.</summary>
internal sealed record TableLook(double? RowHeight = null, bool? Stripes = null, Brush? StripeColor = null, bool Separators = false, int MaxRows = 0,
    IReadOnlySet<int> HiddenColumns = null!, IReadOnlyList<double>? Widths = null)
{
    public IReadOnlySet<int> HiddenColumns { get; init; } = HiddenColumns ?? new HashSet<int>();
}

/// <summary>Asks for the height of its child up to a limit, and gives it whatever height the card ends up with.</summary>
internal sealed partial class AtMost(double height) : Panel
{
    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size available)
    {
        Children[0].Measure(new Windows.Foundation.Size(available.Width, Math.Min(available.Height, height)));
        return Children[0].DesiredSize;
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size final)
    {
        Children[0].Arrange(new Windows.Foundation.Rect(0, 0, final.Width, final.Height));
        return final;
    }
}

/// <summary>Table with striped rows. A row with an action opens its detail.</summary>
internal sealed class DataTable
{
    private readonly double[] _stars;
    private readonly StackPanel _rows = new() { Spacing = 5 };

    public DataTable(params (string Header, double Stars)[] columns) : this(0, columns) { }

    /// <param name="height">Height the rows ask for: the rest scrolls under the header. A taller card shows more of them. 0 shows every row.</param>
    public DataTable(double height, params (string Header, double Stars)[] columns)
    {
        _stars = columns.Select(x => x.Stars).ToArray();
        Header = Cells(columns.Select(x =>
        {
            var header = Parts.Text(x.Header, "FaEyebrowText", 10, "FaMutedBrush");
            header.CharacterSpacing = 0;
            header.TextTrimming = TextTrimming.CharacterEllipsis;
            return (UIElement)header;
        }));
        Header.Margin = new Thickness(12, 0, 12, 0);
        Element = new Grid { RowSpacing = 8, Tag = this };
        Element.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Element.RowDefinitions.Add(new RowDefinition());
        FrameworkElement rows = height > 0
            ? new AtMost(height) { Children = { new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Disabled } } }
            : _rows;
        Grid.SetRow(rows, 1);
        Element.Children.Add(Header);
        Element.Children.Add(rows);
    }

    public Grid Element { get; }

    public Grid Header { get; }

    public IEnumerable<Button> Rows => _rows.Children.OfType<Button>();

    /// <summary>Row height, stripes, separators, visible rows and columns, set by the dashboard studio.</summary>
    public void Apply(TableLook look)
    {
        var index = 0;
        foreach (var row in Rows)
        {
            row.MinHeight = look.RowHeight ?? 34;
            row.Background = look.Stripes == false ? Parts.Brush("FaTransparentBrush")
                : index % 2 == 0 ? look.StripeColor ?? Parts.Brush("FaRaisedBrush") : Parts.Brush("FaTransparentBrush");
            row.BorderBrush = Parts.Brush("FaEdgeBrush");
            row.BorderThickness = new Thickness(0, 0, 0, look.Separators ? 1 : 0);
            row.Visibility = look.MaxRows is > 0 and var max && index >= max ? Visibility.Collapsed : Visibility.Visible;
            if (row.Content is Grid cells) Columns(cells, look);
            index++;
        }
        Columns(Header, look);
    }

    private void Columns(Grid cells, TableLook look)
    {
        for (var i = 0; i < cells.ColumnDefinitions.Count && i < _stars.Length; i++)
        {
            var hidden = look.HiddenColumns.Contains(i);
            var stars = look.Widths is { } w && i < w.Count && w[i] > 0 ? w[i] : _stars[i];
            cells.ColumnDefinitions[i].Width = hidden ? new GridLength(0) : new GridLength(stars, GridUnitType.Star);
            foreach (var child in cells.Children.OfType<FrameworkElement>().Where(x => Grid.GetColumn(x) == i))
                child.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public void Clear() => _rows.Children.Clear();

    public Button Add(string name, Action? open, params (string Text, string Brush)[] cells)
    {
        var row = new Button
        {
            Style = Parts.Style("FaButtonBase"), MinHeight = 34, Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(8), FontWeight = Microsoft.UI.Text.FontWeights.Normal,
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
