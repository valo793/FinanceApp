namespace FinanceApp.Contracts.Analytics;

// Returns and rates are fractions: 0.0062 means 0.62%. Amounts are in BRL unless a currency is given.

/// <param name="Code">Stable code for the client; the message is ready to show.</param>
public sealed record DataWarningDto(string Code, string Message, Guid? InvestmentId = null);

/// <param name="Return">Net time-weighted return; null when nothing was invested in the period.</param>
/// <param name="RealReturn">Return above IPCA; null when IPCA is not available.</param>
/// <param name="Realized">Income plus the result of sales.</param>
/// <param name="Unrealized">Change in value of open positions.</param>
public sealed record PeriodPerformanceDto(
    decimal NetGain,
    decimal GrossGain,
    decimal Costs,
    decimal Realized,
    decimal Unrealized,
    double? Return,
    double? RealReturn);

/// <summary>One month of a series, with the totals accumulated since the start of the window.</summary>
/// <param name="NetGain">Null for references, which have no money behind them.</param>
public sealed record MonthPointDto(
    DateOnly From,
    DateOnly To,
    double? Return,
    double? RealReturn,
    double? CumulativeReturn,
    double? CumulativeRealReturn,
    decimal? NetGain = null,
    decimal? CumulativeNetGain = null);

public sealed record AnalyticsOverviewDto(
    DateOnly From,
    DateOnly To,
    decimal NetWorth,
    decimal Cash,
    decimal Invested,
    decimal NetContributions,
    PeriodPerformanceDto Performance,
    double? Inflation,
    IReadOnlyList<OverviewMonthDto> Months,
    IReadOnlyList<MoverDto> Movers,
    IReadOnlyList<DataWarningDto> Warnings);

/// <param name="NetCapital">Net worth without the investment gains made since the start of the window.</param>
/// <param name="NetContributions">Change in net worth that did not come from investment gains.</param>
public sealed record OverviewMonthDto(
    DateOnly From,
    DateOnly To,
    decimal NetWorth,
    decimal NetCapital,
    decimal Income,
    decimal Expenses,
    decimal CashFlow,
    decimal NetContributions,
    decimal NetGain);

/// <summary>Contribution of an asset to the result of the current month.</summary>
public sealed record MoverDto(Guid InvestmentId, string Name, decimal NetGain, double? Return);

public sealed record PortfolioPerformanceDto(
    DateOnly From,
    DateOnly To,
    PeriodPerformanceDto CurrentMonth,
    PeriodPerformanceDto Period,
    double? YearlyMoneyWeightedReturn,
    IReadOnlyList<MonthPointDto> Months,
    IReadOnlyList<AssetPerformanceDto> Assets,
    IReadOnlyList<GainShareDto> ByAssetType,
    IReadOnlyList<GainShareDto> ByInstitution,
    PortfolioFiltersDto Filters,
    IReadOnlyList<DataWarningDto> Warnings);

/// <param name="PriceSource">market, indexed, manual or unavailable.</param>
/// <param name="ReturnRank">1 for the best return of the period.</param>
public sealed record AssetPerformanceDto(
    Guid InvestmentId,
    string Name,
    string? Ticker,
    string AssetType,
    string Institution,
    string PriceSource,
    decimal Value,
    PeriodPerformanceDto Period,
    int? ReturnRank,
    IReadOnlyList<MonthPointDto> Months,
    IncomeTaxDto? Tax = null);

/// <summary>
/// Estimated taxes of a full redemption today, for fixed income taxed by the regressive table (absent for other assets
/// and from older APIs). NetValue is Value minus both taxes.
/// </summary>
/// <param name="NextRateCut">First day on which part of the position moves to a lower income tax rate.</param>
public sealed record IncomeTaxDto(decimal IncomeTax, decimal Iof, decimal NetValue, DateOnly? NextRateCut, decimal? NextRate);

/// <param name="Share">Part of the sum of gains and losses, both counted as positive.</param>
public sealed record GainShareDto(string Key, decimal NetGain, double Share);

/// <summary>Every option of the portfolio, whatever the filter in use.</summary>
public sealed record PortfolioFiltersDto(
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<string> Institutions,
    IReadOnlyList<AssetOptionDto> Assets);

public sealed record AssetOptionDto(Guid InvestmentId, string Name, string AssetType, string Institution);

