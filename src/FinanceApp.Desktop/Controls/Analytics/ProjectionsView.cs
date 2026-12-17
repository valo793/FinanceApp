using FinanceApp.Contracts.Analytics;
using FinanceApp.Desktop.Controls.Charts;
using FinanceApp.Desktop.Studio;
using FinanceApp.Desktop.Studio.Model;
using FinanceApp.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Controls.Analytics;

/// <summary>Dashboard · Projeções.</summary>
public sealed partial class ProjectionsView : AnalyticsView
{
    private readonly TextBlock _horizon = Parts.Text("", "FaLabelText", 14);
    private readonly KpiCard _start = new("projections.start", "FaPlumCard"), _target = new("projections.target"),
        _contribution = new("projections.contribution"), _minimum = new("projections.minimum");
    private readonly TrendChart _chart = new() { MinHeight = 210 };
    private readonly SectionCard _chartCard = new("Trajetória até a meta", "Patrimônio futuro em reais de hoje · aportes no fim do mês", height: 328),
        _goalCard = new("Meta e renda passiva", "Simulação com retornos constantes · não é uma previsão", height: 328), _scenariosCard = new("Três cenários"),
        _premisesCard = new("Premissas do modelo", "Valores reais mantêm o poder de compra.");
    private GoalProjectionDto? _data;

    public ProjectionsView()
    {
        _horizon.VerticalAlignment = VerticalAlignment.Center;
        var edit = new Button { Content = "Ajustar meta e premissas", Style = Parts.Style("FaRaisedButton"), MinHeight = 34, Height = 34, Padding = new Thickness(14, 0, 14, 0), FontSize = 13.5, CornerRadius = new CornerRadius(11) };
        edit.Click += (_, _) => _ = EditAsync();
        SetFilters([_horizon], [edit]);
    }

    public override string Screen => Screens.Projections;

    private protected override IReadOnlyList<StudioWidget[]> Build() =>
    [
        [Widget("kpi.start", _start), Widget("kpi.target", _target), Widget("kpi.contribution", _contribution), Widget("kpi.minimum", _minimum)],
        [Widget("chart.path", _chartCard, 845, _chart), Widget("card.goal", _goalCard, 482)],
        [Widget("card.scenarios", _scenariosCard, 933), Widget("card.premises", _premisesCard, 394)]
    ];

    protected override async Task FetchAsync(CancellationToken cancellationToken) => _data = await Api.GetGoalProjectionAsync(cancellationToken);

    private static string Money(decimal value) => AnalyticsText.Money(value, Hide);

    private static string Monthly(decimal value) => $"{Money(value)}/mês";

    private static string ScenarioName(string code) => code switch { "pessimistic" => "Pessimista", "optimistic" => "Otimista", _ => "Base" };

    private static string Duration(int months)
    {
        var years = Math.Round(months / 12d, 1);
        return years < 1 ? $"{months} meses" : years == 1 ? "1 ano" : $"{AnalyticsText.Number(years)} anos";
    }

    protected override void Render()
    {
        if (_data is not { } data) return;
        var settings = data.Settings;
        var scenario = data.Scenarios.First(x => x.Code == "base");
        var duration = Duration(data.Months);
        _horizon.Text = settings.TargetDate is null
            ? $"Horizonte de {duration}, até {data.Horizon.Year} · você ainda não definiu um prazo"
            : $"Horizonte de {duration}, até {AnalyticsText.Month(data.Horizon).ToLowerInvariant()} de {data.Horizon.Year}";

        _start.Show("Patrimônio de partida", Money(data.StartingAmount), "Em reais de hoje");
        _target.Show("Meta patrimonial", settings.TargetAmount is { } target ? Money(target) : AnalyticsText.Missing,
            settings.TargetAmount is null ? "Defina em Ajustar meta e premissas" : $"Horizonte de {duration}");
        _contribution.Show("Aporte mensal atual", Money(data.MonthlyContribution), data.ContributionIsEstimated ? "Estimado pelo seu fluxo de caixa" : "Reajustado pelo IPCA");
        _minimum.Show("Aporte mínimo · base", scenario.MinimumMonthlyContribution is { } minimum ? Money(minimum) : AnalyticsText.Missing,
            settings.TargetAmount is null ? "Depende da meta patrimonial" : "Por mês, em reais de hoje");

        RenderChart(data);
        RenderGoal(data, scenario);
        RenderScenarios(data, duration);
        _premisesCard.Body = Parts.Stack(11,
            Parts.Text("01  Aportes corrigidos pela inflação", "FaBodyText", 14.5),
            Parts.Text("02  Reinvestimento integral, sem saques", "FaBodyText", 14.5),
            Parts.Text("03  Taxas e impostos embutidos no retorno", "FaBodyText", 14.5),
            Parts.Text("RETORNOS CONSTANTES PARA SIMULAÇÃO.", "FaMicroText"));
        Footnote(Parts.Warnings(data.Warnings));
    }

