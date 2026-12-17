namespace FinanceApp.Desktop.Studio.Model;

public enum EditorKind { Slider, Toggle, Choice, Color, Text, Font }

public sealed record Option(string Value, string Label);

/// <summary>One configurable property: its key in the style bag, how it is edited and what it applies to.</summary>
public sealed record PropertyDef(string Key, string Label, EditorKind Editor)
{
    public double Min { get; init; }
    public double Max { get; init; } = 1;
    public double Step { get; init; } = 1;
    public string Unit { get; init; } = "";
    public IReadOnlyList<Option> Options { get; init; } = [];
    /// <summary>Value shown when nothing sets it: what the FinanceApp design does.</summary>
    public string Default { get; init; } = "";
    public string? Help { get; init; }
}

/// <summary>A group of the inspector, shown only for the widgets it applies to.</summary>
public sealed record PropertyGroup(string Name, IReadOnlyList<PropertyDef> Properties);

/// <summary>
/// The properties of every kind of widget. Keys are stored in layouts: never rename one. Only properties that the
/// widget can really show are offered: a KPI has no axes, a text has no series.
/// </summary>
public static class PropertySchema
{
    public const string Layout = "Layout", Typography = "Tipografia", Look = "Aparência", Chart = "Gráfico", Kpi = "Indicador", Table = "Tabela", Text = "Texto";

    private static Option O(string value, string label) => new(value, label);

    public static readonly IReadOnlyList<Option> Fonts =
        [O("text", "FinanceApp Texto"), O("display", "FinanceApp Display"), O("segoe", "Segoe UI Variable"), O("serif", "Georgia"), O("mono", "Cascadia Mono")];

    public static readonly IReadOnlyList<Option> Weights = [O("300", "Leve"), O("400", "Regular"), O("500", "Médio"), O("600", "Seminegrito"), O("700", "Negrito")];

    /// <summary>Text roles of a widget, in the order the inspector lists them.</summary>
    public static IReadOnlyList<Option> Roles(WidgetShape shape) => shape switch
    {
        WidgetShape.Kpi => [O("title", "Título"), O("value", "Valor principal"), O("secondary", "Valor secundário")],
        WidgetShape.LineChart or WidgetShape.BarChart => [O("title", "Título"), O("subtitle", "Subtítulo"), O("legend", "Legenda"), O("axis", "Eixos"), O("labels", "Rótulos de dados"), O("aux", "Textos auxiliares")],
        WidgetShape.Table => [O("title", "Título"), O("subtitle", "Subtítulo"), O("header", "Cabeçalhos"), O("secondary", "Células"), O("aux", "Textos auxiliares")],
        WidgetShape.Summary => [O("title", "Título"), O("subtitle", "Subtítulo"), O("secondary", "Valores"), O("aux", "Textos auxiliares")],
        _ => [O("title", "Texto")]
    };

    /// <summary>Properties of one text role. Keys: type.&lt;role&gt;.&lt;property&gt;.</summary>
    public static IReadOnlyList<PropertyDef> TextRole(string role) =>
    [
        new($"type.{role}.visible", "Visível", EditorKind.Toggle) { Default = "true" },
        new($"type.{role}.font", "Família", EditorKind.Font) { Options = Fonts, Default = "text" },
        new($"type.{role}.size", "Tamanho", EditorKind.Slider) { Min = 8, Max = 64, Step = .5, Unit = "px" },
        new($"type.{role}.weight", "Peso", EditorKind.Choice) { Options = Weights },
        new($"type.{role}.color", "Cor", EditorKind.Color),
        new($"type.{role}.opacity", "Opacidade", EditorKind.Slider) { Min = .1, Max = 1, Step = .05, Default = "1" },
        new($"type.{role}.align", "Alinhamento", EditorKind.Choice) { Options = [O("left", "Esquerda"), O("center", "Centro"), O("right", "Direita")], Default = "left" },
        new($"type.{role}.spacing", "Espaçamento entre caracteres", EditorKind.Slider) { Min = -50, Max = 300, Step = 10, Default = "0" },
    ];

