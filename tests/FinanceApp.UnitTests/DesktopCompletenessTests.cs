using System.Net;
using System.Net.Http.Json;
using System.Runtime.Versioning;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Contracts.Common;
using FinanceApp.Contracts.Dashboards;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>The desktop shows everything the server has, with the server's figures (FI16, findings F7–F11), against a fake API.</summary>
[SupportedOSPlatform("windows")]
public sealed class DesktopCompletenessTests
{
    [Fact]
    public async Task A_user_with_250_entries_sees_the_250()
    {
        var entries = Enumerable.Range(1, 250).Select(i => new TransactionDto { Id = Guid.NewGuid(), Description = $"Gasto {i}", TransactionType = "expense" }).ToList();
        var api = Api(Enumerable.Range(1, 3).Select(page => (HttpMethod.Get, $"api/v1/transactions?page={page}&pageSize=100",
            Json(new PagedResult<TransactionDto> { Items = entries.Skip((page - 1) * 100).Take(100).ToList(), Page = page, PageSize = 100, TotalCount = 250 }))).ToArray());

        var all = await api.GetTransactionsAsync();

        all.Select(x => x.Id).Should().Equal(entries.Select(x => x.Id));
    }

    [Fact]
    public async Task An_entry_added_while_the_pages_are_read_does_not_show_twice()
    {
        var entries = Enumerable.Range(1, 101).Select(i => new TransactionDto { Id = Guid.NewGuid(), Description = $"Gasto {i}" }).ToList();
        // The second page is read after a new entry pushed the list down one place: its first row was the first page's last.
        var api = Api(
            (HttpMethod.Get, "api/v1/transactions?page=1&pageSize=100", Json(new PagedResult<TransactionDto> { Items = entries.Take(100).ToList(), Page = 1, PageSize = 100, TotalCount = 101 })),
            (HttpMethod.Get, "api/v1/transactions?page=2&pageSize=100", Json(new PagedResult<TransactionDto> { Items = entries.Skip(99).ToList(), Page = 2, PageSize = 100, TotalCount = 102 })));

        (await api.GetTransactionsAsync()).Select(x => x.Id).Should().Equal(entries.Select(x => x.Id));
    }

    [Fact]
    public async Task The_cards_show_the_servers_totals_for_the_month_and_nothing_when_it_fails()
    {
        var api = Api((HttpMethod.Get, "api/v1/dashboards/overview?from=2026-12-01&to=2026-12-31",
            Json(new DashboardOverviewDto { MonthIncome = 8_000m, MonthExpenses = 2_000m })));
        var viewModel = new TransactionsViewModel(api);

        await viewModel.LoadTotalsAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        viewModel.Totals.Should().Be(new TransactionsViewModel.PeriodTotals(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), 8_000m, 2_000m));

