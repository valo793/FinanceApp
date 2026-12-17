using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Studio;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>Investimentos · Comparativos.</summary>
public sealed partial class ComparisonView : AnalyticsView
{
    private const string Cdi = "cdi", Target = "personal_target";

    /// <summary>Order of the chips, with a fixed colour for each reference.</summary>
    private static readonly (string Code, string Name, string Brush)[] Known =
    [
        (Cdi, "CDI", "FaBlueBrush"), ("cdb_110_cdi", "CDB 110% CDI", "FaVioletBrush"), ("ipca", "IPCA", "FaAmberBrush"), ("selic", "Selic", "FaGreenBrush"),
        ("ibovespa", "Ibovespa", "FaSoftBrush"), ("sp500_brl", "S&P 500 em BRL", "FaInkBrush"), (Target, "Meta pessoal", "FaMutedBrush")
    ];

    private readonly PortfolioFilters _filters;
    private readonly Segmented _span, _basis;
    private readonly HashSet<string> _shown = [Cdi, "ipca"];
    private readonly KpiCard _portfolio = new("comparison.portfolio", "FaPlumCard"), _cdi = new("comparison.cdi"), _excess = new("comparison.excess"), _real = new("comparison.real");
    private readonly TrendChart _chart = new() { MinHeight = 180 };
    private readonly BarChart _bars = new() { Height = 150 };
    private readonly Border _barsLegend = new();
    private readonly StackPanel _barsBody, _chips = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly ScrollViewer _chipsRow;
    private readonly SectionCard _chartCard = new("", height: 340), _barsCard = new(""),
        _assetsCard = new("Carteira frente ao CDI", "Ativos acima e abaixo · nos dias em que cada um esteve na carteira", height: 340),
        _scoreCard = new("Placar de referências", "Acumulado · diferença versus carteira líquida");
    private PortfolioComparisonDto? _data;

