using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Dashboards;
using FinanceApp.Domain.Analytics;
using FinanceApp.Domain.Enums;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

/// <summary>
/// The Dashboard summary, computed by the same engine as the analytics overview: net worth from the accounts
/// that count in it plus the positions rebuilt from the ledger, valued at market prices.
/// </summary>
public sealed class DashboardService(FinanceDbContext dbContext, PortfolioHistoryLoader histories) : IDashboardService
{
    public async Task<DashboardOverviewDto> GetOverviewAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var history = await histories.LoadAsync(userId, cancellationToken);
        var portfolio = AssetTimeline.Combine(history.Assets.Select(x => x.Timeline), history.Today);

        // A past period is shown as it ended; the current one as it is today.
        var asOf = to < history.Today ? to : history.Today;
        var before = from.AddDays(-1) < asOf ? from.AddDays(-1) : asOf;
        decimal Invested(DateOnly date) => portfolio.On(date).Value;
        decimal NetWorth(DateOnly date) => history.Cash.BalanceOn(date) + Invested(date);

        var countedAccounts = await dbContext.Accounts.AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.IsActive && x.IncludeInNetWorth)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var transactions = await dbContext.Transactions.AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.CompetenceDate >= from && x.CompetenceDate <= to)
            .ToListAsync(cancellationToken);
        var expenseCategories = await dbContext.ExpenseCategories.AsNoTracking()
            .Where(x => x.UserId == userId)
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var confirmed = transactions.Where(x => x.Status == TransactionStatuses.Confirmed).ToList();
        var planned = transactions
            .Where(x => x.Status == TransactionStatuses.Planned && x.AccountId is { } account && countedAccounts.Contains(account))
            .ToList();
        var income = Sum(confirmed, TransactionTypes.Income);
        var expenses = Sum(confirmed, TransactionTypes.Expense);

        var invested = Money(Invested(asOf));
        var netWorth = Money(NetWorth(asOf));
        var initial = Money(NetWorth(before));
        var investmentResult = Money(from <= asOf ? Performance.Summarize(portfolio, from, asOf).Gain : 0m);
        // What neither the month's flows nor the investments explain: an account opened in the period, transfers
        // to accounts kept out of the net worth. Shown as it is, never as a market result.
        var other = netWorth - initial - (income - expenses) - investmentResult;

        var spending = confirmed.Where(x => x.TransactionType == TransactionTypes.Expense).ToList();
        var expenseByCategory = spending
            .GroupBy(x => x.ExpenseCategoryId)
            .Select(g =>
            {
                var category = g.Key is { } id && expenseCategories.TryGetValue(id, out var found) ? found : null;
                var amount = g.Sum(x => x.EffectiveAmount);
                return new CategoryAmountDto
                {
                    Name = category?.Name ?? "Sem categoria",
                    Amount = amount,
                    Percentage = expenses == 0 ? 0 : Math.Round(amount / expenses * 100, 1, MidpointRounding.AwayFromZero),
                    BudgetLimit = category?.MonthlyBudgetLimit
                };
            })
            .OrderByDescending(x => x.Amount)
            .ToList();

        var cashflow = confirmed
            .GroupBy(x => x.CompetenceDate)
            .OrderBy(x => x.Key)
            .Select(g =>
            {
                var dayIncome = Sum(g, TransactionTypes.Income);
                var dayExpense = Sum(g, TransactionTypes.Expense);
                return new TimeSeriesPointDto { Date = g.Key, Income = dayIncome, Expense = dayExpense, Balance = dayIncome - dayExpense };
            })
            .ToList();

        var netWorthSeries = new List<NetWorthPointDto>();
        for (var day = from <= asOf ? from : asOf; day <= asOf; day = day.AddDays(1))
            netWorthSeries.Add(new NetWorthPointDto { Date = day, Balance = Money(NetWorth(day)) });

        var waterfall = new List<WaterfallPointDto>
        {
            new() { Label = "Inicial", Value = initial, Type = "start" },
            new() { Label = "Receitas", Value = income, Type = "increase" },
            new() { Label = "Despesas", Value = expenses, Type = "decrease" },
            Step("Investimentos", investmentResult)
        };
        if (other != 0)
            waterfall.Add(Step("Outros movimentos", other));
        waterfall.Add(new() { Label = "Final", Value = netWorth, Type = "end" });

        var projected = netWorth + Sum(planned, TransactionTypes.Income) - Sum(planned, TransactionTypes.Expense);
        return new DashboardOverviewDto
        {
            CurrentBalance = netWorth,
            ProjectedBalance = projected,
            AvailableBalance = netWorth - invested,
            ProjectedAvailableBalance = projected - invested,
            MonthIncome = income,
            MonthExpenses = expenses,
            NetResult = income - expenses,
            InvestedNetWorth = invested,
            PendingRecurrences = transactions.Count(x => x.Status == TransactionStatuses.Planned),
            CriticalAlerts = 0, // Not computed; kept for clients that read the field.
            ExpenseByCategory = expenseByCategory,
            CashflowSeries = cashflow,
            NetWorthSeries = netWorthSeries,
            WaterfallSeries = waterfall
        };
    }

    private static decimal Sum(IEnumerable<Domain.Entities.Transaction> transactions, string type) =>
        transactions.Where(x => x.TransactionType == type).Sum(x => x.EffectiveAmount);

    private static WaterfallPointDto Step(string label, decimal value) =>
        new() { Label = label, Value = Math.Abs(value), Type = value < 0 ? "decrease" : "increase" };

    private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
