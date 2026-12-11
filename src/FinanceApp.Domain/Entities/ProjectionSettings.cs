namespace FinanceApp.Domain.Entities;

/// <summary>Goal and model assumptions of the projections screen. Rates are yearly fractions.</summary>
public sealed class ProjectionSettings
{
    public Guid UserId { get; private set; }
    public decimal? TargetAmount { get; private set; }
    public DateOnly? TargetDate { get; private set; }
    public decimal? MonthlyContribution { get; private set; }
    public decimal? DesiredMonthlyIncome { get; private set; }
    public decimal? PersonalReturnTarget { get; private set; }
    public decimal WithdrawalRate { get; private set; } = 0.04m;
    public decimal InflationRate { get; private set; } = 0.04m;
    public decimal PessimisticRealReturn { get; private set; } = 0.02m;
    public decimal BaseRealReturn { get; private set; } = 0.04m;
    public decimal OptimisticRealReturn { get; private set; } = 0.06m;
    public DateTimeOffset UpdatedAt { get; private set; } = DateTimeOffset.UtcNow;

    private ProjectionSettings() { }

    public ProjectionSettings(Guid userId) => UserId = userId;

    public void Update(
        decimal? targetAmount,
        DateOnly? targetDate,
        decimal? monthlyContribution,
        decimal? desiredMonthlyIncome,
        decimal? personalReturnTarget,
        decimal withdrawalRate,
        decimal inflationRate,
        decimal pessimisticRealReturn,
        decimal baseRealReturn,
        decimal optimisticRealReturn)
    {
        TargetAmount = targetAmount;
        TargetDate = targetDate;
        MonthlyContribution = monthlyContribution;
        DesiredMonthlyIncome = desiredMonthlyIncome;
        PersonalReturnTarget = personalReturnTarget;
        WithdrawalRate = withdrawalRate;
        InflationRate = inflationRate;
        PessimisticRealReturn = pessimisticRealReturn;
        BaseRealReturn = baseRealReturn;
        OptimisticRealReturn = optimisticRealReturn;
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
