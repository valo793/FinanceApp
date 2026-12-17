namespace FinanceApp.Desktop.Studio.Model;

/// <summary>What a widget is made of; decides which properties apply to it.</summary>
public enum WidgetShape
{
    Kpi,
    LineChart,
    BarChart,
    /// <summary>Card with rows of figures and notes.</summary>
    Summary,
    Table,
    Text
}

/// <summary>
/// A kind of widget the person can place. Built from a card of an analytics screen (<see cref="Source"/>), whose
/// data and calculations it reuses as they are, or a text element with no data.
/// </summary>
public sealed record WidgetKind(
    string Id, string Name, string Category, string Description, WidgetShape Shape, string? Source,
    int DefaultW, int DefaultH, int MinW, int MinH)
{
    public bool IsChart => Shape is WidgetShape.LineChart or WidgetShape.BarChart;
}

/// <summary>Analytics screens that host a dashboard studio.</summary>
public static class Screens
{
    public const string Overview = "overview", Projections = "projections", Performance = "performance", Comparison = "comparison", Watchlist = "watchlist";

    public static string Name(string screen) => screen switch
    {
        Overview => "Visão geral",
        Projections => "Projeções",
        Performance => "Performance",
        Comparison => "Comparativos",
        Watchlist => "Watchlist",
        _ => screen
    };
}

/// <summary>The registry of widget kinds. Ids are stored in layouts: never rename one.</summary>
public static class WidgetCatalog
{
    public const string Patrimonio = "Patrimônio", ReceitasDespesas = "Receitas e despesas", FluxoCaixa = "Fluxo de caixa", Investimentos = "Investimentos",
        Rentabilidade = "Rentabilidade", Benchmarks = "Benchmarks", Riscos = "Riscos", Watchlist = "Watchlist", Projecoes = "Projeções e metas",
        Tabelas = "Tabelas e rankings", Textos = "Elementos textuais";

    public static readonly IReadOnlyList<string> Categories =
        [Patrimonio, ReceitasDespesas, FluxoCaixa, Investimentos, Rentabilidade, Benchmarks, Riscos, Watchlist, Projecoes, Tabelas, Textos];

    private static WidgetKind Kpi(string source, string id, string name, string category, string description) =>
        new($"{source}.{id}", name, category, description, WidgetShape.Kpi, source, 12, 17, 7, 12);

    private static WidgetKind Chart(string source, string id, string name, string category, string description, WidgetShape shape = WidgetShape.LineChart, int w = 31) =>
        new($"{source}.{id}", name, category, description, shape, source, w, 45, 12, 26);

    private static WidgetKind Card(string source, string id, string name, string category, string description, WidgetShape shape = WidgetShape.Summary, int w = 17) =>
        new($"{source}.{id}", name, category, description, shape, source, w, 36, 10, 20);