    private void RenderChart(GoalProjectionDto data)
    {
        if (data.StartingAmount == 0 && data.MonthlyContribution == 0)
        {
            _chartCard.Body = Nothing("Sem patrimônio e sem aportes para projetar. Informe um aporte mensal em Ajustar meta e premissas.");
            return;
        }

        IReadOnlyList<double?> Balances(string code) => data.Scenarios.First(x => x.Code == code).RealBalances.Select(x => (double?)x).ToList();
        List<ChartSeries> series =
        [
            new("Base", "FaPinkBrush", Balances("base")), new("Pessimista", "FaAmberBrush", Balances("pessimistic")), new("Otimista", "FaGreenBrush", Balances("optimistic"))
        ];
        if (data.Settings.TargetAmount is { } target)
            series.Add(new("Meta", "FaVioletBrush", data.Checkpoints.Select(_ => (double?)target).ToList(), Dashed: true));
        _chartCard.Body = ChartWithLegend(_chart, series);
        _chart.Show(new ChartData(data.Checkpoints.Select(x => x.Year.ToString()).ToList(), series, x => AnalyticsText.AxisMoney(x, Hide),
            i => ($"{data.Checkpoints[i].Year} · CENÁRIOS", string.Join(" · ", series.Select(x => $"{x.Name} {Money((decimal)x.Values[i]!.Value)}")) + $". Aporte de {Monthly(data.MonthlyContribution)} em reais de hoje."),
            IncludeZero: true, $"Trajetória até {data.Horizon.Year}: {Money((decimal)series[0].Values[^1]!.Value)} no cenário base"), "projections.chart");
    }

    private void RenderGoal(GoalProjectionDto data, ProjectionScenarioDto scenario)
    {
        var settings = data.Settings;
        var rate = AnalyticsText.Percent(settings.WithdrawalRate, 1).Replace(",0%", "%");
        var body = Parts.Stack(16,
            Parts.Row("Patrimônio final · cenário base", Money(scenario.RealBalance)),
            Parts.Row("Renda estimada · cenário base", Monthly(scenario.RealMonthlyIncome), "FaGreenBrush"));
        if (data.CapitalForDesiredIncome is { } capital && settings.DesiredMonthlyIncome is { } income)
            body.Children.Add(Parts.Row($"Capital para renda de {Money(income)}", Money(capital)));
        if (settings.TargetAmount is { } target)
        {
            var gap = scenario.RealBalance - target;
            body.Children.Add(Parts.Row(gap >= 0 ? "Acima da meta · cenário base" : "Falta para a meta · cenário base", Money(Math.Abs(gap)), gap >= 0 ? "FaGreenBrush" : "FaSoftBrush"));
        }
        body.Children.Add(Parts.Note($"RETIRADA INICIAL DE {rate} A.A.", $"Renda estimada = patrimônio final × {rate} ÷ 12. Saques podem reduzir o principal."));
        _goalCard.Body = body;
    }

    private void RenderScenarios(GoalProjectionDto data, string duration)
    {
        _scenariosCard.Title($"Três cenários em {data.Horizon.Year}", $"Retorno anual líquido e patrimônio final · inflação de {AnalyticsText.Percent(data.Settings.InflationRate)} a.a.");
        var table = new DataTable(("CENÁRIO", 1.1), ("RETORNO REAL / NOM.", 1.35), ("SALDO REAL", 1.15), ("SALDO NOMINAL", 1.2), ("RENDA REAL / MÊS", 1.15), ("APORTE MÍN. REAL", 1.2));
        foreach (var scenario in data.Scenarios)
        {
            var reached = data.Settings.TargetAmount is not { } target || scenario.RealBalance >= target;
            table.Add($"Cenário {ScenarioName(scenario.Code)}: {Money(scenario.RealBalance)}. Ver detalhe", () => _ = ShowScenarioAsync(data, scenario),
                (ScenarioName(scenario.Code), "FaInkBrush"), ($"{AnalyticsText.Percent(scenario.RealReturn)} / {AnalyticsText.Percent(scenario.NominalReturn)}", "FaMutedBrush"),
                (Money(scenario.RealBalance), reached ? "FaGreenBrush" : "FaSoftBrush"), (Money(scenario.NominalBalance), "FaMutedBrush"), (Money(scenario.RealMonthlyIncome), "FaMutedBrush"),
                (scenario.MinimumMonthlyContribution is { } minimum ? Monthly(minimum) : AnalyticsText.Missing, "FaMutedBrush"));
        }
        _scenariosCard.Body = Parts.Stack(8, table.Element, Parts.Text(data.Settings.TargetAmount is { } goal
            ? $"Aporte mínimo mensal para atingir {Money(goal)} em {duration}, em reais de hoje."
            : "Defina uma meta para ver o aporte mínimo de cada cenário.", "FaMicroText"));
    }

    private Task ShowScenarioAsync(GoalProjectionDto data, ProjectionScenarioDto scenario) => Details.ShowAsync(this, "PROJEÇÕES / DETALHE DO CENÁRIO", ScenarioName(scenario.Code),
        $"Simulação até {data.Horizon.Year}",
        [
            new("Retorno líquido anual real / nominal", $"{AnalyticsText.Percent(scenario.RealReturn)} / {AnalyticsText.Percent(scenario.NominalReturn)}"),
            new($"Patrimônio real em {data.Horizon.Year}", Money(scenario.RealBalance)), new($"Patrimônio nominal em {data.Horizon.Year}", Money(scenario.NominalBalance)),
            new("Renda estimada real mensal", Money(scenario.RealMonthlyIncome)), new("Renda estimada nominal mensal", Money(scenario.NominalMonthlyIncome))
        ],
        $"Capital inicial de {Money(data.StartingAmount)}, aportes de {Monthly(data.MonthlyContribution)} e inflação de {AnalyticsText.Percent(data.Settings.InflationRate)} a.a.");

    private async Task EditAsync()
    {
        if (_data is not { } data || await GoalDialog.EditAsync(this, data.Settings) is not { } settings) return;
        var messages = App.Host.Services.GetRequiredService<InfoBarService>();
        try
        {
            await Api.SaveProjectionSettingsAsync(settings);
            messages.Success("Meta e premissas salvas.");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            messages.Error($"Não foi possível salvar: {ex.Message}");
        }
    }
}
