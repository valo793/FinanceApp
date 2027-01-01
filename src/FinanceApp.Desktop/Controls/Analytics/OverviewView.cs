using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.Studio;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>Dashboard · Visão geral.</summary>
public sealed partial class OverviewView : AnalyticsView
{
    private readonly FilterPill<int> _period;
    private readonly KpiCard _netWorth = new("overview.worth", "FaPlumCard"), _contributions = new("overview.contributions", "FaPaperCard"),
        _gain = new("overview.gain"), _real = new("overview.real");
    private readonly TrendChart _worthChart = new() { MinHeight = 210 };
    private readonly BarChart _gainChart = new() { Height = 150 }, _cashChart = new() { Height = 150 };
    private readonly SectionCard _worthCard = new("Evolução patrimonial", "Saldo de fechamento · capital líquido acumulado e ganho líquido", height: 328),
        _monthCard = new("Resultado do mês", height: 328),
        _gainCard = new("Ganhos mensais", "Em R$ líquidos · sem os aportes"),
        _cashCard = new("Fluxo de caixa", "Receitas e despesas mensais · sem transferências internas"),
        _moversCard = new("Quem moveu a carteira");
    private readonly TextBlock _gainNote = Parts.Text("", "FaLabelText");
    private readonly Border _cashLegend = new();
    private readonly StackPanel _gainBody, _cashBody;
    private AnalyticsOverviewDto? _data;

    public OverviewView()
    {
        _gainBody = Parts.Stack(10, _gainChart, _gainNote);
        _cashBody = Parts.Stack(10, _cashChart, _cashLegend);
        _period = Periods.Pill("FILTRO / DASHBOARD", () => { _periodChosen = true; _ = LoadAsync(); });
        SetFilters([_period.Element]);
    }

    public override string Screen => Screens.Overview;

    internal override IReadOnlyDictionary<string, string> FilterState => new Dictionary<string, string> { ["data.period"] = _period.Saved ?? "12" };

    internal override void LoadFilters(IReadOnlyDictionary<string, string> state)
    {
        _periodChosen = true; // a widget's own filters win over the default period
        _period.Load(state.GetValueOrDefault("data.period") ?? "12");
    }

    /// <summary>The period was picked here (or given by a widget's filters): Configurações no longer decides it.</summary>
    private bool _periodChosen;

    private protected override IReadOnlyList<StudioWidget[]> Build() =>
        [
            [Widget("kpi.worth", _netWorth), Widget("kpi.contributions", _contributions), Widget("kpi.gain", _gain), Widget("kpi.real", _real)],
            [Widget("chart.worth", _worthCard, 845, _worthChart), Widget("card.month", _monthCard, 482)],
            [Widget("chart.gains", _gainCard, 472, _gainChart), Widget("chart.cash", _cashCard, 472, _cashChart), Widget("table.movers", _moversCard, 368)]
        ];

