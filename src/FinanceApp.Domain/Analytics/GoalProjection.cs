namespace FinanceApp.Domain.Analytics;

public sealed record ScenarioResult(
    double RealReturn,
    double NominalReturn,
    decimal RealBalance,
    decimal NominalBalance,
    decimal RealMonthlyIncome,
    decimal NominalMonthlyIncome,
    decimal? MinimumMonthlyContribution,
    IReadOnlyList<decimal> RealBalancesByYear);

/// <summary>
/// Compound growth in today's money, with contributions at the end of each month that follow
/// inflation. Returns are constant: this is a simulation, not a forecast.
/// </summary>
public sealed record GoalProjection(decimal StartingAmount, decimal MonthlyContribution, int Months, double Inflation, double WithdrawalRate)
{
    public ScenarioResult Run(double yearlyRealReturn, decimal? target)
    {
        var real = BalanceAfter(Months, yearlyRealReturn);
        var inflation = (decimal)Math.Pow(1 + Inflation, Months / 12.0);
        var monthlyWithdrawal = (decimal)(WithdrawalRate / 12);
        return new ScenarioResult(
            yearlyRealReturn,
            (1 + yearlyRealReturn) * (1 + Inflation) - 1,
            real,
            real * inflation,
            real * monthlyWithdrawal,
            real * inflation * monthlyWithdrawal,
            target is { } amount ? MinimumContribution(amount, yearlyRealReturn) : null,
            Checkpoints(Months).Select(month => BalanceAfter(month, yearlyRealReturn)).ToList());
    }

    /// <summary>Months of each yearly point, the start and the horizon included.</summary>
    public static IEnumerable<int> Checkpoints(int months) =>
        Enumerable.Range(0, (months + 11) / 12 + 1).Select(year => Math.Min(year * 12, months));

    private decimal BalanceAfter(int months, double yearlyReturn) =>
        StartingAmount * (decimal)Math.Pow(1 + yearlyReturn, months / 12.0)
        + MonthlyContribution * (decimal)AnnuityFactor(months, yearlyReturn);

    private decimal? MinimumContribution(decimal target, double yearlyReturn)
    {
        if (Months == 0)
            return null;
        var missing = target - StartingAmount * (decimal)Math.Pow(1 + yearlyReturn, Months / 12.0);
        return Math.Max(0, missing / (decimal)AnnuityFactor(Months, yearlyReturn));
    }

    /// <summary>Future value of 1 contributed at the end of every month.</summary>
    private static double AnnuityFactor(int months, double yearlyReturn)
    {
        var monthly = Math.Pow(1 + yearlyReturn, 1 / 12.0) - 1;
        return monthly == 0 ? months : (Math.Pow(1 + monthly, months) - 1) / monthly;
    }
}