    public static IReadOnlyList<PropertyGroup> For(WidgetKind kind)
    {
        var groups = new List<PropertyGroup>
        {
            new(Layout,
            [
                new("layout.ratio", "Proporção ao redimensionar", EditorKind.Choice) { Options = [O("free", "Livre"), O("locked", "Travada")], Default = "free" },
                new("layout.responsive", "Em janelas estreitas", EditorKind.Choice) { Options = [O("proportional", "Proporcional"), O("full", "Linha inteira")], Default = "proportional", Help = "Linha inteira: abaixo de 1100 px o widget ocupa toda a largura." },
                new("layout.valign", "Alinhamento vertical", EditorKind.Choice) { Options = [O("stretch", "Preencher"), O("top", "Topo"), O("center", "Centro"), O("bottom", "Base")], Default = "stretch" },
                new("layout.margin", "Margem", EditorKind.Slider) { Min = 0, Max = 32, Unit = "px", Default = "0" },
                new("card.padding", "Padding interno", EditorKind.Slider) { Min = 0, Max = 40, Unit = "px" },
                new("card.spacing", "Espaço entre elementos", EditorKind.Slider) { Min = 0, Max = 32, Unit = "px" },
            ])
        };
        if (kind.Id != "text.divider")
            groups.Add(new(Look,
            [
                new("card.material", "Material", EditorKind.Choice) { Options = [O("card", "Cartão"), O("plum", "Plum"), O("paper", "Papel"), O("inset", "Rebaixado"), O("glass", "Vidro"), O("none", "Sem fundo")] },
                new("card.background", "Cor de fundo", EditorKind.Color),
                new("card.opacity", "Transparência do fundo", EditorKind.Slider) { Min = 0, Max = 1, Step = .05, Default = "1" },
                new("card.gradient", "Gradiente", EditorKind.Choice) { Options = [O("none", "Nenhum"), O("vertical", "Vertical"), O("diagonal", "Diagonal"), O("glow", "Brilho")], Default = "none" },
                new("card.border.color", "Cor da borda", EditorKind.Color),
                new("card.border.width", "Espessura da borda", EditorKind.Slider) { Min = 0, Max = 6, Step = .5, Unit = "px" },
                new("card.radius", "Arredondamento", EditorKind.Slider) { Min = 0, Max = 40, Unit = "px" },
                new("card.shadow", "Sombra", EditorKind.Choice) { Options = [O("none", "Nenhuma"), O("soft", "Suave"), O("strong", "Forte")], Default = "none" },
                new("card.elevation", "Elevação", EditorKind.Slider) { Min = 0, Max = 12, Unit = "px", Default = "0" },
            ]));
        if (kind.IsChart)
            groups.Add(new(Chart,
            [
                new("chart.type", "Tipo de visualização", EditorKind.Choice) { Options = [O("line", "Linhas"), O("bar", "Barras")], Default = kind.Shape == WidgetShape.BarChart ? "bar" : "line", Help = "Mesmos dados, outra forma." },
                new("chart.palette", "Paleta", EditorKind.Choice) { Options = StyleCatalog.Palettes.Select(x => O(x.Key, x.Value.Name)).ToList(), Default = "financeapp" },
                new("series.0.color", "Cor da série 1", EditorKind.Color),
                new("series.1.color", "Cor da série 2", EditorKind.Color),
                new("series.2.color", "Cor da série 3", EditorKind.Color),
                new("series.3.color", "Cor da série 4", EditorKind.Color),
                new("series.opacity", "Opacidade das séries", EditorKind.Slider) { Min = .2, Max = 1, Step = .05, Default = "1" },
                new("line.width", "Espessura da linha", EditorKind.Slider) { Min = 1, Max = 6, Step = .5, Unit = "px", Default = "3" },
                new("line.style", "Estilo da linha", EditorKind.Choice) { Options = [O("solid", "Contínua"), O("dash", "Tracejada"), O("dot", "Pontilhada")], Default = "solid" },
                new("line.curve", "Curvatura", EditorKind.Slider) { Min = 0, Max = 1, Step = .1, Default = "0" },
                new("marker.show", "Marcadores", EditorKind.Toggle) { Default = "false" },
                new("marker.size", "Tamanho dos marcadores", EditorKind.Slider) { Min = 3, Max = 14, Unit = "px", Default = "7" },
                new("area.fill", "Preenchimento de área", EditorKind.Choice) { Options = [O("auto", "Como no design"), O("on", "Ligado"), O("off", "Desligado")], Default = "auto" },
                new("area.opacity", "Opacidade da área", EditorKind.Slider) { Min = 0, Max = 1.5, Step = .05, Default = "1" },
                new("area.gradient", "Área em gradiente", EditorKind.Toggle) { Default = "true" },
                new("bar.width", "Largura das barras", EditorKind.Slider) { Min = .2, Max = 1, Step = .02, Default = ".74" },
                new("bar.gap", "Espaço entre barras", EditorKind.Slider) { Min = 0, Max = 10, Unit = "px", Default = "2" },
                new("bar.radius", "Arredondamento das barras", EditorKind.Slider) { Min = 0, Max = 10, Unit = "px", Default = "3" },
                new("grid.show", "Linhas de grade", EditorKind.Toggle) { Default = "true" },
                new("axis.x", "Eixo horizontal", EditorKind.Toggle) { Default = "true" },
                new("axis.y", "Eixo vertical", EditorKind.Toggle) { Default = "true" },
                new("axis.zero", "Escala a partir do zero", EditorKind.Toggle) { Default = "false" },
                new("legend.show", "Legenda", EditorKind.Toggle) { Default = "true" },
                new("legend.position", "Posição da legenda", EditorKind.Choice) { Options = [O("top", "Acima"), O("bottom", "Abaixo")], Default = "top" },
                new("labels.show", "Rótulos de dados", EditorKind.Toggle) { Default = "false", Help = "Valores da primeira série, no formato do eixo." },
                new("tooltip.show", "Tooltips", EditorKind.Toggle) { Default = "true" },
                new("ref.mode", "Linha de referência", EditorKind.Choice) { Options = [O("none", "Nenhuma"), O("zero", "Zero"), O("average", "Média"), O("value", "Valor")], Default = "none" },
                new("ref.value", "Valor de referência", EditorKind.Text) { Help = "Na unidade do eixo: 0,05 é 5 %; 100000 é R$ 100 mil." },
                new("trend.show", "Linha de tendência", EditorKind.Toggle) { Default = "false", Help = "Ajuste linear da primeira série." },
            ]));
        if (kind.Shape == WidgetShape.Kpi)
            groups.Add(new(Kpi,
            [
                new("kpi.icon", "Ícone", EditorKind.Choice) { Options = [O("none", "Nenhum"), O("trend", "Tendência"), O("chart", "Gráfico"), O("target", "Alvo"), O("star", "Destaque"), O("shield", "Proteção")], Default = "none" },
                new("kpi.trend", "Indicador de tendência", EditorKind.Toggle) { Default = "false", Help = "Seta para cima ou para baixo pelo sinal do valor." },
                new("kpi.colorize", "Formatação condicional", EditorKind.Toggle) { Default = "false", Help = "Colore o valor pelo sinal: positivo, negativo ou neutro." },
                new("kpi.positive", "Cor positiva", EditorKind.Color),
                new("kpi.negative", "Cor negativa", EditorKind.Color),
                new("kpi.neutral", "Cor neutra", EditorKind.Color),
                new("kpi.spark", "Sparkline", EditorKind.Toggle) { Default = "false", Help = "Série mensal do indicador, quando a tela a fornece." },
            ]));
        if (kind.Shape == WidgetShape.Table)
            groups.Add(new(Table,
            [
                new("table.rowheight", "Altura das linhas", EditorKind.Slider) { Min = 24, Max = 60, Unit = "px", Default = "34" },
                new("table.stripes", "Linhas alternadas", EditorKind.Toggle) { Default = "true" },
                new("table.stripecolor", "Cor alternada", EditorKind.Color),
                new("table.separators", "Separadores", EditorKind.Toggle) { Default = "false" },
                new("table.rows", "Registros visíveis", EditorKind.Slider) { Min = 0, Max = 20, Default = "0", Help = "0 mostra todos." },
                new("table.hidecols", "Colunas ocultas", EditorKind.Text) { Help = "Números das colunas, separados por vírgula (1 é a primeira)." },
                new("table.widths", "Largura das colunas", EditorKind.Text) { Help = "Pesos por coluna, separados por vírgula, por exemplo 2, 1, 1." },
            ]));
        if (kind.Shape == WidgetShape.Text && kind.Id != "text.divider")
            groups.Add(new(Text, [new(WidgetBodiesKeys.Content, "Conteúdo", EditorKind.Text)]));
        return groups;
    }
}

public static class WidgetBodiesKeys
{
    public const string Content = "text.content";
}
