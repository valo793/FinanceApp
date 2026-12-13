using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Controls.Charts;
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
    private readonly TextBlock _gainNote = Parts.Text("", "FaMicroText"), _cashNote = Parts.Text("", "FaMicroText");
    private readonly StackPanel _gainBody, _cashBody;
    private AnalyticsOverviewDto? _data;

    public OverviewView()
    {
        _gainBody = Parts.Stack(10, _gainChart, _gainNote);
        _cashBody = Parts.Stack(10, _cashChart, _cashNote);
        _period = Periods.Pill("FILTRO / DASHBOARD", () => _ = LoadAsync());
        SetFilters([_period.Element]);
    }

    protected override IReadOnlyList<FrameworkElement> Build() =>
        [
            Parts.Columns(Parts.ColumnGap, (1, _netWorth.Element), (1, _contributions.Element), (1, _gain.Element), (1, _real.Element)),
            Parts.Columns(Parts.ColumnGap, (845, _worthCard.Element), (482, _monthCard.Element)),
            Parts.Columns(Parts.ColumnGap, (472, _gainCard.Element), (472, _cashCard.Element), (368, _moversCard.Element))
        ];

    protected override async Task FetchAsync(CancellationToken cancellationToken) =>
        _data = await Api.GetAnalyticsOverviewAsync(_period.Value, cancellationToken);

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

        var month = AnalyticsText.Month(data.To).ToUpperInvariant();
        _gainCard.Body = months.Any(x => x.NetGain != 0) ? _gainBody : Nothing("Sem ganhos ou perdas no período.");
        _gainChart.Show(new ChartData(labels, [new("Ganho líquido", "FaPinkBrush", Values(x => x.NetGain))], Axis,
            i => ($"{When(i)} · {Signed(months[i].NetGain)}", "Ganho líquido dos investimentos, sem os aportes."),
            IncludeZero: true, $"Ganhos mensais {window}: total de {Signed(data.Performance.NetGain)}"), "overview.gains");
        _gainNote.Text = $"{month}  {Signed(current.NetGain)}   ·   {window.ToUpperInvariant()}  {Signed(data.Performance.NetGain)}";

        _cashCard.Body = months.Any(x => x.Income != 0 || x.Expenses != 0) ? _cashBody : Nothing("Sem receitas ou despesas no período.");
        _cashChart.Show(new ChartData(labels, [new("Receitas", "FaGreenBrush", Values(x => x.Income)), new("Despesas", "FaVioletBrush", Values(x => x.Expenses))], Axis,
            i => ($"{When(i)} · {Signed(months[i].CashFlow)}", $"Receitas de {Money(months[i].Income)} e despesas de {Money(months[i].Expenses)}, sem transferências entre contas próprias."),
            IncludeZero: true, $"Fluxo de caixa {window}"), "overview.cash");
        _cashNote.Text = $"RECEITAS (VERDE)  ·  DESPESAS (LILÁS)  ·  {month}: {Signed(current.CashFlow)}";
    }

    private void RenderMovers(AnalyticsOverviewDto data)
    {
        _moversCard.Title("Quem moveu a carteira", $"Contribuição líquida · {AnalyticsText.Month(data.To, year: true).ToLowerInvariant()}");
        if (data.Movers.Count == 0)
        {
            _moversCard.Body = Nothing("Nenhum ativo mudou de valor neste mês.");
            return;
        }

        var table = new DataTable(("ATIVO", 1.9), ("GANHO", 1.15), ("DETALHE", .7));
        foreach (var (mover, position) in data.Movers.Take(4).Select((x, i) => (x, i + 1)))
            table.Add($"{mover.Name}: {Signed(mover.NetGain)}. Ver detalhe", () => _ = Details.ShowAssetAsync(this, mover.InvestmentId, mover.Name, _period.Value, Hide),
                ($"{position:00}  {mover.Name}", "FaInkBrush"), (Signed(mover.NetGain), Parts.SignBrush(mover.NetGain)), ("Ver ›", "FaMutedBrush"));
        _moversCard.Body = Parts.Stack(8, table.Element, Parts.Text("Impacto em R$ considera o tamanho da posição.", "FaMicroText"));
    }
}
