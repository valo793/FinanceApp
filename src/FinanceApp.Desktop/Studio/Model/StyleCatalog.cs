using System.Collections.Immutable;

namespace FinanceApp.Desktop.Studio.Model;

/// <summary>A named set of properties: a theme or a preset.</summary>
public sealed record StyleSet(string Name, ImmutableSortedDictionary<string, string> Style);

/// <summary>
/// Themes, palettes and presets, and how a widget's properties are resolved:
/// application theme (the FinanceApp design, which sets nothing) → dashboard theme → dashboard overrides →
/// component presets → the widget's own values. A property nobody sets keeps the design of the screen.
/// </summary>
public static class StyleCatalog
{
    public const string CardPreset = "preset.card", TypePreset = "preset.type", ChartPreset = "preset.chart";

    private static ImmutableSortedDictionary<string, string> B(params (string Key, string Value)[] pairs) =>
        Bag.Of(pairs.Select(x => new KeyValuePair<string, string>(x.Key, x.Value)));

    public static readonly IReadOnlyDictionary<string, (string Name, string[] Colors)> Palettes = new Dictionary<string, (string, string[])>
    {
        ["financeapp"] = ("FinanceApp", ["token:FaPinkBrush", "token:FaVioletBrush", "token:FaBlueBrush", "token:FaAmberBrush", "token:FaGreenBrush", "token:FaSoftBrush"]),
        ["oceano"] = ("Oceano", ["#4FA3F7", "#34C3B5", "#7C8CF8", "#9AD0F5", "#2E6FBF", "#A6E3E9"]),
        ["terra"] = ("Terra", ["#E0A458", "#C9705B", "#8DAA5B", "#D9C27E", "#A1785C", "#6E8B74"]),
        ["aurora"] = ("Aurora", ["#C77DFF", "#FF7AB6", "#7AE7FF", "#FFD166", "#80ED99", "#B8C0FF"]),
        ["mono"] = ("Monocromática", ["#F4EFE7", "#B1ABB8", "#8A8594", "#6E6976", "#504B58", "#3A3640"]),
        ["contraste"] = ("Alto contraste", ["#FFFFFF", "#FFD60A", "#00E5FF", "#FF4D6D", "#7CFF6B", "#B794FF"]),
    };

    public static readonly IReadOnlyDictionary<string, StyleSet> DashboardThemes = new Dictionary<string, StyleSet>
    {
        [Themes.Default] = new("FinanceApp", Bag.Empty),
        ["grafite"] = new("Grafite", B(("card.material", "card"), ("card.background", "#1B1C22"), ("card.border.color", "#2C2D36"), ("card.border.width", "1"), ("chart.palette", "oceano"), ("card.radius", "16"))),
        ["aurora"] = new("Aurora", B(("card.gradient", "glow"), ("chart.palette", "aurora"), ("card.border.color", "#3A2D4A"), ("card.border.width", "1"))),
        ["papel"] = new("Papel", B(("card.material", "paper"), ("chart.palette", "terra"), ("type.title.color", "#121216"), ("type.subtitle.color", "#4A4650"), ("type.value.color", "#121216"),
            ("type.secondary.color", "#2A2730"), ("type.aux.color", "#4A4650"), ("type.legend.color", "#2A2730"), ("type.axis.color", "#4A4650"), ("type.labels.color", "#2A2730"), ("type.header.color", "#4A4650"), ("table.stripecolor", "#E9E1D4"))),
        ["contraste"] = new("Alto contraste", B(("card.background", "#000000"), ("card.border.color", "#FFFFFF"), ("card.border.width", "1.5"), ("chart.palette", "contraste"),
            ("type.title.color", "#FFFFFF"), ("type.subtitle.color", "#FFFFFF"), ("type.secondary.color", "#FFFFFF"), ("type.axis.color", "#FFFFFF"), ("type.labels.color", "#FFFFFF"), ("type.legend.color", "#FFFFFF"), ("line.width", "3.5"))),
    };

    public static readonly IReadOnlyDictionary<string, StyleSet> CardPresets = new Dictionary<string, StyleSet>
    {
        ["contorno"] = new("Contorno", B(("card.material", "none"), ("card.border.color", "token:FaLineBrush"), ("card.border.width", "1.5"))),
        ["vidro"] = new("Vidro", B(("card.material", "glass"), ("card.border.color", "#30FFFFFF"), ("card.border.width", "1"))),
        ["destaque"] = new("Destaque", B(("card.material", "plum"), ("card.shadow", "soft"), ("card.elevation", "4"))),
        ["plano"] = new("Plano", B(("card.radius", "8"), ("card.shadow", "none"), ("card.border.width", "0"))),
    };

    public static readonly IReadOnlyDictionary<string, StyleSet> TypePresets = new Dictionary<string, StyleSet>
    {
        ["editorial"] = new("Editorial", B(("type.title.font", "display"), ("type.title.size", "26"), ("type.value.font", "display"), ("type.value.size", "40"))),
        ["compacto"] = new("Compacto", B(("type.title.size", "16"), ("type.subtitle.size", "11.5"), ("type.value.size", "26"), ("type.secondary.size", "12"), ("card.padding", "14"))),
        ["grande"] = new("Leitura ampla", B(("type.title.size", "24"), ("type.subtitle.size", "14"), ("type.value.size", "38"), ("type.secondary.size", "15"), ("type.axis.size", "12.5"), ("type.legend.size", "14"))),
    };

    public static readonly IReadOnlyDictionary<string, StyleSet> ChartPresets = new Dictionary<string, StyleSet>
    {
        ["minimal"] = new("Minimalista", B(("grid.show", "false"), ("axis.y", "false"), ("line.width", "2"), ("area.fill", "off"))),
        ["detalhado"] = new("Detalhado", B(("marker.show", "true"), ("labels.show", "true"), ("trend.show", "true"))),
        ["suave"] = new("Suave", B(("line.curve", "1"), ("area.fill", "on"), ("area.opacity", ".8"))),
        ["arredondado"] = new("Barras arredondadas", B(("bar.radius", "8"), ("bar.width", ".6"))),
    };

    /// <summary>Keys of a widget that are its content or place, never copied as formatting.</summary>
    public static bool IsFormatting(string key) => key != WidgetBodiesKeys.Content && !key.StartsWith("data.", StringComparison.Ordinal);

    /// <summary>What the widget inherits: everything above its own values.</summary>
    public static ImmutableSortedDictionary<string, string> Inherited(DashboardLayout layout, WidgetPlacement widget) =>
        Bag.Merge(DashboardThemes.GetValueOrDefault(layout.Theme)?.Style, layout.Style,
            CardPresets.GetValueOrDefault(widget.Style.GetValueOrDefault(CardPreset, ""))?.Style,
            TypePresets.GetValueOrDefault(widget.Style.GetValueOrDefault(TypePreset, ""))?.Style,
            ChartPresets.GetValueOrDefault(widget.Style.GetValueOrDefault(ChartPreset, ""))?.Style);

    public static ImmutableSortedDictionary<string, string> Resolve(DashboardLayout layout, WidgetPlacement widget) =>
        Bag.Merge(Inherited(layout, widget), widget.Style);

    /// <summary>Colour of series <paramref name="index"/>: its own colour, then the palette, then the screen's.</summary>
    public static string? SeriesColor(IReadOnlyDictionary<string, string> style, int index)
    {
        if (style.TryGetValue($"series.{index}.color", out var own)) return own;
        if (style.TryGetValue("chart.palette", out var id) && id != "financeapp" && Palettes.TryGetValue(id, out var palette)) return palette.Colors[index % palette.Colors.Length];
        return null;
    }
}
