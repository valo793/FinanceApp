using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Studio;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>Investimentos · Performance.</summary>
public sealed partial class PerformanceView : AnalyticsView
{
    /// <summary>Text of the API for an asset without a linked account.</summary>
    private const string WithoutInstitution = "Sem custódia vinculada";
    private const int MaxLines = 4, MaxHeatRows = 7, HeatMonths = 12;
    private const double RankingHeight = 208; // the card ends level with a full heat map
    private static readonly string[] AssetBrushes = ["FaBlueBrush", "FaVioletBrush", "FaAmberBrush", "FaGreenBrush"];

    private readonly PortfolioFilters _filters;
    private readonly Segmented _unit, _span, _basis;
    private readonly KpiCard _month = new("performance.month", "FaPlumCard"), _period = new("performance.period"),
        _realized = new("performance.realized"), _unrealized = new("performance.unrealized");
    private readonly TrendChart _chart = new() { MinHeight = 210 };
    private readonly SectionCard _chartCard = new("", height: 328), _sharesCard = new("", height: 328), _heatCard = new(""), _rankingCard = new("");
    private readonly Dictionary<Guid, string> _brushes = [];
    private PortfolioPerformanceDto? _data;

    public PerformanceView()
    {
        _filters = new PortfolioFilters(() => _ = LoadAsync());
        _unit = new Segmented("R$", "%", 1, Refresh);
        _span = new Segmented("Mensal", "Acumulado", 0, Refresh);
        _basis = new Segmented("Nominal", "Real", 0, Refresh);
        SetFilters(_filters.Elements, [_unit.Element, _span.Element, _basis.Element]);
    }

    private bool InMoney => _unit.SelectedIndex == 0;
    private bool Cumulative => _span.SelectedIndex == 1;
    private bool Real => _basis.SelectedIndex == 1;

    public override string Screen => Screens.Performance;

    internal override IReadOnlyDictionary<string, string> FilterState
    {
        get
        {
            var state = new Dictionary<string, string>();
            _filters.Save(state);
            state["data.unit"] = _unit.SelectedIndex.ToString();
            state["data.span"] = _span.SelectedIndex.ToString();
            state["data.basis"] = _basis.SelectedIndex.ToString();
            return state;
        }
    }

    internal override void LoadFilters(IReadOnlyDictionary<string, string> state)
    {
        _filters.Load(state);
        _unit.Set(state.GetValueOrDefault("data.unit") == "0" ? 0 : 1);
        _span.Set(state.GetValueOrDefault("data.span") == "1" ? 1 : 0);
        _basis.Set(state.GetValueOrDefault("data.basis") == "1" ? 1 : 0);
    }

    internal override IReadOnlyCollection<string> PresentationKeys => ["data.unit", "data.span", "data.basis"];

    private protected override IReadOnlyList<StudioWidget[]> Build() =>
    [
        [Widget("kpi.month", _month), Widget("kpi.period", _period), Widget("kpi.realized", _realized), Widget("kpi.unrealized", _unrealized)],
        [Widget("chart.assets", _chartCard, 845, _chart), Widget("card.shares", _sharesCard, 482)],
        [Widget("table.heat", _heatCard, 690), Widget("table.ranking", _rankingCard, 638)]
    ];

    protected override async Task FetchAsync(CancellationToken cancellationToken)
    {
        var data = await Api.GetPerformanceAsync(_filters.Query, cancellationToken);
        _filters.SetOptions(data.Filters);
        _data = data;
    }

    private static string Money(decimal value) => AnalyticsText.Money(value, Hide);

    private static string Signed(decimal value) => AnalyticsText.SignedMoney(value, Hide);

    private double? Pick(MonthPointDto x) => (InMoney, Cumulative, Real) switch
    {
        (true, false, _) => (double?)x.NetGain,
        (true, true, _) => (double?)x.CumulativeNetGain,
        (false, false, false) => x.Return,
        (false, false, true) => x.RealReturn,
        (false, true, false) => x.CumulativeReturn,
        (false, true, true) => x.CumulativeRealReturn
    };

    private string Figure(double? value) =>
        value is null ? AnalyticsText.Missing : InMoney ? Signed((decimal)value) : AnalyticsText.SignedPercent(value);

