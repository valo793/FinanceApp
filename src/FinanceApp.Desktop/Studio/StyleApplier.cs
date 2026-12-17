using System.Globalization;
using System.Runtime.CompilerServices;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// Puts a widget's resolved properties on the parts of its card. A property nobody sets leaves the part as the
/// screen drew it: the first time a property is set its value from the screen is kept, and it comes back as soon as
/// the property is reset. Parts the screen recreates on each render (rows of a table, legends) start clean.
/// </summary>
internal static class StyleApplier
{
    private sealed class Applied
    {
        public readonly Dictionary<DependencyProperty, object> Baseline = [];
    }

    /// <summary>Kept on the element itself: a text found by walking the tree can come back as another managed wrapper of the same element.</summary>
    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("StudioStyleState", typeof(object), typeof(WidgetFrame), new PropertyMetadata(null));

    private static Applied StateOf(DependencyObject target)
    {
        if (target.GetValue(StateProperty) is Applied state) return state;
        state = new Applied();
        target.SetValue(StateProperty, state);
        return state;
    }
    private static readonly ConditionalWeakTable<ChartSurface, ChartSurface> Mirrors = new();

    public static void Apply(WidgetFrame frame, StudioWidget? card, IReadOnlyDictionary<string, string> style)
    {
        var body = frame.Body;
        Set(body, FrameworkElement.MarginProperty, Number(style, "layout.margin") is { } margin ? new Thickness(margin) : null);
        Set(body, FrameworkElement.VerticalAlignmentProperty, style.GetValueOrDefault("layout.valign") switch
        {
            "top" => VerticalAlignment.Top, "center" => VerticalAlignment.Center, "bottom" => VerticalAlignment.Bottom, _ => null
        });
        frame.SetAmbient(style.GetValueOrDefault("card.shadow"), Number(style, "card.elevation") ?? 0);

        if (card?.Kpi is { } kpi) Kpi(kpi, style);
        else if (card?.Section is { } section) Section(section, card.Chart, style);
        else if (body is TextWidget text) Text(text, style);

        var radius = Number(style, "card.radius");
        frame.SetCornerRadius(new CornerRadius(radius ?? 22));
    }

    // ───────────────────────── parts ─────────────────────────

    private static void Kpi(KpiCard kpi, IReadOnlyDictionary<string, string> style)
    {
        Card(kpi.Element, style);
        Set(kpi.Layout, StackPanel.SpacingProperty, Number(style, "card.spacing"));
        Role(kpi.TitleText, style, "title");
        Role(kpi.ValueText, style, "value");
        Role(kpi.CaptionText, style, "secondary");
        var icon = style.GetValueOrDefault("kpi.icon");
        kpi.Decorate(new KpiDecor(
            icon is null or "none" ? null : icon,
            Flag(style, "kpi.trend"), Flag(style, "kpi.colorize"),
            Colors.Brush(style.GetValueOrDefault("kpi.positive")), Colors.Brush(style.GetValueOrDefault("kpi.negative")), Colors.Brush(style.GetValueOrDefault("kpi.neutral")),
            Flag(style, "kpi.spark")));
    }

    private static void Section(SectionCard section, ChartSurface? chart, IReadOnlyDictionary<string, string> style)
    {
        Card(section.Element, style);
        Set(section.Layout, Grid.RowSpacingProperty, Number(style, "card.spacing"));
        Role(section.TitleText, style, "title");
        Role(section.SubtitleText, style, "subtitle");
        if (section.Content is not FrameworkElement content) return;

        var table = Find<StackPanel>(content, x => x.Tag is DataTable).FirstOrDefault()?.Tag as DataTable;
        if (chart is not null) Chart(chart, style);
        if (table is not null) table.Apply(Table(style));

        foreach (var text in Texts(content))
        {
            var role = RoleOf(text, content, table, chart);
            if (role is not null) Role(text, style, role);
        }
    }

    private static void Text(TextWidget widget, IReadOnlyDictionary<string, string> style)
    {
        widget.Show(style);
        if (widget.Card is { } card) Card(card, style);
        Role(widget.Text, style, "title");
    }