    public static readonly IReadOnlyList<WidgetKind> All =
    [
        Kpi(Screens.Overview, "kpi.worth", "Patrimônio total", Patrimonio, "Patrimônio de hoje, com caixa e valor investido."),
        Kpi(Screens.Overview, "kpi.contributions", "Aportes líquidos", Patrimonio, "Dinheiro novo que entrou nos investimentos no período, sem transferências internas."),
        Kpi(Screens.Overview, "kpi.gain", "Ganho líquido", Rentabilidade, "Ganho dos investimentos no período, descontados os custos."),
        Kpi(Screens.Overview, "kpi.real", "Retorno real líquido", Rentabilidade, "Retorno do período acima da inflação."),
        Chart(Screens.Overview, "chart.worth", "Evolução patrimonial", Patrimonio, "Patrimônio e capital líquido acumulado mês a mês."),
        Card(Screens.Overview, "card.month", "Resultado do mês", ReceitasDespesas, "Receitas, despesas, aportes e ganho do mês corrente."),
        Chart(Screens.Overview, "chart.gains", "Ganhos mensais", Rentabilidade, "Ganho líquido dos investimentos em cada mês.", WidgetShape.BarChart, 17),
        Chart(Screens.Overview, "chart.cash", "Fluxo de caixa", FluxoCaixa, "Receitas e despesas mensais, sem transferências internas.", WidgetShape.BarChart, 17),
        Card(Screens.Overview, "table.movers", "Quem moveu a carteira", Tabelas, "Ativos que mais contribuíram para o resultado do mês.", WidgetShape.Table, 14),

        Kpi(Screens.Projections, "kpi.start", "Patrimônio de partida", Projecoes, "Ponto de partida da simulação."),
        Kpi(Screens.Projections, "kpi.target", "Meta", Projecoes, "Valor da meta em reais de hoje."),
        Kpi(Screens.Projections, "kpi.contribution", "Aporte mensal", Projecoes, "Aporte considerado na simulação."),
        Kpi(Screens.Projections, "kpi.minimum", "Aporte mínimo", Projecoes, "Aporte necessário para chegar à meta no prazo."),
        Chart(Screens.Projections, "chart.path", "Trajetória até a meta", Projecoes, "Patrimônio futuro nos três cenários, em reais de hoje."),
        Card(Screens.Projections, "card.goal", "Meta e renda passiva", Projecoes, "Meta, prazo e renda passiva estimada."),
        Card(Screens.Projections, "card.scenarios", "Três cenários", Projecoes, "Retorno e renda de cada cenário.", w: 34),
        Card(Screens.Projections, "card.premises", "Premissas do modelo", Textos, "Premissas da simulação.", w: 14),

        Kpi(Screens.Performance, "kpi.month", "Ganho do mês", Rentabilidade, "Ganho líquido da carteira no mês corrente."),
        Kpi(Screens.Performance, "kpi.period", "Ganho acumulado", Rentabilidade, "Ganho líquido no período escolhido."),
        Kpi(Screens.Performance, "kpi.realized", "Realizados", Investimentos, "Proventos e posições encerradas."),
        Kpi(Screens.Performance, "kpi.unrealized", "Não realizados", Investimentos, "Variação das posições abertas."),
        Chart(Screens.Performance, "chart.assets", "Rentabilidade por ativo", Rentabilidade, "Rentabilidade ou ganho da carteira e dos maiores ativos, mês a mês."),
        Card(Screens.Performance, "card.shares", "Distribuição dos ganhos", Investimentos, "Resultado líquido por classe de ativo."),
        Card(Screens.Performance, "table.heat", "Mapa de rentabilidade", Tabelas, "Retorno mensal de cada ativo.", WidgetShape.Table, 25),
        Card(Screens.Performance, "table.ranking", "Ranking de rendimentos", Tabelas, "Ativos ordenados pelo resultado do período.", WidgetShape.Table, 23),

        Kpi(Screens.Comparison, "kpi.portfolio", "Carteira", Benchmarks, "Retorno líquido da carteira."),
        Kpi(Screens.Comparison, "kpi.cdi", "CDI", Benchmarks, "Retorno do CDI no mesmo período."),
        Kpi(Screens.Comparison, "kpi.excess", "Excedente", Benchmarks, "Diferença entre a carteira e o CDI."),
        Kpi(Screens.Comparison, "kpi.real", "Retorno real", Benchmarks, "Retorno da carteira acima da inflação."),
        Chart(Screens.Comparison, "chart.benchmarks", "Carteira e referências", Benchmarks, "Carteira frente às referências escolhidas."),
        Card(Screens.Comparison, "table.assets", "Carteira frente ao CDI", Tabelas, "Ativos acima e abaixo do CDI.", WidgetShape.Table),
        Chart(Screens.Comparison, "chart.monthly", "Mês a mês frente ao CDI", Benchmarks, "Retorno mensal da carteira e do CDI.", WidgetShape.BarChart, 25),
        Card(Screens.Comparison, "card.score", "Placar de referências", Benchmarks, "Diferença acumulada versus cada referência.", w: 23),

        Kpi(Screens.Watchlist, "kpi.followed", "Ativos acompanhados", Watchlist, "Quantidade de ativos na Watchlist."),
        Kpi(Screens.Watchlist, "kpi.useful", "Com histórico útil", Watchlist, "Ativos com pregões suficientes para avaliar."),
        Kpi(Screens.Watchlist, "kpi.alerts", "Alertas para revisão", Riscos, "Sinais para pesquisa, não de compra."),
        Kpi(Screens.Watchlist, "kpi.short", "Histórico insuficiente", Riscos, "Ativos fora do ranking automático."),
        Chart(Screens.Watchlist, "chart.price", "Preço e médias", Watchlist, "Fechamento e médias móveis do ativo escolhido."),
        Card(Screens.Watchlist, "card.alerts", "Alertas para investigar", Riscos, "Gatilhos contextuais, não ordens."),
        Card(Screens.Watchlist, "table.ranking", "Ranking da Watchlist", Tabelas, "Prioridade de pesquisa por evidência.", WidgetShape.Table, 34),
        Card(Screens.Watchlist, "card.guide", "O que valida um alerta?", Textos, "Roteiro para avaliar um alerta.", w: 14),

        new("text.title", "Título", Textos, "Um título para separar seções do dashboard.", WidgetShape.Text, null, 48, 7, 6, 5),
        new("text.note", "Texto", Textos, "Uma nota ou explicação em texto livre.", WidgetShape.Text, null, 16, 12, 6, 6),
        new("text.divider", "Divisor", Textos, "Uma linha para separar grupos de widgets.", WidgetShape.Text, null, 48, 3, 4, 2),
    ];

    private static readonly Dictionary<string, WidgetKind> ById = All.ToDictionary(x => x.Id);

    public static WidgetKind? Find(string id) => ById.GetValueOrDefault(id);
}
