using System.Net;
using System.Runtime.Versioning;
using System.Text;
using FinanceApp.Desktop.Services;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>The Carteira shows only the person's own figures (FI00 findings SIM-01 and SIM-12).</summary>
public sealed class PortfolioFiguresTests
{
    [Fact]
    public void A_crypto_only_portfolio_plans_with_its_crypto_and_nothing_invented()
    {
        var classes = RebalancePlanner.Classes([("crypto", 1_200m), ("crypto", 300m)]);

        classes.Should().ContainSingle().Which.Should().Be(new RebalanceClass("Cripto", 1_500m, 100));
        classes.Sum(x => x.Value).Should().Be(1_500m);
    }

    [Fact]
    public void An_empty_portfolio_has_no_classes()
    {
        RebalancePlanner.Classes([]).Should().BeEmpty();
        RebalancePlanner.Plan([], 5_000m).Should().BeEmpty();
    }

    [Fact]
    public void Every_asset_counts_so_the_planner_adds_up_to_the_portfolio()
    {
        (string?, decimal)[] assets = [("cdb", 600m), ("lca", 400m), ("tesouro", 500m), ("stock", 2_000m), ("fii", 700m), ("crypto", 300m), ("fund", 400m), ("bond", 100m)];

        var classes = RebalancePlanner.Classes(assets);

        classes.Sum(x => x.Value).Should().Be(5_000m);
        classes.Select(x => x.Name).Should().Equal("Ações", "Renda fixa", "FIIs", "Fundos", "Cripto", "Outros");
    }

    [Fact]
    public void Untouched_targets_spread_a_contribution_by_the_current_shares()
    {
        var classes = RebalancePlanner.Classes([("stock", 6_000m), ("cdb", 4_000m)]);

        var plan = RebalancePlanner.Plan(classes, 1_000m);

        plan.Should().OnlyContain(x => x.Action == RebalancePlanner.Aportar);
        plan.Sum(x => x.Value).Should().Be(1_000m);
        plan.Single(x => x.ClassName == "Ações").Value.Should().Be(600m);
    }

    [Fact]
    public void Untouched_targets_add_up_to_100_even_when_shares_do_not_round_evenly()
    {
        var classes = RebalancePlanner.Classes([("fund", 64_200m), ("fii", 12_300m), ("stock", 7_900m)]);

        RebalancePlanner.TargetSum(classes).Should().Be(100);
        var plan = RebalancePlanner.Plan(classes, 5_000m);
        plan.Should().OnlyContain(x => x.Action == RebalancePlanner.Aportar);
        plan.Sum(x => x.Value).Should().BeApproximately(5_000m, 0.01m);
    }

    [Fact]
    public void Targets_move_the_contribution_and_show_what_is_above_its_target()
    {
        var targets = new Dictionary<string, double> { ["Ações"] = 40, ["Renda fixa"] = 60 };
        var classes = RebalancePlanner.Classes([("stock", 6_000m), ("cdb", 4_000m)], targets);

        var plan = RebalancePlanner.Plan(classes, 1_000m);

        // 11.000 in all: Renda fixa should hold 6.600 (gets the 1.000 and still lacks 1.600); Ações holds 1.600 too many.
        plan.Should().Equal(
            new RebalanceStep("Renda fixa", RebalancePlanner.Aportar, 1_000m),
            new RebalanceStep("Renda fixa", RebalancePlanner.FaltaInvestir, 1_600m),
            new RebalanceStep("Ações", RebalancePlanner.Excesso, 1_600m));
        RebalancePlanner.TargetSum(classes).Should().Be(100);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Targets_are_kept_per_person_on_this_device()
    {
        var folder = Path.Combine(Path.GetTempPath(), "financeapp-rebalance-" + Guid.NewGuid().ToString("N"));
        try
        {
            var token = Token("person-a");
            new RebalanceTargets(folder, () => token).Save([new RebalanceClass("Cripto", 1_500m, 25)]);

            new RebalanceTargets(folder, () => token).Load().Should().Equal(new Dictionary<string, double> { ["Cripto"] = 25 });
            new RebalanceTargets(folder, () => Token("person-b")).Load().Should().BeEmpty();
            File.ReadAllText(Directory.GetFiles(Path.Combine(folder, "rebalance")).Single()).Should().NotContain("1500");
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("1M", 1)]
    [InlineData("3M", 3)]
    [InlineData("1Y", 12)]
    [InlineData("ALL", 0)]
    public void Each_range_asks_the_server_for_its_window(string range, int months) =>
        HistoryFigure.MonthsOf(range).Should().Be(months);

    [Fact]
    public void The_history_caption_is_the_portfolio_return_not_a_sum_of_unit_prices()
    {
        // 1 share at 400 rising 10% and 1.000 shares at 10 standing still: 10.400 → 10.440 is +0,38%.
        // Adding up unit prices (410 → 450) would have shown +9,76%.
        HistoryFigure.Caption(0.003846, unavailable: false).Should().Be("Histórico +0,38% ·");
        HistoryFigure.Caption(-0.0125, unavailable: false).Should().Be("Histórico −1,25% ·");
        HistoryFigure.Caption(null, unavailable: false).Should().Be("Histórico em formação ·");
        HistoryFigure.Caption(null, unavailable: true).Should().Be("Histórico indisponível ·");
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task The_history_return_comes_from_analytics_performance()
    {
        string? asked = null;
        var api = new ApiClient(new Uri("http://127.0.0.1:5999/"), new Answer(request =>
        {
            asked = request.RequestUri!.PathAndQuery;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(PerformanceJson(0.003846), Encoding.UTF8, "application/json")
            };
        }), new SessionStorage(Path.Combine(Path.GetTempPath(), "financeapp-history-" + Guid.NewGuid().ToString("N"))));

        var value = await api.GetPortfolioReturnAsync(3);

        asked.Should().Be("/api/v1/analytics/performance?months=3");
        value.Should().Be(0.003846);
    }

    private static string Token(string subject)
    {
        static string Part(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{Part("{\"alg\":\"none\"}")}.{Part($"{{\"sub\":\"{subject}\"}}")}.x";
    }

    private static string PerformanceJson(double periodReturn)
    {
        const string zero = """{"netGain":0,"grossGain":0,"costs":0,"realized":0,"unrealized":0,"return":null,"realReturn":null}""";
        var period = $$"""{"netGain":40,"grossGain":40,"costs":0,"realized":0,"unrealized":40,"return":{{periodReturn.ToString(System.Globalization.CultureInfo.InvariantCulture)}},"realReturn":null}""";
        return $$"""
            {"from":"2026-10-01","to":"2026-12-16","currentMonth":{{zero}},"period":{{period}},"yearlyMoneyWeightedReturn":null,
             "months":[],"assets":[],"byAssetType":[],"byInstitution":[],
             "filters":{"assetTypes":[],"institutions":[],"assets":[]},"warnings":[]}
            """;
    }

    private sealed class Answer(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}
