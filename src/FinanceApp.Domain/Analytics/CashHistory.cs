using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Domain.Services;

namespace FinanceApp.Domain.Analytics;

/// <summary>Balance of the accounts that count in the net worth, on any date.</summary>
public sealed class CashHistory
{
    private readonly List<(DateOnly Date, decimal Amount)> _movements = [];

    /// <param name="openedOn">Date on which an account was registered; an older transaction moves it back.</param>
    public CashHistory(IEnumerable<Account> accounts, IReadOnlyList<Transaction> transactions, Func<Account, DateOnly> openedOn)
    {
        var confirmed = transactions.Where(x => !x.IsDeleted && x.Status == TransactionStatuses.Confirmed).ToList();
        foreach (var account in accounts.Where(x => x.IncludeInNetWorth && x.IsActive && !x.IsDeleted))
        {
            var own = confirmed.Where(x => x.AccountId == account.Id || x.DestinationAccountId == account.Id).ToList();
            var opening = own.Select(x => x.CompetenceDate).Append(openedOn(account)).Min();
            _movements.Add((opening, account.OpeningBalance));
            _movements.AddRange(own.Select(x => (x.CompetenceDate, BalanceCalculator.CalculateConfirmedDelta([x], account.Id))));
        }
    }

    public DateOnly? Start => _movements.Count == 0 ? null : _movements.Min(x => x.Date);

    public decimal BalanceOn(DateOnly date) => _movements.Where(x => x.Date <= date).Sum(x => x.Amount);
}
