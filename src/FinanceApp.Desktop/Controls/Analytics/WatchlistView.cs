using FinanceApp.Contracts.Analytics;
using FinanceApp.Contracts.Investments;
using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Studio;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>Investimentos · Watchlist. Prices stay in the currency of each asset; nothing here is part of the net worth.</summary>
public sealed partial class WatchlistView : AnalyticsView
{
    private const string Eyebrow = "FILTRO / WATCHLIST";

    private readonly FilterPill<int> _period;
    private readonly FilterPill<string?> _type;
    private readonly FilterPill<Guid?> _asset;
    private readonly KpiCard _followed = new("watchlist.followed", "FaPlumCard"), _useful = new("watchlist.useful"), _alerts = new("watchlist.alerts"), _short = new("watchlist.short");
    private readonly TrendChart _chart = new() { MinHeight = 210 };
    private readonly SectionCard _chartCard = new("", height: 328), _alertsCard = new("Alertas para investigar", "Gatilhos contextuais · não são ordens", height: 328),
        _rankingCard = new("Ranking da Watchlist", "Prioridade de pesquisa por evidência e contexto · não por tamanho da queda"),
        _guideCard = new("O que valida um alerta?", "Um recuo de preço, sozinho, não basta.");
    private WatchlistAnalyticsDto? _data;

    public WatchlistView()
    {
        _period = Periods.Pill(Eyebrow, () => _ = LoadAsync());
        _type = new(Eyebrow, "Classe", "Todas", null, Refresh);
        _asset = new(Eyebrow, "Ativo", "Primeiro do ranking", null, Refresh);
        SetFilters([_period.Element, _type.Element, _asset.Element]);
    }

    /// <summary>Opens the editing options of an asset. Set by the page, which owns those flows.</summary>
    public Action<Guid>? Manage { get; set; }

    /// <summary>Context menu of an asset.</summary>
    public Func<Guid, FlyoutBase?>? Menu { get; set; }

    public override string Screen => Screens.Watchlist;

    internal override IReadOnlyDictionary<string, string> FilterState
    {
        get
        {
            var state = new Dictionary<string, string> { ["data.period"] = _period.Saved ?? "12" };
            if (_type.Saved is { } type) state["data.type"] = type;
            if (_asset.Saved is { } asset) state["data.asset"] = asset;
            return state;
        }
    }

    internal override void LoadFilters(IReadOnlyDictionary<string, string> state)
    {
        _period.Load(state.GetValueOrDefault("data.period") ?? "12");
        _type.Load(state.GetValueOrDefault("data.type"));
        _asset.Load(state.GetValueOrDefault("data.asset"));
    }

    private protected override IReadOnlyList<StudioWidget[]> Build()
    {
        _guideCard.Body = Parts.Stack(11,
            Parts.Text("01  Confirmar série, liquidez e volatilidade", "FaBodyText", 14.5),
            Parts.Text("02  Ler tendência, médias e fundamentos", "FaBodyText", 14.5),
            Parts.Text("03  Relacionar o risco ao prazo da meta", "FaBodyText", 14.5),
            Parts.Text("SEM DADOS SUFICIENTES: NÃO RANQUEAR.", "FaMicroText"));
        return
        [
            [Widget("kpi.followed", _followed), Widget("kpi.useful", _useful), Widget("kpi.alerts", _alerts), Widget("kpi.short", _short)],
            [Widget("chart.price", _chartCard, 845, _chart), Widget("card.alerts", _alertsCard, 482)],
            [Widget("table.ranking", _rankingCard, 933), Widget("card.guide", _guideCard, 394)]
        ];
    }

    protected override async Task FetchAsync(CancellationToken cancellationToken)
    {
        var data = await Api.GetWatchlistAnalyticsAsync(_period.Value, cancellationToken);
        _type.SetOptions([new("Todas", null), .. data.Assets.Select(x => x.AssetType).Distinct().Order().Select(x => new FilterOption<string?>(AnalyticsText.AssetType(x), x))]);
        _data = data;
        IsEmpty = data.Assets.Count == 0;
    }

