using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Analytics;
using FinanceApp.Domain.Analytics;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Domain.Services;
using FinanceApp.Infrastructure.Persistence;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

/// <summary>Answers of the analytics screens. Rounding happens here and nowhere before.</summary>
public sealed class AnalyticsService(FinanceDbContext dbContext, PortfolioHistoryLoader histories, IClock clock) : IAnalyticsService
{
    private const int MaxMonths = 600;
    private const int DefaultHorizonMonths = 120;
    private const double CdbShareOfCdi = 1.10;

    public async Task<AnalyticsOverviewDto> GetOverviewAsync(Guid userId, int months, CancellationToken cancellationToken)
    {
        var history = await histories.LoadAsync(userId, cancellationToken);
        var portfolio = Combine(history.Assets, history.Today);
        var firstRecord = Earliest(history.Cash.Start, StartOf(portfolio)) ?? history.Today;
        var from = WindowStart(months, history.Today, firstRecord);
        var window = new ReturnWindow(portfolio, from, history);

        decimal NetWorthOn(DateOnly date) => history.Cash.BalanceOn(date) + portfolio.On(date).Value;

        var points = new List<OverviewMonthDto>();
        var previous = NetWorthOn(from.AddDays(-1));
        var gains = 0m;
        foreach (var month in Performance.ByMonth(portfolio, from, history.Today))
        {
            var netWorth = NetWorthOn(month.To);
            var flows = history.Transactions.Where(x => x.CompetenceDate >= month.From && x.CompetenceDate <= month.To).ToList();
            var income = flows.Where(x => x.TransactionType == TransactionTypes.Income).Sum(x => x.EffectiveAmount);
            var expenses = flows.Where(x => x.TransactionType == TransactionTypes.Expense).Sum(x => x.EffectiveAmount);
            gains += month.Gain;
            points.Add(new OverviewMonthDto(
                month.From, month.To,
                Money(netWorth), Money(netWorth - gains),
                Money(income), Money(expenses), Money(income - expenses),
                Money(netWorth - previous - month.Gain), Money(month.Gain)));
            previous = netWorth;
        }

        var thisMonth = new DateOnly(history.Today.Year, history.Today.Month, 1);
        var movers = history.Assets
            .Select(x => (x.Investment, Result: Performance.Summarize(x.Timeline, thisMonth, history.Today)))
            .Where(x => Money(x.Result.Gain) != 0)
            .OrderByDescending(x => Math.Abs(x.Result.Gain))
            .Select(x => new MoverDto(x.Investment.Id, x.Investment.Name, Money(x.Result.Gain), Fraction(x.Result.Return)))
            .ToList();

        var today = NetWorthOn(history.Today);
        return new AnalyticsOverviewDto(
            from, history.Today,
            Money(today), Money(history.Cash.BalanceOn(history.Today)), Money(portfolio.On(history.Today).Value),
            Money(today - NetWorthOn(from.AddDays(-1)) - gains),
            window.Period(from, history.Today),
            Fraction(window.Inflation(from, history.Today)),
            points, movers, [.. history.Warnings, .. window.Warnings]);
    }

    public async Task<PortfolioPerformanceDto> GetPerformanceAsync(Guid userId, AnalyticsFilter filter, CancellationToken cancellationToken)
    {
        var history = await histories.LoadAsync(userId, cancellationToken);
        var selected = Select(history.Assets, filter);
        var portfolio = Combine(selected, history.Today);
        var from = WindowStart(filter.Months, history.Today, StartOf(portfolio) ?? history.Today);
        var window = new ReturnWindow(portfolio, from, history);

        var assets = selected
            .Select(x => (Asset: x, Window: new ReturnWindow(x.Timeline, from, history)))
            .Where(x => x.Window.HasActivity)
            .Select(x => (x.Asset, x.Window, Period: x.Window.Period(from, history.Today)))
            .OrderByDescending(x => x.Period.NetGain)
            .ToList();
        var ranking = assets
            .Where(x => x.Period.Return.HasValue)
            .OrderByDescending(x => x.Period.Return)
            .Select((x, index) => (x.Asset.Investment.Id, Rank: index + 1))
            .ToDictionary(x => x.Id, x => x.Rank);

        var thisMonth = new DateOnly(history.Today.Year, history.Today.Month, 1);
        return new PortfolioPerformanceDto(
            from, history.Today,
            window.Period(thisMonth, history.Today),
            window.Period(from, history.Today),
            Fraction(Performance.MoneyWeightedReturn(portfolio, from, history.Today)),
            window.Points(),
            assets.ConvertAll(x => new AssetPerformanceDto(
                x.Asset.Investment.Id, x.Asset.Investment.Name, x.Asset.Investment.Ticker, x.Asset.Investment.AssetType,
                x.Asset.Institution, x.Asset.PriceSource,
                Money(x.Asset.Timeline.On(history.Today).Value),
                x.Period,
                ranking.TryGetValue(x.Asset.Investment.Id, out var rank) ? rank : null,
                x.Window.Points(),
                TaxOf(x.Asset))),
            Shares(assets.Select(x => (x.Asset.Investment.AssetType, x.Period.NetGain))),
            Shares(assets.Select(x => (x.Asset.Institution, x.Period.NetGain))),
            FiltersOf(history.Assets),
            [.. WarningsFor(history, selected), .. window.Warnings]);
    }