public sealed record PortfolioComparisonDto(
    DateOnly From,
    DateOnly To,
    double? Return,
    double? RealReturn,
    double? Inflation,
    IReadOnlyList<MonthPointDto> Months,
    IReadOnlyList<ReferenceDto> References,
    IReadOnlyList<AssetComparisonDto> Assets,
    PortfolioFiltersDto Filters,
    IReadOnlyList<DataWarningDto> Warnings);

/// <param name="Code">cdi, cdb_110_cdi, ipca, selic, ibovespa, sp500_brl or personal_target.</param>
/// <param name="Return">Null when the reference has no data, or no personal target was set.</param>
/// <param name="Excess">Portfolio return minus this reference.</param>
public sealed record ReferenceDto(string Code, double? Return, double? Excess, IReadOnlyList<MonthPointDto> Months);

/// <param name="CdiReturn">CDI over the days in which the asset was held.</param>
public sealed record AssetComparisonDto(Guid InvestmentId, string Name, double? Return, double? CdiReturn, double? ExcessOverCdi);

public sealed record WatchlistAnalyticsDto(
    DateOnly From,
    DateOnly To,
    int MinimumSessions,
    IReadOnlyList<WatchlistAssetDto> Assets,
    IReadOnlyList<DataWarningDto> Warnings);

/// <param name="Rank">Research order; null without enough history.</param>
/// <param name="Indicators">Null without enough history.</param>
public sealed record WatchlistAssetDto(
    Guid InvestmentId,
    string Name,
    string? Ticker,
    string AssetType,
    string CurrencyCode,
    int? Rank,
    int Sessions,
    DateOnly? LastSession,
    WatchlistIndicatorsDto? Indicators,
    IReadOnlyList<WatchlistAlertDto> Alerts,
    IReadOnlyList<WatchlistPointDto> Months);

/// <param name="DistanceFromHigh">Last close against the highest close of the window.</param>
/// <param name="Trend">up, sideways or down.</param>
public sealed record WatchlistIndicatorsDto(
    decimal LastClose,
    decimal Average50,
    decimal Average200,
    double DistanceFromHigh,
    double MaxDrawdown,
    double YearlyVolatility,
    string Trend);

/// <param name="Code">above_range, below_range, averages_crossed_up or averages_crossed_down.</param>
public sealed record WatchlistAlertDto(string Code, decimal Value, decimal Reference);

/// <summary>Last session of a month.</summary>
public sealed record WatchlistPointDto(DateOnly Date, decimal Close, decimal? Average50, decimal? Average200);

/// <summary>Goal and assumptions of the projections. Null values were not informed yet.</summary>
public sealed record ProjectionSettingsDto(
    decimal? TargetAmount,
    DateOnly? TargetDate,
    decimal? MonthlyContribution,
    decimal? DesiredMonthlyIncome,
    double? PersonalReturnTarget,
    double WithdrawalRate = 0.04,
    double InflationRate = 0.04,
    double PessimisticRealReturn = 0.02,
    double BaseRealReturn = 0.04,
    double OptimisticRealReturn = 0.06);

/// <param name="Horizon">Target date, or ten years from now while there is none.</param>
/// <param name="ContributionIsEstimated">Average cash flow of the last closed months, used until the user informs a value.</param>
/// <param name="CapitalForDesiredIncome">In today's money.</param>
public sealed record GoalProjectionDto(
    decimal StartingAmount,
    DateOnly Horizon,
    int Months,
    decimal MonthlyContribution,
    bool ContributionIsEstimated,
    decimal? CapitalForDesiredIncome,
    ProjectionSettingsDto Settings,
    IReadOnlyList<DateOnly> Checkpoints,
    IReadOnlyList<ProjectionScenarioDto> Scenarios,
    IReadOnlyList<DataWarningDto> Warnings);

/// <param name="Code">pessimistic, base or optimistic.</param>
/// <param name="RealBalances">Balance on each checkpoint, in today's money.</param>
public sealed record ProjectionScenarioDto(
    string Code,
    double RealReturn,
    double NominalReturn,
    decimal RealBalance,
    decimal NominalBalance,
    decimal RealMonthlyIncome,
    decimal NominalMonthlyIncome,
    decimal? MinimumMonthlyContribution,
    IReadOnlyList<decimal> RealBalances);

/// <param name="EventType">opening, adjustment or split.</param>
public sealed record InvestmentEventDto(Guid Id, string EventType, DateOnly Date, decimal QuantityDelta, decimal CostDelta, decimal? SplitFactor);

/// <param name="Factor">New units per old unit: 2 for a 1:2 split, 0.1 for a 10:1 reverse split.</param>
public sealed record CreateSplitRequest(DateOnly Date, decimal Factor);