        await viewModel.LoadTotalsAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
        viewModel.Totals.Should().BeNull("the server did not answer for November");
    }

    [Fact]
    public void The_totals_cover_the_month_chosen_or_every_month_with_entries_up_to_now()
    {
        var today = new DateOnly(2026, 12, 16);
        TransactionsViewModel.TotalsPeriod(new DateOnly(2026, 2, 1), [], today).Should().Be((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)));
        TransactionsViewModel.TotalsPeriod(null, [new DateOnly(2025, 3, 9), new DateOnly(2027, 1, 5)], today)
            .Should().Be((new DateOnly(2025, 3, 1), new DateOnly(2027, 1, 31)));
        TransactionsViewModel.TotalsPeriod(null, [], today).Should().Be((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));
    }

    [Fact]
    public async Task The_calendar_uses_the_servers_dates_and_an_older_api_says_it_has_none()
    {
        var rule = Guid.NewGuid();
        var current = Api((HttpMethod.Get, "api/v1/recurring/occurrences?from=2027-01-01&to=2027-03-31",
            Json(new[] { new RecurringOccurrenceDto { RecurringId = rule, Date = new DateOnly(2027, 2, 28), Description = "Aluguel", Amount = 2_000m } })));
        (await current.GetRecurringOccurrencesAsync(new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 31)))!
            .Should().ContainSingle().Which.Date.Should().Be(new DateOnly(2027, 2, 28));

        var older = Api((HttpMethod.Get, "api/v1/recurring/occurrences?from=2027-01-01&to=2027-03-31", Status(HttpStatusCode.NotFound)));
        (await older.GetRecurringOccurrencesAsync(new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 31))).Should().BeNull();
    }

    [Fact]
    public void With_an_older_api_the_calendar_works_out_the_same_dates_for_running_rules_only()
    {
        var running = Rule("Aluguel", new DateOnly(2027, 1, 31), next: new DateOnly(2027, 2, 28));
        var paused = Rule("Freela", new DateOnly(2027, 1, 5), next: new DateOnly(2027, 1, 5), isPaused: true);

        RecurrenceDates.Occurrences([running, paused], new DateOnly(2027, 1, 1), new DateOnly(2027, 4, 30))
            .Select(x => x.Date).Should().Equal(new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31), new DateOnly(2027, 4, 30));
    }

    [Fact]
    public void Balances_in_another_currency_are_kept_apart_from_the_reais()
    {
        AccountDto Account(string currency, decimal balance, bool counted = true) => new()
        {
            Id = Guid.NewGuid(), Name = currency, CurrencyCode = currency, CurrentBalanceCached = balance, IsActive = true, IncludeInNetWorth = counted
        };

        var (reais, others) = AccountTotals.Of([Account("BRL", 1_000m), Account("USD", 200m), Account("usd", 50m), Account("EUR", -10m), Account("BRL", 999m, counted: false)]);

        reais.Should().Be(1_000m);
        others.Should().Equal(new AccountTotals.Total("EUR", -10m), new AccountTotals.Total("USD", 250m));
        AccountTotals.OthersText(others, hide: false).Should().Be("– EUR 10,00  ·  + USD 250,00 sem conversão");
        AccountTotals.OthersText(others, hide: true).Should().NotContain("250").And.NotContain("10,00");
        AccountTotals.OthersText([], hide: false).Should().BeEmpty();
        AccountTotals.Balance(1_250m, "USD", hide: false).Should().Be("USD 1.250,00", "a card in dollars never shows R$");
        AccountTotals.Balance(1_250m, "BRL", hide: false).Should().Be(1_250m.ToString("C2", new System.Globalization.CultureInfo("pt-BR")));
        AccountTotals.Balance(1_250m, "USD", hide: true).Should().Be("USD —");
    }

    [Theory]
    [InlineData("current_month", 1)]
    [InlineData("last_3_months", 3)]
    [InlineData("last_6_months", 6)]
    [InlineData("last_12_months", 12)]
    [InlineData("something_new", null)]
    [InlineData(null, null)]
    public void The_default_period_of_the_settings_becomes_months_of_the_overview(string? preference, int? months) =>
        DefaultPeriod.Months(preference).Should().Be(months);

    private static RecurringDto Rule(string description, DateOnly start, DateOnly next, bool isPaused = false) => new()
    {
        Id = Guid.NewGuid(), Description = description, TransactionKind = "expense", Frequency = "monthly", IntervalValue = 1,
        StartDate = start, NextRunDate = next, DefaultAmount = 100m, IsActive = true, IsPaused = isPaused
    };

    // ---- fake API --------------------------------------------------------------------------------

    private static ApiClient Api(params (HttpMethod Method, string Path, Func<HttpResponseMessage> Answer)[] routes) =>
        new(new Uri("http://127.0.0.1:5999/"), new FakeApi(routes),
            new SessionStorage(Path.Combine(Path.GetTempPath(), "financeapp-completeness-" + Guid.NewGuid().ToString("N"))));

    private static Func<HttpResponseMessage> Status(HttpStatusCode status) => () => new HttpResponseMessage(status);

    private static Func<HttpResponseMessage> Json<T>(T body) => () => new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    /// <summary>Answers the listed routes; any other request fails with 503.</summary>
    private sealed class FakeApi((HttpMethod Method, string Path, Func<HttpResponseMessage> Answer)[] routes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery.TrimStart('/');
            var route = routes.FirstOrDefault(r => r.Method == request.Method && r.Path == path);
            return Task.FromResult(route.Answer?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