    /// <summary>Which text role a text of a card body plays.</summary>
    /// <remarks>Texts on an inner panel with its own background keep their design: they are drawn for that panel.</remarks>
    private static string? RoleOf(TextBlock text, FrameworkElement root, DataTable? table, ChartSurface? chart)
    {
        var stop = VisualTreeHelper.GetParent(root);
        var chain = new List<DependencyObject>();
        for (var at = VisualTreeHelper.GetParent(text); at is not null && !ReferenceEquals(at, stop); at = VisualTreeHelper.GetParent(at)) chain.Add(at);
        if (chain.Any(x => x is ChartSurface)) return null;
        if (chain.Any(x => x is StackPanel { Tag: string tag } && tag == Parts.LegendTag)) return "legend";
        if (table is not null && chain.Any(x => ReferenceEquals(x, table.Header))) return "header";
        if (table is not null && chain.Any(x => x is Button)) return "secondary";
        if (chain.Any(x => x is Border { Background: SolidColorBrush { Color.A: > 0 } } or Border { Background: GradientBrush })) return null;
        return chart is null && table is null && text.FontSize >= 18 ? "secondary" : "aux";
    }

    private static void Card(Border card, IReadOnlyDictionary<string, string> style)
    {
        var material = style.GetValueOrDefault("card.material");
        var color = style.GetValueOrDefault("card.background");
        var opacity = Number(style, "card.opacity");
        var gradient = style.GetValueOrDefault("card.gradient");
        Brush? background = null;
        if (material is not null || color is not null || opacity is not null || gradient is not null and not "none")
        {
            var baseBrush = Colors.Brush(color) ?? material switch
            {
                "card" => Parts.Brush("FaSurfaceBrush"), "plum" => Parts.Brush("FaPlumCardBrush"), "paper" => Parts.Brush("FaPaperBrush"),
                "inset" => Parts.Brush("FaRaisedBrush"), "glass" => new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)),
                "none" => Parts.Brush("FaTransparentBrush"), _ => Baseline(card, Border.BackgroundProperty) as Brush ?? card.Background
            };
            background = Shade(baseBrush, opacity ?? 1, gradient);
        }
        Set(card, Border.BackgroundProperty, background);
        var noFrame = material == "none" && !style.ContainsKey("card.border.color");
        Set(card, Border.BorderBrushProperty, Colors.Brush(style.GetValueOrDefault("card.border.color")) ?? (noFrame ? Parts.Brush("FaTransparentBrush") : null));
        Set(card, Border.BorderThicknessProperty, Number(style, "card.border.width") is { } width ? new Thickness(width) : null);
        Set(card, Border.CornerRadiusProperty, Number(style, "card.radius") is { } radius ? new CornerRadius(radius) : null);
        Set(card, Border.PaddingProperty, Number(style, "card.padding") is { } padding ? new Thickness(padding) : null);
    }

    /// <summary>A background with its own opacity and gradient; the shared brushes of the theme are never changed.</summary>
    private static Brush Shade(Brush brush, double opacity, string? gradient)
    {
        var color = brush switch
        {
            SolidColorBrush solid => solid.Color,
            LinearGradientBrush { GradientStops.Count: > 0 } linear => linear.GradientStops[0].Color,
            _ => Color.FromArgb(0xFF, 0x1A, 0x1A, 0x20)
        };
        color.A = (byte)Math.Round(color.A * Math.Clamp(opacity, 0, 1));
        if (gradient is null or "none")
            return brush is SolidColorBrush ? new SolidColorBrush(color) : WithOpacity(brush, opacity);
        var light = (color.R + color.G + color.B) / 3 > 128;
        var end = gradient == "glow" ? Blend(color, ((SolidColorBrush)Parts.Brush("FaPinkBrush")).Color, .22)
            : Blend(color, light ? Color.FromArgb(color.A, 0x9A, 0x8E, 0x86) : ((SolidColorBrush)Parts.Brush("FaVioletBrush")).Color, light ? .35 : .2);
        var (from, to) = gradient switch
        {
            "vertical" => (new Windows.Foundation.Point(.5, 0), new Windows.Foundation.Point(.5, 1)),
            "glow" => (new Windows.Foundation.Point(1, 0), new Windows.Foundation.Point(.2, .9)),
            _ => (new Windows.Foundation.Point(0, 0), new Windows.Foundation.Point(1, 1))
        };
        return new LinearGradientBrush
        {
            StartPoint = from, EndPoint = to,
            GradientStops = { new GradientStop { Color = gradient == "glow" ? end : color, Offset = 0 }, new GradientStop { Color = gradient == "glow" ? color : end, Offset = 1 } }
        };
    }

    private static Brush WithOpacity(Brush brush, double opacity)
    {
        if (opacity >= 1) return brush;
        if (brush is LinearGradientBrush linear)
        {
            var copy = new LinearGradientBrush { StartPoint = linear.StartPoint, EndPoint = linear.EndPoint, Opacity = linear.Opacity * opacity };
            foreach (var stop in linear.GradientStops) copy.GradientStops.Add(new GradientStop { Color = stop.Color, Offset = stop.Offset });
            return copy;
        }
        return brush;
    }

    private static Color Blend(Color a, Color b, double t) =>
        Color.FromArgb(a.A, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    // ───────────────────────── typography ─────────────────────────

    private static void Role(TextBlock text, IReadOnlyDictionary<string, string> style, string role)
    {
        string? Get(string property) => style.GetValueOrDefault($"type.{role}.{property}");
        Set(text, UIElement.VisibilityProperty, Get("visible") == "false" ? Visibility.Collapsed : null);
        Set(text, TextBlock.FontFamilyProperty, Font(Get("font")));
        Set(text, TextBlock.FontSizeProperty, Parse(Get("size")));
        Set(text, TextBlock.FontWeightProperty, ushort.TryParse(Get("weight"), out var weight) ? new Windows.UI.Text.FontWeight { Weight = weight } : null);
        Set(text, TextBlock.ForegroundProperty, Colors.Brush(Get("color")));
        Set(text, UIElement.OpacityProperty, Parse(Get("opacity")));
        var align = Get("align") switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, "left" => TextAlignment.Left, _ => (TextAlignment?)null };
        Set(text, TextBlock.TextAlignmentProperty, align);
        Set(text, TextBlock.HorizontalTextAlignmentProperty, align);
        Set(text, TextBlock.CharacterSpacingProperty, Parse(Get("spacing")) is { } spacing ? (int)spacing : null);
    }

    public static FontFamily? Font(string? id) => id switch
    {
        "text" => (FontFamily)Application.Current.Resources["FaFontText"],
        "display" => (FontFamily)Application.Current.Resources["FaFontDisplay"],
        "segoe" => new FontFamily("Segoe UI"),
        "serif" => new FontFamily("Georgia"),
        "mono" => new FontFamily("Cascadia Mono, Consolas"),
        _ => null
    };

    // ───────────────────────── charts ─────────────────────────

    private static void Chart(ChartSurface chart, IReadOnlyDictionary<string, string> style)
    {
        var look = Look(style);
        var shown = Swap(chart, style.GetValueOrDefault("chart.type"));
        foreach (var surface in new[] { chart, shown }.Distinct())
            if (!Same(surface.Look, look)) surface.SetLook(look);
        Legend(chart, style, look);
    }

    public static ChartStyle Look(IReadOnlyDictionary<string, string> style)
    {
        var colors = new Dictionary<int, Color>();
        for (var i = 0; i < 8; i++)
            if (Colors.Parse(StyleCatalog.SeriesColor(style, i)) is { } color) colors[i] = color;
        return new ChartStyle
        {
            SeriesColors = colors,
            LineWidth = Number(style, "line.width"),
            Dash = style.GetValueOrDefault("line.style") switch { "dash" => LineDash.Dashed, "dot" => LineDash.Dotted, _ => LineDash.Solid },
            Curve = Number(style, "line.curve") ?? 0,
            Markers = Flag(style, "marker.show"),
            MarkerSize = Number(style, "marker.size") ?? 7,
            SeriesOpacity = Number(style, "series.opacity") ?? 1,
            Area = style.GetValueOrDefault("area.fill") switch { "on" => AreaMode.On, "off" => AreaMode.Off, _ => AreaMode.Auto },
            AreaOpacity = Number(style, "area.opacity") ?? 1,
            AreaGradient = style.GetValueOrDefault("area.gradient") != "false",
            BarWidth = Number(style, "bar.width") ?? .74,
            BarGap = Number(style, "bar.gap") ?? 2,
            BarRadius = Number(style, "bar.radius") ?? 3,
            Grid = style.GetValueOrDefault("grid.show") != "false",
            AxisX = style.GetValueOrDefault("axis.x") != "false",
            AxisY = style.GetValueOrDefault("axis.y") != "false",
            ForceZero = Flag(style, "axis.zero"),
            AxisFontSize = Number(style, "type.axis.size"),
            AxisColor = Colors.Parse(style.GetValueOrDefault("type.axis.color")),
            Tooltips = style.GetValueOrDefault("tooltip.show") != "false",
            DataLabels = Flag(style, "labels.show"),
            LabelFontSize = Number(style, "type.labels.size"),
            LabelColor = Colors.Parse(style.GetValueOrDefault("type.labels.color")),
            Reference = style.GetValueOrDefault("ref.mode") switch { "zero" => ReferenceMode.Zero, "average" => ReferenceMode.Average, "value" => ReferenceMode.Value, _ => ReferenceMode.None },
            ReferenceValue = Number(style, "ref.value") ?? 0,
            Trend = Flag(style, "trend.show"),
        };
    }

    private static bool Same(ChartStyle a, ChartStyle b) =>
        a with { SeriesColors = b.SeriesColors } == b && a.SeriesColors.Count == b.SeriesColors.Count && a.SeriesColors.All(x => b.SeriesColors.TryGetValue(x.Key, out var c) && c == x.Value);

    /// <summary>
    /// Shows the chart's data as another type: a chart of that type takes its place and follows every
    /// <see cref="ChartSurface.Show"/> of the original, which stays where it was, hidden, still fed by the screen.
    /// </summary>
    private static ChartSurface Swap(ChartSurface chart, string? type)
    {
        var wantBars = type switch { "bar" => true, "line" => false, _ => chart is BarChart };
        var swap = wantBars != chart is BarChart;
        Mirrors.TryGetValue(chart, out var mirror);
        if (!swap)
        {
            if (mirror is not null) { mirror.Visibility = Visibility.Collapsed; chart.Visibility = Visibility.Visible; }
            return chart;
        }
        if (mirror is null || mirror is BarChart != wantBars)
        {
            if (mirror?.Parent is Panel old) old.Children.Remove(mirror);
            mirror = wantBars ? new BarChart() : new TrendChart();
            var created = mirror;
            chart.Shown += (data, key) => created.Show(data, key + ":studio");
            Mirrors.AddOrUpdate(chart, mirror);
        }
        if (mirror.Parent is null && (chart.Parent as Panel ?? chart.LegendLayout) is { } host)
        {
            mirror.Margin = chart.Margin;
            mirror.MinHeight = chart.MinHeight;
            mirror.Height = chart.Height;
            Grid.SetRow(mirror, Grid.GetRow(chart));
            Grid.SetColumn(mirror, Grid.GetColumn(chart));
            Grid.SetRowSpan(mirror, Grid.GetRowSpan(chart));
            Grid.SetColumnSpan(mirror, Grid.GetColumnSpan(chart));
            host.Children.Insert(Math.Max(0, host.Children.IndexOf(chart)) + 1, mirror);
        }
        chart.Visibility = Visibility.Collapsed;
        mirror.Visibility = Visibility.Visible;
        if (chart.Data is { } shown && !ReferenceEquals(mirror.Data, shown)) mirror.Show(shown, (chart.RevealKey ?? "") + ":studio");
        return mirror;
    }

    /// <summary>Shows or hides the legend, puts it above or below the chart, and paints its marks in the series colours.</summary>
    private static void Legend(ChartSurface chart, IReadOnlyDictionary<string, string> style, ChartStyle look)
    {
        if (chart.LegendLayout is not { Children.Count: > 0 } layout || layout.Children[0] is not StackPanel legend) return;
        legend.Visibility = style.GetValueOrDefault("legend.show") == "false" ? Visibility.Collapsed : Visibility.Visible;
        var bottom = style.GetValueOrDefault("legend.position") == "bottom";
        while (layout.RowDefinitions.Count < 4) layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(legend, bottom ? 3 : 0);
        var index = 0;
        foreach (var entry in legend.Children.OfType<StackPanel>())
        {
            if (entry.Children.FirstOrDefault() is not FrameworkElement mark) continue;
            var dashes = mark is Panel marks ? marks.Children.OfType<Border>() : mark is Border square ? [square] : [];
            var color = look.SeriesColors.TryGetValue(index, out var c) ? new SolidColorBrush(c) : null;
            foreach (var dash in dashes) Set(dash, Border.BackgroundProperty, color);
            mark.Opacity = look.SeriesOpacity;
            index++;
        }
    }

    // ───────────────────────── tables ─────────────────────────

    private static TableLook Table(IReadOnlyDictionary<string, string> style)
    {
        static IEnumerable<double> List(string? text) =>
            (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => Parse(x.Replace(',', '.')) ?? 0);
        return new TableLook(
            Number(style, "table.rowheight"),
            style.TryGetValue("table.stripes", out var stripes) ? stripes != "false" : null,
            Colors.Brush(style.GetValueOrDefault("table.stripecolor")),
            Flag(style, "table.separators"),
            (int)(Number(style, "table.rows") ?? 0),
            List(style.GetValueOrDefault("table.hidecols")).Where(x => x >= 1).Select(x => (int)x - 1).ToHashSet(),
            style.TryGetValue("table.widths", out var widths) ? List(widths).ToList() : null);
    }

    // ───────────────────────── values ─────────────────────────

    /// <summary>Sets a property, or gives it back the value the screen had when the property was reset.</summary>
    private static void Set(DependencyObject target, DependencyProperty property, object? value)
    {
        var state = StateOf(target);
        if (value is null)
        {
            if (!state.Baseline.Remove(property, out var original)) return;
            if (original == DependencyProperty.UnsetValue) target.ClearValue(property);
            else target.SetValue(property, original);
            return;
        }
        if (!state.Baseline.ContainsKey(property)) state.Baseline[property] = target.ReadLocalValue(property);
        if (!Equals(target.GetValue(property), value)) target.SetValue(property, value);
    }

    private static object? Baseline(DependencyObject target, DependencyProperty property) =>
        target.GetValue(StateProperty) is Applied state && state.Baseline.TryGetValue(property, out var value) && value != DependencyProperty.UnsetValue ? value : null;

    private static double? Number(IReadOnlyDictionary<string, string> style, string key) => Parse(style.GetValueOrDefault(key));

    public static double? Parse(string? text) =>
        double.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static bool Flag(IReadOnlyDictionary<string, string> style, string key) => style.GetValueOrDefault(key) == "true";

    private static IEnumerable<TextBlock> Texts(DependencyObject root) => Find<TextBlock>(root, _ => true);

    private static IEnumerable<T> Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        if (count == 0 && root is Border { Child: { } child }) { foreach (var x in Find(child, match)) yield return x; yield break; }
        if (count == 0 && root is Panel panel) { foreach (var c in panel.Children) foreach (var x in Find(c, match)) yield return x; yield break; }
        if (count == 0 && root is ContentControl { Content: DependencyObject inner }) { foreach (var x in Find(inner, match)) yield return x; yield break; }
        for (var i = 0; i < count; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t && match(t)) yield return t;
            if (c is ChartSurface) continue;
            foreach (var x in Find(c, match)) yield return x;
        }
    }
}

/// <summary>Colours stored in layouts: "#RRGGBB", "#AARRGGBB" or "token:FaXBrush".</summary>
internal static class Colors
{
    public static Color? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (value.StartsWith("token:", StringComparison.Ordinal))
            return Application.Current.Resources.TryGetValue(value[6..], out var resource) && resource is SolidColorBrush brush ? brush.Color : null;
        var hex = value.TrimStart('#');
        if (hex.Length == 6) hex = "FF" + hex;
        if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb)) return null;
        return Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }

    public static Brush? Brush(string? value)
    {
        if (value?.StartsWith("token:", StringComparison.Ordinal) == true && Application.Current.Resources.TryGetValue(value[6..], out var resource) && resource is Brush token) return token;
        return Parse(value) is { } color ? new SolidColorBrush(color) : null;
    }

    public static string Hex(Color color) => color.A == 0xFF ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
}