    protected override void Render()
    {
        if (_data is not { } data) return;
        var window = AnalyticsText.Window(_filters.Period.Value, data.Months.Select(x => x.From));
        _month.Series = data.Months.Select(x => (double)(x.NetGain ?? 0)).ToList();
        _period.Series = data.Months.Select(x => (double)(x.CumulativeNetGain ?? 0)).ToList();
        _month.Show($"Ganho de {AnalyticsText.MonthName(data.To)}", Signed(data.CurrentMonth.NetGain), $"{AnalyticsText.SignedPercent(data.CurrentMonth.Return)} líquido no mês");
        _period.Show("Ganho acumulado", Signed(data.Period.NetGain), $"{AnalyticsText.SignedPercent(data.Period.Return)} líquido {window}");
        _realized.Show("Realizados", Signed(data.Period.Realized), "Proventos e posições encerradas");
        _unrealized.Show("Não realizados", Signed(data.Period.Unrealized), "Variação das posições abertas");
        RenderChart(data, window);
        RenderShares(data, window);
        RenderHeat(data);
        RenderRanking(data, window);
        Footnote(Parts.Warnings(data.Warnings));
    }

    /// <summary>An asset keeps its colour while the filters change.</summary>
    private string BrushOf(Guid id, IEnumerable<Guid> shown)
    {
        if (_brushes.TryGetValue(id, out var known)) return known;
        var taken = shown.Where(_brushes.ContainsKey).Select(x => _brushes[x]).ToHashSet();
        return _brushes[id] = AssetBrushes.FirstOrDefault(x => !taken.Contains(x)) ?? AssetBrushes[_brushes.Count % AssetBrushes.Length];
    }

    private void RenderChart(PortfolioPerformanceDto data, string window)
    {
        _chartCard.Title((InMoney, Cumulative) switch
        {
            (true, false) => "Ganho mensal por ativo",
            (true, true) => "Ganho acumulado por ativo",
            (false, false) => "Rentabilidade mensal por ativo",
            _ => "Rentabilidade acumulada por ativo"
        }, InMoney ? "Resultado líquido em reais · valores nominais" : $"Retorno líquido {(Real ? "acima do IPCA" : "nominal")} · TWR da carteira, sem efeito dos aportes");
        if (data.Months.Count == 0 || data.Assets.Count == 0)
        {
            _chartCard.Body = Nothing(_filters.IsFiltered ? "Nenhum resultado para este filtro." : "Registre seu primeiro investimento para acompanhar a rentabilidade.");
            return;
        }

        var months = data.Months;
        var shown = data.Assets.Count == 1 ? [] : data.Assets.OrderByDescending(x => x.Value).Take(MaxLines).ToList();
        var total = data.Assets.Count == 1 ? data.Assets[0].Name : "Carteira";
        List<ChartSeries> series = [new(total, "FaPinkBrush", months.Select(Pick).ToList())];
        foreach (var asset in shown)
        {
            var byMonth = asset.Months.ToDictionary(x => x.From, Pick);
            series.Add(new(asset.Name, BrushOf(asset.InvestmentId, shown.Select(x => x.InvestmentId)), months.Select(x => byMonth.GetValueOrDefault(x.From)).ToList()));
        }

        var rest = data.Assets.Count - shown.Count;
        _chartCard.Body = ChartWithLegend(_chart, series, shown.Count > 0 && rest > 0 ? $"mais {rest} no ranking" : null);
        _chart.Show(new ChartData(months.Select(x => AnalyticsText.Month(x.From, year: months.Count > 12)).ToList(), series,
            x => InMoney ? AnalyticsText.AxisMoney(x, Hide) : AnalyticsText.AxisPercent(x),
            i => ($"{AnalyticsText.MonthYear(months[i].To)} · {Figure(series[0].Values[i])}",
                string.Join(" · ", series.Select(x => $"{x.Name} {Figure(x.Values[i])}")) + (Cumulative ? ". Acumulado no período." : ". Resultado do mês.")),
            IncludeZero: true, $"{total} {window}: {Figure(series[0].Values[^1])}"), "performance.chart");
    }

    private static string BrushOfType(string type) => type switch
    {
        "fund" => "FaPinkBrush",
        "fii" => "FaVioletBrush",
        "stock" => "FaBlueBrush",
        "cdb" => "FaAmberBrush",
        "tesouro" => "FaGreenBrush",
        _ => "FaSoftBrush"
    };