    public async Task<PortfolioComparisonDto> GetComparisonAsync(Guid userId, AnalyticsFilter filter, CancellationToken cancellationToken)
    {
        var history = await histories.LoadAsync(userId, cancellationToken);
        var selected = Select(history.Assets, filter);
        var portfolio = Combine(selected, history.Today);
        var from = WindowStart(filter.Months, history.Today, StartOf(portfolio) ?? history.Today);
        var window = new ReturnWindow(portfolio, from, history);
        var total = window.Period(from, history.Today);

        var quotes = await histories.LoadQuotesAsync([MarketSymbols.Ibovespa, MarketSymbols.Sp500], window.Base, cancellationToken);
        var settings = await FindSettingsAsync(userId, cancellationToken);
        var cdi = GrowthCurve.FromDailyRates(history.Indices.Cdi, window.Base, history.Today);

        ReferenceDto Reference(string code, Func<DateOnly, DateOnly, double?> growth)
        {
            var points = window.PointsOf(growth);
            var last = points.Count == 0 ? null : points[^1].CumulativeReturn;
            return new ReferenceDto(code, last, Fraction(total.Return - last), points);
        }

        var references = new List<ReferenceDto>
        {
            Reference("cdi", (a, b) => cdi?.Growth(a, b)),
            Reference("cdb_110_cdi", GrowthOf(GrowthCurve.FromDailyRates(history.Indices.Cdi, window.Base, history.Today, CdbShareOfCdi))),
            Reference("ipca", window.Inflation),
            Reference("selic", GrowthOf(GrowthCurve.FromDailyRates(history.Indices.Selic, window.Base, history.Today))),
            Reference("ibovespa", GrowthOf(MarketIn(quotes, MarketSymbols.Ibovespa))),
            Reference("sp500_brl", GrowthOf(MarketIn(quotes, MarketSymbols.Sp500))),
            Reference("personal_target", GrowthOf(settings?.PersonalReturnTarget is { } target
                ? GrowthCurve.FromYearlyRate((double)target, window.Base, history.Today)
                : null))
        };

        var assets = selected
            .Select(x => (x.Investment, Window: new ReturnWindow(x.Timeline, from, history)))
            .Where(x => x.Window.HasActivity)
            .Select(x =>
            {
                var result = x.Window.Period(from, history.Today).Return;
                var reference = cdi?.Growth(x.Window.Base, x.Window.LastHeldDay);
                return new AssetComparisonDto(x.Investment.Id, x.Investment.Name, result, Fraction(reference), Fraction(result - reference));
            })
            .OrderByDescending(x => x.ExcessOverCdi)
            .ToList();

        return new PortfolioComparisonDto(
            from, history.Today, total.Return, total.RealReturn, Fraction(window.Inflation(window.Base, history.Today)),
            window.Points(), references, assets, FiltersOf(history.Assets),
            [.. WarningsFor(history, selected), .. window.Warnings]);
    }

    public async Task<WatchlistAnalyticsDto> GetWatchlistAsync(Guid userId, int months, CancellationToken cancellationToken)
    {
        var today = clock.Today();
        var from = WindowStart(months == 0 ? 12 : months, today, DateOnly.MinValue);
        var investments = await dbContext.Investments.AsNoTracking()
            .Where(x => x.UserId == userId && x.IsActive && x.IsWatchlist)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);