    protected override void Render()
    {
        if (_data is not { } data) return;
        var assets = data.Assets.Where(x => _type.Value is null || x.AssetType == _type.Value).ToList();
        _asset.SetOptions([new("Primeiro do ranking", null), .. assets.Select(x => new FilterOption<Guid?>(x.Name, x.InvestmentId, AnalyticsText.AssetType(x.AssetType)))]);
        var ranked = assets.Count(x => x.Rank is not null);
        _followed.Show("Ativos acompanhados", $"{assets.Count:00}", "Não compõem o patrimônio");
        _useful.Show("Com histórico útil", $"{ranked:00}", $"Pelo menos {data.MinimumSessions} pregões");
        _alerts.Show("Alertas para revisão", $"{assets.Sum(x => x.Alerts.Count):00}", "Sinais para pesquisa, não de compra");
        _short.Show("Histórico insuficiente", $"{assets.Count - ranked:00}", "Fora do ranking automático");
        RenderChart(assets);
        RenderAlerts(assets);
        RenderRanking(assets);
        Footnote(Parts.Warnings(data.Warnings));
    }

    private void RenderChart(List<WatchlistAssetDto> assets)
    {
        var asset = assets.FirstOrDefault(x => x.InvestmentId == _asset.Value) ?? assets.FirstOrDefault();
        _chartCard.Title(asset is null ? "Evolução histórica" : $"{asset.Name} · evolução histórica", "Preço de fechamento mensal · médias móveis por pregão");
        if (asset is null || asset.Months.Count < 2)
        {
            _chartCard.Body = Nothing(asset is null ? "Nenhum ativo acompanhado nesta classe." : $"{asset.Name} tem {asset.Sessions} pregões registrados. O gráfico aparece com dois meses de histórico.");
            return;
        }

        var months = asset.Months;
        IReadOnlyList<double?> Values(Func<WatchlistPointDto, decimal?> pick) => months.Select(x => (double?)pick(x)).ToList();
        string Price(decimal? value) => value is { } x ? AnalyticsText.Price(x, asset.CurrencyCode) : AnalyticsText.Missing;
        ChartSeries[] series =
        [
            new("Fechamento", "FaPinkBrush", Values(x => x.Close), Fill: ChartFill.ToAxis), new("MM 50", "FaVioletBrush", Values(x => x.Average50)),
            new("MM 200", "FaBlueBrush", Values(x => x.Average200), Dashed: true)
        ];
        _chartCard.Body = ChartWithLegend(_chart, series);
        _chart.Show(new ChartData(months.Select(x => AnalyticsText.Month(x.Date, year: months.Count > 12)).ToList(), series, x => AnalyticsText.AxisMoney(x),
            i => ($"{AnalyticsText.MonthYear(months[i].Date)} · {asset.Name.ToUpperInvariant()}", $"Fechamento {Price(months[i].Close)} · MM 50 {Price(months[i].Average50)} · MM 200 {Price(months[i].Average200)}."),
            IncludeZero: false, $"{asset.Name}: último fechamento de {Price(months[^1].Close)}"), $"watchlist.{asset.InvestmentId}");
    }

    private void RenderAlerts(List<WatchlistAssetDto> assets)
    {
        const int shown = 3;
        var alerts = assets.SelectMany(asset => asset.Alerts.Select(alert => (asset, alert))).ToList();
        if (alerts.Count == 0)
        {
            _alertsCard.Body = Nothing("Nenhum alerta agora. Preço fora da faixa do período e cruzamento de médias aparecem aqui.");
            return;
        }

        var body = Parts.Stack(10);
        foreach (var (asset, alert) in alerts.Take(shown))
        {
            string value = AnalyticsText.Price(alert.Value, asset.CurrencyCode), reference = AnalyticsText.Price(alert.Reference, asset.CurrencyCode);
            var (title, text, brush) = alert.Code switch
            {
                "above_range" => ("PREÇO ACIMA DA FAIXA", $"Fechamento em {value}, acima da máxima anterior de {reference}. Procure o motivo da alta.", "FaAmberBrush"),
                "below_range" => ("PREÇO ABAIXO DA FAIXA", $"Fechamento em {value}, abaixo da mínima anterior de {reference}. Procure o motivo da queda.", "FaSoftBrush"),
                "averages_crossed_up" => ("MÉDIAS CRUZARAM PARA CIMA", $"MM 50 em {value} passou a MM 200 em {reference}. Confirme com fundamentos.", "FaGreenBrush"),
                _ => ("MÉDIAS CRUZARAM PARA BAIXO", $"MM 50 em {value} ficou abaixo da MM 200 em {reference}. Confirme com fundamentos.", "FaSoftBrush")
            };
            body.Children.Add(Parts.Note($"{asset.Name.ToUpperInvariant()} · {title}", text, brush));
        }
        if (alerts.Count > shown) body.Children.Add(Parts.Text($"Mais {alerts.Count - shown} no detalhe de cada ativo.", "FaMicroText"));
        _alertsCard.Body = body;
    }