    private void RenderShares(PortfolioPerformanceDto data, string window)
    {
        _sharesCard.Title("Distribuição dos ganhos", $"Resultado líquido {window} · por classe");
        var groups = data.ByAssetType.Where(x => x.NetGain != 0).ToList();
        if (groups.Count == 0)
        {
            _sharesCard.Body = Nothing("Sem ganhos ou perdas no período.");
            return;
        }

        var bar = new Grid { Height = 14, ColumnSpacing = 4 };
        foreach (var group in groups)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(group.Share, .01), GridUnitType.Star) });
            var part = new Border { Background = Parts.Brush(BrushOfType(group.Key)), CornerRadius = new CornerRadius(4), Opacity = group.NetGain < 0 ? .45 : 1 };
            ToolTipService.SetToolTip(part, $"{AnalyticsText.AssetType(group.Key)}: {Signed(group.NetGain)}");
            Grid.SetColumn(part, bar.ColumnDefinitions.Count - 1);
            bar.Children.Add(part);
        }
        AutomationProperties.SetName(bar, "Distribuição dos ganhos por classe");

        var body = Parts.Stack(13, bar);
        foreach (var group in groups.Take(4))
        {
            var dot = Parts.Swatch(Parts.Brush(BrushOfType(group.Key)));
            var row = Parts.Row($"{AnalyticsText.AssetType(group.Key)} · {AnalyticsText.Percent(group.Share, 0)}", Signed(group.NetGain), group.NetGain < 0 ? "FaSoftBrush" : "FaInkBrush");
            body.Children.Add(Parts.Columns(10, (0, dot), (1, row)));
        }
        // A yearly rate taken from a few weeks says nothing: +18% in two weeks would read as +4.800% a.a.
        if (data.YearlyMoneyWeightedReturn is { } yearly && data.Months.Count >= 12)
            body.Children.Add(Parts.Row("Retorno do seu dinheiro (TIR)", $"{AnalyticsText.SignedPercent(yearly)} a.a."));
        else
            body.Children.Add(Parts.Row("Retorno do seu dinheiro (TIR)", "A partir de 12 meses", "FaMutedBrush"));
        body.Children.Add(Parts.Note("BRUTO → LÍQUIDO",
            $"{Money(data.Period.GrossGain)} de ganho bruto menos {Money(data.Period.Costs)} de taxas e impostos no período = {Money(data.Period.NetGain)} líquidos."));
        _sharesCard.Body = body;
        if (Motion.FirstReveal("performance.shares")) Motion.GrowFromLeft(bar, MotionTokens.Long, 120);
    }

    private void RenderHeat(PortfolioPerformanceDto data)
    {
        _heatCard.Title("Mapa de calor mensal", $"Rentabilidade líquida {(Real ? "real" : "nominal")} (%) · cor e sinal indicam direção");
        if (data.Months.Count == 0 || data.Assets.Count == 0)
        {
            _heatCard.Body = Nothing("Os meses com posição aparecem aqui.");
            return;
        }

        Dictionary<DateOnly, double?> ByMonth(IReadOnlyList<MonthPointDto> points) => points.ToDictionary(x => x.From, x => Real ? x.RealReturn : x.Return);
        var months = data.Months.TakeLast(HeatMonths).ToList();
        var rows = new List<(string Name, Dictionary<DateOnly, double?> Values)>();
        if (data.Assets.Count > 1) rows.Add(("Carteira", ByMonth(data.Months)));
        var assetRows = data.Assets.Take(MaxHeatRows - rows.Count).ToList();
        rows.AddRange(assetRows.Select(x => (x.Name, ByMonth(x.Months))));
        var peak = rows.SelectMany(x => months.Select(m => Math.Abs(x.Values.GetValueOrDefault(m.From) ?? 0))).Max();

        var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        foreach (var _ in months) grid.ColumnDefinitions.Add(new ColumnDefinition { MaxWidth = 64 });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
        foreach (var _ in rows) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        void Put(FrameworkElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }

        Put(Parts.Text("ATIVO", "FaEyebrowText", 10.5, "FaMutedBrush"), 0, 0);
        for (var m = 0; m < months.Count; m++)
        {
            var label = Parts.Text(AnalyticsText.Month(months[m].From), "FaTickText");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            Put(label, 0, m + 1);
        }
        for (var r = 0; r < rows.Count; r++)
        {
            var name = Parts.Text(rows[r].Name, "FaLabelText", 13, r == 0 && rows.Count > 1 ? "FaSoftBrush" : "FaInkBrush");
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(name, rows[r].Name);
            Put(name, r + 1, 0);
            for (var m = 0; m < months.Count; m++)
                Put(HeatCell(rows[r].Name, months[m].To, rows[r].Values.GetValueOrDefault(months[m].From), peak), r + 1, m + 1);
        }

        var hidden = data.Assets.Count - assetRows.Count;
        _heatCard.Body = Parts.Stack(10, grid, Parts.Legend([("Positivo", HeatBrush(1, 1), false), ("Negativo", HeatBrush(-1, 1), false)], hidden > 0 ? $"mais {hidden} no ranking" : null, squares: true));
        if (Motion.AnimationsEnabled && Motion.FirstReveal("performance.heat"))
            foreach (var cell in grid.Children.OfType<Border>())
                MotionFx.FadeInOver(cell, MotionTokens.Short, (Grid.GetRow(cell) + Grid.GetColumn(cell)) * 28);
    }

    /// <summary>The sign picks the hue and the size, against the peak of the map, picks the strength.</summary>
    private static Brush HeatBrush(double value, double peak)
    {
        var strength = peak == 0 ? 0 : Math.Abs(value) / peak;
        var tone = ((SolidColorBrush)Parts.Brush(value < 0 ? "FaPinkBrush" : "FaGreenBrush")).Color;
        tone.A = (byte)(255 * (.14 + .28 * strength));
        return new SolidColorBrush(tone);
    }

    private static Border HeatCell(string name, DateOnly month, double? value, double peak)
    {
        var label = Parts.Text(AnalyticsText.SignedPercent(value).TrimEnd('%'), "FaMicroText", 10.5, value is null ? "FaMutedBrush" : value < 0 ? "FaSoftBrush" : "FaInkBrush");
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        var cell = new Border { CornerRadius = new CornerRadius(5), Background = value is { } known ? HeatBrush(known, peak) : Parts.Brush("FaRaisedBrush"), Child = label };
        ToolTipService.SetToolTip(cell, $"{name} · {AnalyticsText.Month(month, year: true)}: {AnalyticsText.SignedPercent(value)}");
        return cell;
    }

    private void RenderRanking(PortfolioPerformanceDto data, string window)
    {
        _rankingCard.Title("Ranking e atribuição", $"Por ativo, classe e instituição · acumulado {window}");
        if (data.Assets.Count == 0)
        {
            _rankingCard.Body = Nothing("Nenhum ativo com posição no período.");
            return;
        }

        var table = new DataTable(RankingHeight, ("ATIVO / CLASSE", 2.1), ("INSTITUIÇÃO", 1.2), ("GANHO ↓", 1.15), ("RETORNO", .9), ("POS. %", .75));
        foreach (var asset in data.Assets)
            table.Add($"{asset.Name}: {Signed(asset.Period.NetGain)}. Ver detalhe", () => _ = Details.ShowAssetAsync(this, asset.InvestmentId, asset.Name, _filters.Period.Value, Hide),
                ($"{asset.Name} · {AnalyticsText.AssetType(asset.AssetType)}", "FaInkBrush"), (asset.Institution == WithoutInstitution ? AnalyticsText.Missing : asset.Institution, "FaMutedBrush"),
                (Signed(asset.Period.NetGain), Parts.SignBrush(asset.Period.NetGain)), (AnalyticsText.SignedPercent(asset.Period.Return), "FaInkBrush"),
                (asset.ReturnRank is { } rank ? $"{rank}º" : AnalyticsText.Missing, "FaMutedBrush"));
        var institutions = Parts.Text("Por instituição: " + string.Join(" · ", data.ByInstitution.Select(x => $"{x.Key} {Signed(x.NetGain)}")) + ".", "FaMicroText");
        institutions.TextWrapping = TextWrapping.Wrap;
        var body = new Grid { RowSpacing = 9 };
        body.RowDefinitions.Add(new RowDefinition());
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(institutions, 1);
        body.Children.Add(table.Element);
        body.Children.Add(institutions);
        _rankingCard.Body = body;
    }
}
