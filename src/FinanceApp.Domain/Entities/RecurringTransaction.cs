using FinanceApp.Domain.Common;

namespace FinanceApp.Domain.Entities;

public sealed class RecurringTransaction : BaseEntity
{
    public Guid UserId { get; private set; }
    public string TransactionKind { get; private set; } = "expense";
    public Guid AccountId { get; private set; }
    public Guid? IncomeCategoryId { get; private set; }
    public Guid? ExpenseCategoryId { get; private set; }
    public string Description { get; private set; } = string.Empty;
    public string Frequency { get; private set; } = "monthly";
    public int IntervalValue { get; private set; } = 1;
    public short? DayOfMonth { get; private set; }
    public short? DayOfWeek { get; private set; }
    public bool UseLastBusinessDay { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public DateOnly NextRunDate { get; private set; }
    public decimal DefaultAmount { get; private set; }
    public string CurrencyCode { get; private set; } = "BRL";
    public bool AutoConfirm { get; private set; }
    public bool IsPaused { get; private set; }
    public bool IsActive { get; private set; } = true;

    private RecurringTransaction() { }

    public RecurringTransaction(Guid userId, Guid accountId, string transactionKind, string description, string frequency, DateOnly startDate, DateOnly nextRunDate, decimal defaultAmount, string currencyCode, Guid? incomeCategoryId = null, Guid? expenseCategoryId = null, int intervalValue = 1, DateOnly? endDate = null, bool autoConfirm = false)
    {
        UserId = userId;
        AccountId = accountId;
        TransactionKind = transactionKind;
        Description = description;
        Frequency = frequency;
        IntervalValue = Math.Max(1, intervalValue);
        StartDate = startDate;
        DayOfMonth = (short)startDate.Day;
        EndDate = endDate;
        NextRunDate = nextRunDate;
        DefaultAmount = defaultAmount;
        CurrencyCode = currencyCode;
        IncomeCategoryId = incomeCategoryId;
        ExpenseCategoryId = expenseCategoryId;
        AutoConfirm = autoConfirm;
    }

    public bool ShouldRunOn(DateOnly date) =>
        IsActive && !IsPaused && NextRunDate <= date && (EndDate is null || NextRunDate <= EndDate);

    public void Pause()
    {
        IsPaused = true;
        Touch();
    }

    public void Resume()
    {
        IsPaused = false;
        Touch();
    }

    /// <summary>
    /// Replaces every field. The next date is kept when the schedule did not change; otherwise it becomes the first
    /// date of the new schedule that is not before the old next date (or the new start, when nothing ran yet).
    /// </summary>
    public void Update(Guid accountId, string transactionKind, string description, string frequency, int intervalValue, DateOnly startDate, DateOnly? endDate, decimal defaultAmount, string currencyCode, Guid? incomeCategoryId, Guid? expenseCategoryId, bool autoConfirm)
    {
        var nothingRanYet = NextRunDate == StartDate;
        var scheduleChanged = frequency != Frequency || Math.Max(1, intervalValue) != IntervalValue || startDate != StartDate;
        var previousNext = NextRunDate;

        AccountId = accountId;
        TransactionKind = transactionKind;
        Description = description;
        Frequency = frequency;
        IntervalValue = Math.Max(1, intervalValue);
        StartDate = startDate;
        DayOfMonth = (short)startDate.Day;
        EndDate = endDate;
        DefaultAmount = defaultAmount;
        CurrencyCode = currencyCode;
        IncomeCategoryId = incomeCategoryId;
        ExpenseCategoryId = expenseCategoryId;
        AutoConfirm = autoConfirm;

        if (scheduleChanged)
            NextRunDate = FirstOnOrAfter(nothingRanYet ? startDate : (startDate > previousNext ? startDate : previousNext));
        Touch();
    }

    /// <summary>
    /// Older versions moved a monthly series off its day (31/01 -> 28/02 -> 28/03). This puts the next date back on
    /// the schedule, within the same month (28/03 -> 31/03), so no month gets two entries.
    /// </summary>
    public void AlignToSchedule()
    {
        var aligned = FirstOnOrAfter(NextRunDate);
        if (aligned == NextRunDate)
            return;
        NextRunDate = aligned;
        Touch();
    }

    /// <summary>Moves to the next date of the schedule.</summary>
    public void Advance()
    {
        NextRunDate = FirstOnOrAfter(NextRunDate.AddDays(1));
        Touch();
    }

    /// <summary>
    /// The first date of the schedule on or after <paramref name="date"/>. Every date is counted from the start, so a
    /// series on the 31st falls on the last day of shorter months and goes back to the 31st after them.
    /// </summary>
    public DateOnly FirstOnOrAfter(DateOnly date)
    {
        if (date <= StartDate)
            return StartDate;

        var stepDays = Frequency switch
        {
            "daily" => 1,
            "weekly" => 7,
            "biweekly" => 14,
            _ => 0
        } * IntervalValue;
        if (stepDays > 0)
        {
            var steps = (date.DayNumber - StartDate.DayNumber + stepDays - 1) / stepDays;
            return StartDate.AddDays(steps * stepDays);
        }

        // Monthly, yearly and anything unknown (treated as monthly, as before).
        var stepMonths = (Frequency == "yearly" ? 12 : 1) * IntervalValue;
        var monthsApart = (date.Year - StartDate.Year) * 12 + date.Month - StartDate.Month;
        var k = Math.Max(0, monthsApart / stepMonths);
        while (OnMonth(k * stepMonths) < date)
            k++;
        return OnMonth(k * stepMonths);
    }

    private DateOnly OnMonth(int monthsAfterStart)
    {
        var first = new DateOnly(StartDate.Year, StartDate.Month, 1).AddMonths(monthsAfterStart);
        var anchor = DayOfMonth is > 0 ? DayOfMonth.Value : StartDate.Day;
        return first.AddDays(Math.Min(anchor, DateTime.DaysInMonth(first.Year, first.Month)) - 1);
    }
}