    private void RenderRanking(List<WatchlistAssetDto> assets)
    {
        if (assets.Count == 0)
        {
            _rankingCard.Body = Nothing("Nenhum ativo acompanhado nesta classe.");
            return;
        }

        var table = new DataTable(("ATIVO", 1.9), ("ÚLTIMO PREÇO", 1.15), ("VS. MÁX.¹", .9), ("DRAWDOWN MÁX.", 1.1), ("VOL. A.A.", .8), ("TENDÊNCIA", .95), ("DETALHE", .65));
        foreach (var asset in assets)
        {
            var x = asset.Indicators;
            var row = table.Add($"{asset.Name}. Ver detalhe", () => _ = ShowAssetAsync(asset),
                ($"{(asset.Rank is { } rank ? rank.ToString("00") : AnalyticsText.Missing)}  {asset.Name}", "FaInkBrush"),
                (asset.Months.Count > 0 ? AnalyticsText.Price(asset.Months[^1].Close, asset.CurrencyCode) : AnalyticsText.Missing, "FaInkBrush"),
                (AnalyticsText.Percent(x?.DistanceFromHigh, 1), "FaMutedBrush"), (AnalyticsText.Percent(x?.MaxDrawdown, 1), x is null ? "FaMutedBrush" : "FaSoftBrush"),
                (AnalyticsText.Percent(x?.YearlyVolatility, 1), "FaMutedBrush"), Trend(x?.Trend), ("Ver ›", "FaMutedBrush"));
            row.ContextRequested += (_, e) =>
            {
                if (Menu?.Invoke(asset.InvestmentId) is not { } menu) return;
                e.Handled = true;
                menu.ShowAt(row, new FlyoutShowOptions { Position = e.TryGetPosition(row, out var point) ? point : null });
            };
        }
        _rankingCard.Body = Parts.Stack(8, table.Element, Parts.Text("¹ Distância da maior cotação no período. Drawdown máximo mede a pior queda de pico a vale.", "FaMicroText"));
    }

    private static (string, string) Trend(string? trend) => trend switch
    {
        "up" => ("Alta", "FaGreenBrush"),
        "down" => ("Baixa", "FaSoftBrush"),
        "sideways" => ("Lateral", "FaMutedBrush"),
        _ => ("Sem base", "FaMutedBrush")
    };

    private async Task ShowAssetAsync(WatchlistAssetDto asset)
    {
        string Price(decimal value) => AnalyticsText.Price(value, asset.CurrencyCode);
        List<DetailLine> lines = asset.Indicators is { } x
            ?
            [
                new("Último fechamento", Price(x.LastClose)), new("MM 50 / MM 200", $"{Price(x.Average50)} / {Price(x.Average200)}"),
                new("Distância da máxima", AnalyticsText.Percent(x.DistanceFromHigh, 1)),
                new("Drawdown máx. / Vol. a.a.", $"{AnalyticsText.Percent(x.MaxDrawdown, 1)} / {AnalyticsText.Percent(x.YearlyVolatility, 1)}"),
                new("Tendência", Trend(x.Trend).Item1, Trend(x.Trend).Item2)
            ]
            : [new("Série disponível", $"{asset.Sessions} pregões"), new("Mínimo para avaliar", $"{_data!.MinimumSessions} pregões")];
        var manage = await Details.ShowAsync(this, "WATCHLIST / DETALHE", asset.Name,
            asset.Rank is { } rank ? $"{AnalyticsText.AssetType(asset.AssetType)} · prioridade de pesquisa {rank:00}" : $"{AnalyticsText.AssetType(asset.AssetType)} · histórico insuficiente", lines,
            asset.Rank is null ? "Sem avaliação automática. Reúna mais dados antes de comparar." : "Indicadores mostram o passado do preço. Confirme fundamentos, liquidez e renda antes de decidir.",
            action: "Gerenciar ativo",
            chart: new AssetChart(new InvestmentDto { Id = asset.InvestmentId, Name = asset.Name, CurrencyCode = asset.CurrencyCode, IsWatchlist = true }, _period.Value, hide: false));
        if (manage) Manage?.Invoke(asset.InvestmentId);
    }
}