    public ComparisonView()
    {
        _barsBody = Parts.Stack(10, _bars, _barsLegend);
        // The chips need more width than the card has in the smallest window.
        _chipsRow = new ScrollViewer
        {
            Content = _chips, HorizontalScrollMode = ScrollMode.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _filters = new PortfolioFilters(() => _ = LoadAsync());
        _span = new Segmented("Mensal", "Acumulado", 1, Refresh);
        _basis = new Segmented("Nominal", "Real", 0, Refresh);
        SetFilters(_filters.Elements, [_span.Element, _basis.Element]);
    }

    private bool Cumulative => _span.SelectedIndex == 1;
    private bool Real => _basis.SelectedIndex == 1;

    public override string Screen => Screens.Comparison;

    internal override IReadOnlyDictionary<string, string> FilterState
    {
        get
        {
            var state = new Dictionary<string, string>();
            _filters.Save(state);
            state["data.span"] = _span.SelectedIndex.ToString();
            state["data.basis"] = _basis.SelectedIndex.ToString();
            return state;
        }
    }

    internal override void LoadFilters(IReadOnlyDictionary<string, string> state)
    {
        _filters.Load(state);
        _span.Set(state.GetValueOrDefault("data.span") == "0" ? 0 : 1);
        _basis.Set(state.GetValueOrDefault("data.basis") == "1" ? 1 : 0);
    }

    internal override IReadOnlyCollection<string> PresentationKeys => ["data.span", "data.basis"];

    private protected override IReadOnlyList<StudioWidget[]> Build() =>
    [
        [Widget("kpi.portfolio", _portfolio), Widget("kpi.cdi", _cdi), Widget("kpi.excess", _excess), Widget("kpi.real", _real)],
        [Widget("chart.benchmarks", _chartCard, 845, _chart), Widget("table.assets", _assetsCard, 482)],
        [Widget("chart.monthly", _barsCard, 678, _bars), Widget("card.score", _scoreCard, 650)]
    ];

    protected override async Task FetchAsync(CancellationToken cancellationToken)
    {
        var data = await Api.GetComparisonAsync(_filters.Query, cancellationToken);
        _filters.SetOptions(data.Filters);
        _data = data;
    }

    private double? Pick(MonthPointDto x) => (Cumulative, Real) switch
    {
        (false, false) => x.Return,
        (false, true) => x.RealReturn,
        (true, false) => x.CumulativeReturn,
        _ => x.CumulativeRealReturn
    };

    /// <summary>The reference on the months of the portfolio.</summary>
    private static List<double?> Align(IReadOnlyList<MonthPointDto> months, ReferenceDto? reference, Func<MonthPointDto, double?> pick)
    {
        var byMonth = reference?.Months.ToDictionary(x => x.From, pick) ?? [];
        return months.Select(x => byMonth.GetValueOrDefault(x.From)).ToList();
    }

    /// <summary>The reference, when it has a return in this window.</summary>
    private static ReferenceDto? Find(PortfolioComparisonDto data, string code) => data.References.FirstOrDefault(x => x.Code == code && x.Return is not null);

    private static List<string> Labels(IReadOnlyList<MonthPointDto> months) => months.Select(x => AnalyticsText.Month(x.From, year: months.Count > 12)).ToList();

    protected override void Render()
    {
        if (_data is not { } data) return;
        var window = AnalyticsText.Window(_filters.Period.Value, data.Months.Select(x => x.From));
        var cdi = Find(data, Cdi);
        _portfolio.Show("Carteira líquida", AnalyticsText.SignedPercent(data.Return), $"Retorno nominal {window}");
        _cdi.Show("CDI", AnalyticsText.SignedPercent(cdi?.Return), "Referência em destaque");
        _excess.Show("Retorno excedente", AnalyticsText.Points(cdi?.Excess), "Carteira menos CDI");
        _real.Show("Retorno real líquido", AnalyticsText.SignedPercent(data.RealReturn), $"Descontado o IPCA de {AnalyticsText.SignedPercent(data.Inflation)}");
        RenderChart(data, window);
        RenderAssets(data);
        RenderBars(data, cdi, window);
        RenderScore(data);
        Footnote(Parts.Warnings(data.Warnings));
    }

    private void RenderChart(PortfolioComparisonDto data, string window)
    {
        _chartCard.Title(Cumulative ? "Rentabilidade acumulada" : "Rentabilidade mensal", $"Base comum no início da janela · retornos {(Real ? "acima do IPCA" : "nominais")}");
        if (data.Months.Count == 0 || data.Return is null)
        {
            _chartCard.Body = Nothing(_filters.IsFiltered ? "Nenhum resultado para este filtro." : "Registre seu primeiro investimento para comparar com o mercado.");
            return;
        }

        var months = data.Months;
        _chips.Children.Clear();
        List<ChartSeries> series = [new("Carteira", "FaPinkBrush", months.Select(Pick).ToList(), Fill: Cumulative ? ChartFill.ToAxis : ChartFill.None)];
        foreach (var (code, name, brush) in Known)
        {
            var reference = Find(data, code);
            var on = reference is not null && _shown.Contains(code);
            _chips.Children.Add(Chip(code, name, on, reference is not null));
            if (on) series.Add(new(name, brush, Align(months, reference, Pick), Dashed: true));
        }
        _chartCard.Body = ChartWithLegend(_chart, series, between: _chipsRow);
        _chart.Show(new ChartData(Labels(months), series, AnalyticsText.AxisPercent,
            i => ($"{AnalyticsText.MonthYear(months[i].To)} · {(Cumulative ? "ACUMULADO" : "NO MÊS")}", Sentence(series, i)),
            IncludeZero: true, $"Carteira {window}: {AnalyticsText.SignedPercent(data.Return)}"), "comparison.chart");
    }

    private static string Sentence(IEnumerable<ChartSeries> series, int i) => string.Join(" · ", series.Select(x => $"{x.Name} {AnalyticsText.SignedPercent(x.Values[i])}")) + ".";

    private Button Chip(string code, string name, bool on, bool available)
    {
        var chip = new Button
        {
            Style = Parts.Style("FaChipButton"), Content = on ? $"✓ {name}" : name, MinHeight = 25, Padding = new Thickness(9, 0, 9, 1), FontSize = 12.5,
            Background = Parts.Brush(on ? "FaDarkBrush" : "FaRaisedBrush"), Foreground = Parts.Brush(on ? "FaSoftBrush" : "FaMutedBrush"), IsEnabled = available
        };
        AutomationProperties.SetName(chip, name);
        AutomationProperties.SetItemStatus(chip, on ? "Selecionada" : "");
        chip.Click += (_, _) =>
        {
            if (!_shown.Remove(code)) _shown.Add(code);
            Refresh();
        };
        return chip;
    }

    private void RenderAssets(PortfolioComparisonDto data)
    {
        const int best = 3, worst = 2;
        var body = Parts.Stack(15);
        var assets = data.Assets.Where(x => x.ExcessOverCdi is not null).ToList();
        var all = assets.Count <= best + worst;
        if (assets.Count == 0) body.Children.Add(Nothing("Sem ativos para comparar no período."));
        foreach (var asset in all ? assets : [.. assets.Take(best), .. assets.TakeLast(worst)])
            body.Children.Add(Parts.Row($"{asset.Name} · {AnalyticsText.SignedPercent(asset.Return)}", AnalyticsText.Points(asset.ExcessOverCdi), Parts.SignBrush(asset.ExcessOverCdi)));
        if (!all) body.Children.Add(Parts.Text($"Os {best} melhores e os {worst} piores entre {assets.Count} ativos.", "FaMicroText"));
        body.Children.Add(Parts.Note("BASES DA COMPARAÇÃO", "Carteira líquida de taxas e impostos. CDB simulado bruto, sem impostos. Índices sem custos."));
        _assetsCard.Body = body;
    }

    private void RenderBars(PortfolioComparisonDto data, ReferenceDto? cdi, string window)
    {
        _barsCard.Title("Comparação mensal", $"Carteira líquida × CDI · retorno {(Real ? "real" : "nominal")} no mês");
        var months = data.Months;
        if (months.Count == 0 || data.Return is null)
        {
            _barsCard.Body = Nothing("Os meses com posição aparecem aqui.");
            return;
        }

        double? Monthly(MonthPointDto x) => Real ? x.RealReturn : x.Return;
        ChartSeries[] series = [new("Carteira", "FaPinkBrush", months.Select(Monthly).ToList()), new("CDI", "FaBlueBrush", Align(months, cdi, Monthly))];
        string Excess(int i) => AnalyticsText.Points(series[0].Values[i] - series[1].Values[i]);
        _barsCard.Body = _barsBody;
        _bars.Show(new ChartData(Labels(months), series, AnalyticsText.AxisPercent, i => ($"{AnalyticsText.MonthYear(months[i].To)} · {Excess(i)}", Sentence(series, i)),
            IncludeZero: true, $"Comparação mensal com o CDI {window}"), "comparison.bars");
        _barsLegend.Child = Parts.Legend(series, $"{AnalyticsText.Month(data.To)}: {Excess(months.Count - 1)} de excedente", squares: true);
    }

    private void RenderScore(PortfolioComparisonDto data)
    {
        StackPanel left = Parts.Stack(5), right = Parts.Stack(5);
        foreach (var (code, name, _) in Known)
        {
            var reference = Find(data, code);
            var title = Parts.Text(name, "FaLabelText", 13.5, code == Cdi ? "FaSoftBrush" : "FaInkBrush");
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            var cells = reference is null
                ? Parts.Columns(8, (1, title), (0, Parts.Text(code == Target ? "Defina em Projeções" : "Indisponível", "FaLabelText", 12.5)))
                : Parts.Columns(8, (1.5, title), (.8, Parts.Text(AnalyticsText.Percent(reference.Return), "FaLabelText", 13.5)),
                    (1, Parts.Text(AnalyticsText.Points(reference.Excess), "FaLabelText", 13.5, Parts.SignBrush(reference.Excess))));
            var row = new Button
            {
                Style = Parts.Style("FaButtonBase"), MinHeight = 33, Padding = new Thickness(11, 0, 11, 0), CornerRadius = new CornerRadius(9), FontWeight = Microsoft.UI.Text.FontWeights.Normal,
                Background = Parts.Brush(code == Cdi ? "FaDarkBrush" : "FaRaisedBrush"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = cells, IsHitTestVisible = reference is not null, IsTabStop = reference is not null
            };
            AutomationProperties.SetName(row, $"{name}: {AnalyticsText.Points(reference?.Excess)}. Ver detalhe");
            if (reference is not null) row.Click += (_, _) => _ = ShowReferenceAsync(data, reference, name);
            (left.Children.Count < 4 ? left : right).Children.Add(row);
        }
        _scoreCard.Body = Parts.Columns(12, (1, left), (1, right));
    }

    private async Task ShowReferenceAsync(PortfolioComparisonDto data, ReferenceDto reference, string name)
    {
        var months = data.Months;
        ChartSeries[] series =
        [
            new("Carteira", "FaPinkBrush", months.Select(x => x.CumulativeReturn).ToList()),
            new(name, "FaBlueBrush", Align(months, reference, x => x.CumulativeReturn))
        ];
        var chart = new TrendChart { Height = 170, IsTabStop = false };
        chart.Show(new ChartData(Labels(months), series, AnalyticsText.AxisPercent, i => ($"{AnalyticsText.MonthYear(months[i].To)} · ACUMULADO", Sentence(series, i)),
            IncludeZero: true, $"Carteira e {name} no acumulado"), $"comparison.{reference.Code}");
        var note = reference.Code switch
        {
            "cdb_110_cdi" => "CDB simulado bruto, sem imposto de renda.",
            "sp500_brl" => "Índice convertido para reais pelo dólar de cada dia.",
            Target => "Meta anual definida em Projeções, distribuída pelos dias do período.",
            _ => null
        };
        await Details.ShowAsync(this, "COMPARATIVOS / REFERÊNCIA", name, $"Rentabilidade acumulada {AnalyticsText.Window(_filters.Period.Value, data.Months.Select(x => x.From))}",
        [
            new("Carteira líquida", AnalyticsText.SignedPercent(data.Return)), new("Referência", AnalyticsText.SignedPercent(reference.Return)),
            new("Excedente", AnalyticsText.Points(reference.Excess), Parts.SignBrush(reference.Excess))
        ], note, Parts.Stack(8, Parts.Legend(series), chart));
    }
}