    protected override async Task FetchAsync(CancellationToken cancellationToken)
    {
        // "Período padrão" of Configurações (FI16, finding F7), read on every load so a change there shows here.
        if (!_periodChosen)
        {
            try
            {
                if (DefaultPeriod.Months((await Api.GetPreferencesAsync(cancellationToken))?.DefaultDashboardPeriod) is { } months)
                    _period.Load(months.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Without the preference the screen keeps the period it shows.
            }
        }
        _data = await Api.GetAnalyticsOverviewAsync(_period.Value, cancellationToken);
    }

    private static string Money(decimal value) => AnalyticsText.Money(value, Hide);

    private static string Signed(decimal value) => AnalyticsText.SignedMoney(value, Hide);

    protected override void Render()
    {
        if (_data is not { } data) return;
        var window = AnalyticsText.Window(_period.Value, data.Months.Select(x => x.From));
        var total = data.Performance;
        _netWorth.Show("Patrimônio total", Money(data.NetWorth), $"Caixa {Money(data.Cash)} · investido {Money(data.Invested)}");
        _contributions.Show("Aportes líquidos", Signed(data.NetContributions), $"{AnalyticsText.Capitalize(window)} · sem transferências internas");
        _gain.Show("Ganho líquido", Signed(total.NetGain), $"{Money(total.GrossGain)} bruto · {Money(total.Costs)} em custos");
        _netWorth.Series = data.Months.Select(x => (double)x.NetWorth).ToList();
        _contributions.Series = data.Months.Select(x => (double)x.NetContributions).ToList();
        _gain.Series = data.Months.Select(x => (double)x.NetGain).ToList();
        _real.Show("Retorno real líquido", AnalyticsText.SignedPercent(total.RealReturn), $"Nominal {AnalyticsText.SignedPercent(total.Return)} · IPCA {AnalyticsText.SignedPercent(data.Inflation)}");

        RenderMonth(data);
        RenderCharts(data, window);
        RenderMovers(data);
        Footnote(Parts.Warnings(data.Warnings));
    }

    private void RenderMonth(AnalyticsOverviewDto data)
    {
        var current = data.Months[^1];
        var change = current.NetContributions + current.NetGain;
        _monthCard.Title($"Resultado de {AnalyticsText.MonthName(data.To)}", "Do primeiro dia do mês até hoje");
        _monthCard.Body = Parts.Stack(13,
            Parts.Row("Receitas", Money(current.Income), "FaGreenBrush"),
            Parts.Row("Despesas", Signed(-current.Expenses), "FaSoftBrush"),
            Parts.Row("Fluxo de caixa líquido", Signed(current.CashFlow), Parts.SignBrush(current.CashFlow)),
            Parts.Row("Aportes externos líquidos", Signed(current.NetContributions)),
            Parts.Row("Ganho dos investimentos", Signed(current.NetGain), Parts.SignBrush(current.NetGain)),
            Parts.Note("APORTE NÃO É RENTABILIDADE",
                Math.Round(change) == 0
                    ? "O patrimônio não mudou neste mês."
                    : $"O patrimônio {(change < 0 ? "caiu" : "subiu")} {Money(Math.Abs(change))}: {Signed(current.NetContributions)} de aportes e {Signed(current.NetGain)} de ganho líquido."));
    }

    private void RenderCharts(AnalyticsOverviewDto data, string window)
    {
        var months = data.Months;
        var current = months[^1];
        var labels = months.Select(x => AnalyticsText.Month(x.From, year: months.Count > 12)).ToList();
        string Axis(double value) => AnalyticsText.AxisMoney(value, Hide);
        string When(int i) => AnalyticsText.MonthYear(months[i].To);
        IReadOnlyList<double?> Values(Func<OverviewMonthDto, decimal> pick) => months.Select(x => (double?)pick(x)).ToList();

        if (months.Count < 2)
        {
            _worthCard.Body = Nothing("O gráfico aparece a partir do segundo mês de registros.");
        }
        else
        {
            ChartSeries[] worth =
            [
                new("Patrimônio", "FaPinkBrush", Values(x => x.NetWorth), Fill: ChartFill.ToNextSeries),
                new("Capital líquido", "FaVioletBrush", Values(x => x.NetCapital))
            ];
            _worthCard.Body = ChartWithLegend(_worthChart, worth);
            _worthChart.Show(new ChartData(labels, worth, Axis, i => ($"{When(i)} · {Money(months[i].NetWorth)}",
                $"{Money(months[i].NetCapital)} de capital e {Signed(months[i].NetWorth - months[i].NetCapital)} de ganho líquido acumulado. No mês: {Signed(months[i].NetContributions)} de aportes e {Signed(months[i].NetGain)} de ganho."),
                IncludeZero: false, $"Evolução patrimonial {window}: de {Money(months[0].NetWorth)} a {Money(current.NetWorth)}"), "overview.worth");
        }

        var month = AnalyticsText.Month(data.To);
        _gainCard.Body = months.Any(x => x.NetGain != 0) ? _gainBody : Nothing("Sem ganhos ou perdas no período.");
        _gainChart.Show(new ChartData(labels, [new("Ganho líquido", "FaPinkBrush", Values(x => x.NetGain))], Axis,
            i => ($"{When(i)} · {Signed(months[i].NetGain)}", "Ganho líquido dos investimentos, sem os aportes."),
            IncludeZero: true, $"Ganhos mensais {window}: total de {Signed(data.Performance.NetGain)}"), "overview.gains");
        _gainNote.Text = $"{month}: {Signed(current.NetGain)}  ·  {window}: {Signed(data.Performance.NetGain)}";

        _cashCard.Body = months.Any(x => x.Income != 0 || x.Expenses != 0) ? _cashBody : Nothing("Sem receitas ou despesas no período.");
        ChartSeries[] cash = [new("Receitas", "FaGreenBrush", Values(x => x.Income)), new("Despesas", "FaVioletBrush", Values(x => x.Expenses))];
        _cashChart.Show(new ChartData(labels, cash, Axis,
            i => ($"{When(i)} · {Signed(months[i].CashFlow)}", $"Receitas de {Money(months[i].Income)} e despesas de {Money(months[i].Expenses)}, sem transferências entre contas próprias."),
            IncludeZero: true, $"Fluxo de caixa {window}"), "overview.cash");
        _cashLegend.Child = Parts.Legend(cash, $"{month}: {Signed(current.CashFlow)}", squares: true);
    }

    private void RenderMovers(AnalyticsOverviewDto data)
    {
        _moversCard.Title("Quem moveu a carteira", $"Contribuição líquida · {AnalyticsText.Month(data.To, year: true).ToLowerInvariant()}");
        if (data.Movers.Count == 0)
        {
            _moversCard.Body = Nothing("Nenhum ativo mudou de valor neste mês.");
            return;
        }

        var table = new DataTable(("ATIVO", 1.95), ("GANHO", 1.1), ("DETALHE", .9));
        foreach (var (mover, position) in data.Movers.Take(4).Select((x, i) => (x, i + 1)))
            table.Add($"{mover.Name}: {Signed(mover.NetGain)}. Ver detalhe", () => _ = Details.ShowAssetAsync(this, mover.InvestmentId, mover.Name, _period.Value, Hide),
                ($"{position:00}  {mover.Name}", "FaInkBrush"), (Signed(mover.NetGain), Parts.SignBrush(mover.NetGain)), ("Ver ›", "FaMutedBrush"));
        var note = Parts.Text("Impacto em R$ considera o tamanho da posição.", "FaMicroText");
        note.TextWrapping = TextWrapping.Wrap;
        _moversCard.Body = Parts.Stack(8, table.Element, note);
    }
}