        // The averages of the first month need 200 earlier sessions, about 10 calendar months.
        var quotes = await histories.LoadQuotesAsync(investments.Select(x => x.Ticker), from.AddMonths(-11), cancellationToken);
        var assets = investments.ConvertAll(x => WatchlistAsset(x, quotes.GetValueOrDefault(MarketSymbols.Normalize(x.Ticker)), from));

        var ranked = assets
            .Where(x => x.Indicators is not null)
            .OrderByDescending(x => x.Alerts.Count)
            .ThenBy(x => Array.IndexOf(["up", "sideways", "down"], x.Indicators!.Trend))
            .ThenBy(x => x.Name)
            .Select((x, index) => x with { Rank = index + 1 });
        return new WatchlistAnalyticsDto(
            from, today, PriceIndicators.MinimumSessions,
            [.. ranked, .. assets.Where(x => x.Indicators is null)],
            assets.Where(x => x.Sessions == 0)
                .Select(x => new DataWarningDto("quote_unavailable", $"{x.Name}: sem histórico de cotações.", x.InvestmentId))
                .ToList());
    }

    public async Task<GoalProjectionDto> GetProjectionAsync(Guid userId, CancellationToken cancellationToken)
    {
        var history = await histories.LoadAsync(userId, cancellationToken);
        var settings = await FindSettingsAsync(userId, cancellationToken) ?? new ProjectionSettings(userId);
        var starting = history.Cash.BalanceOn(history.Today) + Combine(history.Assets, history.Today).On(history.Today).Value;
        var contribution = settings.MonthlyContribution ?? AverageCashFlow(history);
        var horizon = settings.TargetDate is { } date && date > history.Today ? date : history.Today.AddMonths(DefaultHorizonMonths);
        var months = MonthsBetween(history.Today, horizon);
        var projection = new GoalProjection(starting, contribution, months, (double)settings.InflationRate, (double)settings.WithdrawalRate);

        ProjectionScenarioDto Scenario(string code, decimal realReturn)
        {
            var result = projection.Run((double)realReturn, settings.TargetAmount);
            return new ProjectionScenarioDto(
                code, result.RealReturn, Fraction(result.NominalReturn)!.Value,
                Money(result.RealBalance), Money(result.NominalBalance),
                Money(result.RealMonthlyIncome), Money(result.NominalMonthlyIncome),
                result.MinimumMonthlyContribution is { } minimum ? Money(minimum) : null,
                result.RealBalancesByYear.Select(Money).ToList());
        }

        return new GoalProjectionDto(
            Money(starting), horizon, months,
            Money(contribution), settings.MonthlyContribution is null,
            settings.DesiredMonthlyIncome is { } income ? Money(income * 12 / settings.WithdrawalRate) : null,
            ToDto(settings),
            GoalProjection.Checkpoints(months).Select(history.Today.AddMonths).ToList(),
            [
                Scenario("pessimistic", settings.PessimisticRealReturn),
                Scenario("base", settings.BaseRealReturn),
                Scenario("optimistic", settings.OptimisticRealReturn)
            ],
            history.Warnings);
    }

    public async Task<ProjectionSettingsDto> GetProjectionSettingsAsync(Guid userId, CancellationToken cancellationToken) =>
        ToDto(await FindSettingsAsync(userId, cancellationToken) ?? new ProjectionSettings(userId));

    public async Task<ProjectionSettingsDto> SaveProjectionSettingsAsync(Guid userId, ProjectionSettingsDto settings, CancellationToken cancellationToken)
    {
        Validate(settings, clock.Today());
        var entity = await FindSettingsAsync(userId, cancellationToken);
        if (entity is null)
        {
            entity = new ProjectionSettings(userId);
            dbContext.ProjectionSettings.Add(entity);
        }

        entity.Update(
            settings.TargetAmount, settings.TargetDate, settings.MonthlyContribution, settings.DesiredMonthlyIncome,
            (decimal?)settings.PersonalReturnTarget, (decimal)settings.WithdrawalRate, (decimal)settings.InflationRate,
            (decimal)settings.PessimisticRealReturn, (decimal)settings.BaseRealReturn, (decimal)settings.OptimisticRealReturn);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    private Task<ProjectionSettings?> FindSettingsAsync(Guid userId, CancellationToken cancellationToken) =>
        dbContext.ProjectionSettings.FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);

    private static void Validate(ProjectionSettingsDto x, DateOnly today)
    {
        var failures = new List<ValidationFailure>();
        void Require(bool valid, string property, string message)
        {
            if (!valid)
                failures.Add(new ValidationFailure(property, message));
        }

        Require(x.TargetAmount is null or > 0, nameof(x.TargetAmount), "A meta precisa ser maior que zero.");
        Require(x.TargetDate is null || (x.TargetDate > today && x.TargetDate <= today.AddYears(60)), nameof(x.TargetDate), "O prazo precisa estar entre amanhã e 60 anos.");
        Require(x.MonthlyContribution is null or >= 0, nameof(x.MonthlyContribution), "O aporte não pode ser negativo.");
        Require(x.DesiredMonthlyIncome is null or > 0, nameof(x.DesiredMonthlyIncome), "A renda desejada precisa ser maior que zero.");
        Require(x.PersonalReturnTarget is null or (> -0.5 and <= 1), nameof(x.PersonalReturnTarget), "A meta de rentabilidade precisa estar entre -50% e 100% ao ano.");
        Require(x.WithdrawalRate is > 0 and <= 1, nameof(x.WithdrawalRate), "A taxa de retirada precisa estar entre 0% e 100% ao ano.");
        Require(x.InflationRate is >= -0.1 and <= 1, nameof(x.InflationRate), "A inflação precisa estar entre -10% e 100% ao ano.");
        Require(x.PessimisticRealReturn > -0.5 && x.OptimisticRealReturn <= 1
                && x.PessimisticRealReturn <= x.BaseRealReturn && x.BaseRealReturn <= x.OptimisticRealReturn,
            nameof(x.BaseRealReturn), "Os retornos precisam crescer do cenário pessimista ao otimista, entre -50% e 100% ao ano.");
        if (failures.Count > 0)
            throw new ValidationException(failures);
    }

    private static ProjectionSettingsDto ToDto(ProjectionSettings x) => new(
        x.TargetAmount, x.TargetDate, x.MonthlyContribution, x.DesiredMonthlyIncome, (double?)x.PersonalReturnTarget,
        (double)x.WithdrawalRate, (double)x.InflationRate, (double)x.PessimisticRealReturn, (double)x.BaseRealReturn, (double)x.OptimisticRealReturn);

    /// <summary>Income minus expenses, averaged over up to 12 closed months since the first transaction.</summary>
    private static decimal AverageCashFlow(PortfolioHistory history)
    {
        var thisMonth = new DateOnly(history.Today.Year, history.Today.Month, 1);
        var flows = history.Transactions
            .Where(x => x.TransactionType is TransactionTypes.Income or TransactionTypes.Expense
                && x.CompetenceDate >= thisMonth.AddMonths(-12) && x.CompetenceDate < thisMonth)
            .ToList();
        if (flows.Count == 0)
            return 0;
        var first = flows.Min(x => x.CompetenceDate);
        var months = MonthsBetween(new DateOnly(first.Year, first.Month, 1), thisMonth);
        return Math.Max(0, flows.Sum(x => x.SignedAmount()) / months);
    }

    private static int MonthsBetween(DateOnly from, DateOnly to) =>
        Math.Max(1, (to.Year - from.Year) * 12 + to.Month - from.Month - (to.Day < from.Day ? 1 : 0));

    private static WatchlistAssetDto WatchlistAsset(Investment investment, QuoteHistory? quote, DateOnly from)
    {
        var series = quote?.Series;
        var indicators = series is null ? null : PriceIndicators.Calculate(series, from);
        var points = series is null ? [] : Enumerable.Range(0, series.Count)
            .Where(i => series.Dates[i] >= from)
            .GroupBy(i => (series.Dates[i].Year, series.Dates[i].Month), (_, sessions) => sessions.Last())
            .Select(i => new WatchlistPointDto(
                series.Dates[i], Price(series.Values[i]),
                PriceIndicators.AverageAt(series.Values, i, 50) is { } short50 ? Price(short50) : null,
                PriceIndicators.AverageAt(series.Values, i, 200) is { } long200 ? Price(long200) : null))
            .ToList();
        return new WatchlistAssetDto(
            investment.Id, investment.Name, investment.Ticker, investment.AssetType,
            quote?.CurrencyCode ?? investment.CurrencyCode,
            null, series?.Count ?? 0, series is { Count: > 0 } ? series.Dates[^1] : null,
            indicators is null ? null : new WatchlistIndicatorsDto(
                Price(indicators.LastClose), Price(indicators.Average50), Price(indicators.Average200),
                Fraction(indicators.DistanceFromHigh)!.Value, Fraction(indicators.MaxDrawdown)!.Value, Fraction(indicators.YearlyVolatility)!.Value,
                indicators.Trend.ToString().ToLowerInvariant()),
            indicators?.Alerts.Select(x => new WatchlistAlertDto(CodeOf(x.Kind), Price(x.Value), Price(x.Reference))).ToList() ?? [],
            points);
    }

    private static string CodeOf(PriceAlertKind kind) => kind switch
    {
        PriceAlertKind.AboveRange => "above_range",
        PriceAlertKind.BelowRange => "below_range",
        PriceAlertKind.AveragesCrossedUp => "averages_crossed_up",
        PriceAlertKind.AveragesCrossedDown => "averages_crossed_down",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };

    private static PriceSeries? MarketIn(IReadOnlyDictionary<string, QuoteHistory> quotes, string symbol) =>
        quotes.TryGetValue(symbol, out var quote) ? PortfolioHistoryLoader.InReais(quote, quotes) : null;

    private static Func<DateOnly, DateOnly, double?> GrowthOf(GrowthCurve? curve) => (from, to) => curve?.Growth(from, to);

    private static Func<DateOnly, DateOnly, double?> GrowthOf(PriceSeries? series) =>
        (from, to) => series?.ValueOn(from) is { } first and > 0 && series.ValueOn(to) is { } last ? (double)(last / first) - 1 : null;

    private static List<AssetHistory> Select(IReadOnlyList<AssetHistory> assets, AnalyticsFilter filter) => assets
        .Where(x => filter.InvestmentId is null || x.Investment.Id == filter.InvestmentId)
        .Where(x => string.IsNullOrWhiteSpace(filter.AssetType) || x.Investment.AssetType == filter.AssetType)
        .Where(x => string.IsNullOrWhiteSpace(filter.Institution) || x.Institution == filter.Institution)
        .ToList();

    private static PortfolioFiltersDto FiltersOf(IReadOnlyList<AssetHistory> assets) => new(
        assets.Select(x => x.Investment.AssetType).Distinct().Order().ToList(),
        assets.Select(x => x.Institution).Distinct().Order().ToList(),
        assets.Select(x => new AssetOptionDto(x.Investment.Id, x.Investment.Name, x.Investment.AssetType, x.Institution)).ToList());

    private static IEnumerable<DataWarningDto> WarningsFor(PortfolioHistory history, List<AssetHistory> selected) =>
        history.Warnings.Where(x => x.InvestmentId is { } id && selected.Any(asset => asset.Investment.Id == id));

    private static List<GainShareDto> Shares(IEnumerable<(string Key, decimal Gain)> gains)
    {
        var groups = gains.GroupBy(x => x.Key, (key, items) => (Key: key, Gain: items.Sum(x => x.Gain))).ToList();
        var total = groups.Sum(x => Math.Abs(x.Gain));
        return groups
            .OrderByDescending(x => x.Gain)
            .Select(x => new GainShareDto(x.Key, x.Gain, total == 0 ? 0 : Fraction((double)(Math.Abs(x.Gain) / total))!.Value))
            .ToList();
    }

    private static AssetTimeline Combine(IEnumerable<AssetHistory> assets, DateOnly today) =>
        AssetTimeline.Combine(assets.Select(x => x.Timeline), today);

    private static DateOnly? StartOf(AssetTimeline timeline) => timeline.IsEmpty ? null : timeline.Start;

    private static DateOnly? Earliest(DateOnly? a, DateOnly? b) => a is null || b < a ? b : a;

    /// <summary>First day of the oldest month, without empty months before the first record.</summary>
    private static DateOnly WindowStart(int months, DateOnly today, DateOnly firstRecord)
    {
        if (months is < 0 or > MaxMonths)
            throw new ValidationException([new ValidationFailure("months", $"O período precisa ter entre 0 e {MaxMonths} meses.")]);
        var firstMonth = new DateOnly(firstRecord.Year, firstRecord.Month, 1);
        if (months == 0)
            return firstMonth;
        var requested = new DateOnly(today.Year, today.Month, 1).AddMonths(1 - months);
        return requested > firstMonth ? requested : firstMonth;
    }

    private static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static IncomeTaxDto? TaxOf(AssetHistory asset)
    {
        if (asset.Tax is not { } tax) return null;
        decimal incomeTax = Money(tax.IncomeTax), iof = Money(tax.Iof);
        return new IncomeTaxDto(incomeTax, iof, Money(tax.Gross) - incomeTax - iof, tax.NextRateCut, tax.NextRate);
    }
    private static decimal Price(decimal value) => Math.Round(value, 6, MidpointRounding.AwayFromZero);
    private static double? Fraction(double? value) => value is { } x && double.IsFinite(x) ? Math.Round(x, 6) : null;

    /// <summary>Returns of a timeline in a window, side by side with inflation over the same days.</summary>
    private sealed class ReturnWindow
    {
        private readonly AssetTimeline _timeline;
        private readonly DateOnly _from;
        private readonly DateOnly _today;
        private readonly GrowthCurve? _inflation;

        public ReturnWindow(AssetTimeline timeline, DateOnly from, PortfolioHistory history)
        {
            _timeline = timeline;
            _from = from;
            _today = history.Today;
            Base = BaseOf(from);
            _inflation = GrowthCurve.FromMonthlyRates(history.Indices.Ipca, Base, _today);
        }

        /// <summary>Close from which references are measured: the eve of the window, or the first day with money invested.</summary>
        public DateOnly Base { get; }

        public bool HasActivity => Days().Any(x => _timeline.On(x) is { } day && (day.Value != 0 || day.Inflow != 0 || day.Outflow != 0 || day.Income != 0))
            || _timeline.On(_from.AddDays(-1)).Value != 0;

        /// <summary>Today, or the day on which the position was closed.</summary>
        public DateOnly LastHeldDay
        {
            get
            {
                var last = Days().LastOrDefault(x => _timeline.On(x).Value != 0);
                return last == default ? Base : last == _today ? _today : last.AddDays(1);
            }
        }

        public IReadOnlyList<DataWarningDto> Warnings => _inflation switch
        {
            null => [new("inflation_unavailable", "IPCA ainda não disponível; o retorno real não foi calculado.")],
            _ => [
                .. _inflation.MissingMonths.Select(PortfolioHistoryLoader.IpcaGapWarning),
                .. _inflation.EstimatedFrom is { } date
                    ? [new DataWarningDto("inflation_estimated", $"IPCA de {date:MM/yyyy} ainda não publicado; repetimos o último valor.")]
                    : Array.Empty<DataWarningDto>()
            ]
        };

        public double? Inflation(DateOnly from, DateOnly to) => _inflation?.Growth(from, to);

        public PeriodPerformanceDto Period(DateOnly from, DateOnly to)
        {
            var result = Performance.Summarize(_timeline, from, to);
            return new PeriodPerformanceDto(
                Money(result.Gain), Money(result.GrossGain), Money(result.Costs), Money(result.Realized), Money(result.Unrealized),
                Fraction(result.Return), Real(result.Return, BaseOf(from), to));
        }

        public List<MonthPointDto> Points()
        {
            var gains = 0m;
            double? growth = null;
            return Performance.ByMonth(_timeline, _from, _today).Select(month =>
            {
                gains += month.Gain;
                if (month.Return is { } value)
                    growth = (growth ?? 1) * (1 + value);
                return Point(month.From, month.To, month.Return, growth - 1) with { NetGain = Money(month.Gain), CumulativeNetGain = Money(gains) };
            }).ToList();
        }

        public List<MonthPointDto> PointsOf(Func<DateOnly, DateOnly, double?> growth) =>
            Performance.Months(_from, _today)
                .Select(month => Point(month.From, month.To, growth(BaseOf(month.From), month.To), growth(Base, month.To)))
                .ToList();

        private MonthPointDto Point(DateOnly from, DateOnly to, double? inMonth, double? total) => new(
            from, to, Fraction(inMonth), Real(inMonth, BaseOf(from), to), Fraction(total), Real(total, Base, to));

        private double? Real(double? nominal, DateOnly from, DateOnly to) =>
            nominal is { } value && _inflation is not null ? Fraction(Performance.RealReturn(value, _inflation.Growth(from, to))) : null;

        private DateOnly BaseOf(DateOnly from) => !_timeline.IsEmpty && _timeline.Start >= from ? _timeline.Start : from.AddDays(-1);

        private IEnumerable<DateOnly> Days()
        {
            for (var day = _from; day <= _today; day = day.AddDays(1))
                yield return day;
        }
    }
}
