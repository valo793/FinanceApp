using System.Globalization;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Analytics;
using FinanceApp.Domain.Analytics;
using FinanceApp.Domain.Entities;
using FinanceApp.Domain.Enums;
using FinanceApp.Domain.Services;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

/// <param name="Tax">Taxes a full redemption today would pay, for fixed income taxed by the regressive table.</param>
public sealed record AssetHistory(Investment Investment, string Institution, string PriceSource, AssetTimeline Timeline, TaxEstimate? Tax = null);

public sealed record QuoteHistory(string CurrencyCode, PriceSeries Series);

/// <summary>Everything the analytics need about one user, rebuilt day by day from what was registered.</summary>
public sealed record PortfolioHistory(
    DateOnly Today,
    IReadOnlyList<AssetHistory> Assets,
    IReadOnlyList<Transaction> Transactions,
    CashHistory Cash,
    IndexHistory Indices,
    IReadOnlyList<DataWarningDto> Warnings);

public sealed record IndexHistory(
    IReadOnlyDictionary<DateOnly, decimal> Cdi,
    IReadOnlyDictionary<DateOnly, decimal> Selic,
    IReadOnlyDictionary<DateOnly, decimal> Ipca);

public sealed class PortfolioHistoryLoader(FinanceDbContext dbContext, IClock clock)
{
    private const string WithoutInstitution = "Sem custódia vinculada";
    private const int StaleQuoteDays = 7; // Longer than any holiday break of the exchanges.
    private const int SplitMatchDays = 7; // A split registered by hand may be dated a few days off the ex-date.

    public async Task<PortfolioHistory> LoadAsync(Guid userId, CancellationToken cancellationToken)
    {
        var today = clock.Today();

        // A deleted asset leaves the analytics, unless it was sold: its result is part of the past.
        var investments = await dbContext.Investments.AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsWatchlist && (x.IsActive || x.Quantity == 0))
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);
        var accounts = await dbContext.Accounts.AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsDeleted)
            .ToListAsync(cancellationToken);
        var transactions = await dbContext.Transactions.AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.Status == TransactionStatuses.Confirmed && x.CompetenceDate <= today)
            .ToListAsync(cancellationToken);
        var events = (await dbContext.InvestmentEvents.AsNoTracking()
            .Where(x => x.UserId == userId)
            .ToListAsync(cancellationToken)).ToLookup(x => x.InvestmentId);
        var marks = (await dbContext.InvestmentPriceMarks.AsNoTracking()
            .Where(x => x.UserId == userId)
            .ToListAsync(cancellationToken)).ToLookup(x => x.InvestmentId);

        var operations = transactions.Where(x => x.InvestmentId.HasValue).ToLookup(x => x.InvestmentId!.Value);
        var ledgers = investments
            .Select(x => (Investment: x, Ledger: PositionLedger.Build(operations[x.Id], events[x.Id])))
            .Where(x => x.Ledger.Count > 0 && x.Ledger[0].Date <= today)
            .ToList();

        var start = ledgers.Select(x => x.Ledger[0].Date).Append(today).Min();
        var quotes = await LoadQuotesAsync(ledgers.Select(x => x.Investment.Ticker), start, cancellationToken);
        var indices = await LoadIndicesAsync(start, cancellationToken);
        var symbols = ledgers.Select(x => MarketSymbols.Normalize(x.Investment.Ticker)).Where(x => x.Length > 0).Distinct().ToList();
        var splits = (await dbContext.MarketSplits.AsNoTracking()
            .Where(x => symbols.Contains(x.Symbol) && x.ExDate >= start && x.ExDate <= today)
            .ToListAsync(cancellationToken)).ToLookup(x => x.Symbol);
        var institutions = accounts.ToDictionary(x => x.Id, x => string.IsNullOrWhiteSpace(x.InstitutionName) ? x.Name : x.InstitutionName.Trim());
        var warnings = new List<DataWarningDto>();

        var assets = ledgers.ConvertAll(x =>
        {
            var (source, pricing) = PricingFor(x.Investment, x.Ledger[0].Date, today, quotes, indices, marks[x.Investment.Id], warnings);
            var timeline = AssetTimeline.Build(x.Ledger, pricing, today);
            if (timeline.IsOversold)
                warnings.Add(new("oversold", $"{x.Investment.Name}: há venda maior que a posição registrada; o ganho pode estar errado.", x.Investment.Id));
            foreach (var split in UnconfirmedSplits(x.Ledger, splits[MarketSymbols.Normalize(x.Investment.Ticker)]))
                warnings.Add(new("split_unconfirmed", SplitWarning(x.Investment.Name, split), x.Investment.Id));
            var institution = x.Investment.AccountId is { } id && institutions.TryGetValue(id, out var name) ? name : WithoutInstitution;
            TaxEstimate? tax = IncomeTax.IsTaxedFixedIncome(x.Investment.AssetType)
                ? IncomeTax.Estimate(x.Ledger, timeline.On(today).Value, today,
                    pricing.Market is null && (pricing.Marks is null || pricing.Marks.Count == 0) ? pricing.Accrual : null)
                : null;
            return new AssetHistory(x.Investment, institution, source, timeline, tax);
        });

        if (accounts.Any(x => x.IsActive && x.IncludeInNetWorth && x.CurrencyCode != "BRL"))
            warnings.Add(new("foreign_account", "Há conta em moeda estrangeira somada sem conversão."));

        var cash = new CashHistory(accounts, transactions, x => clock.DateOf(x.CreatedAt));
        return new PortfolioHistory(today, assets, transactions, cash, indices, warnings);
    }

    /// <summary>
    /// Splits published by the quote source while the asset was held and that the person has not registered. They are
    /// only reported: applying one by itself would be wrong whenever the source is.
    /// </summary>
    private static IEnumerable<MarketSplit> UnconfirmedSplits(IReadOnlyList<LedgerEntry> ledger, IEnumerable<MarketSplit> published) =>
        published.Where(split =>
            PositionLedger.Replay(ledger.Where(e => e.Date < split.ExDate)).Quantity > 0 &&
            !ledger.Any(e => e.Kind == LedgerEntryKind.Split && Math.Abs(e.Date.DayNumber - split.ExDate.DayNumber) <= SplitMatchDays))
        .OrderBy(x => x.ExDate);

    private static string SplitWarning(string asset, MarketSplit split)
    {
        var (kind, ratio) = split.Factor >= 1m
            ? ("desdobramento", $"1 para {split.Factor.ToString("0.########", CultureInfo.InvariantCulture)}")
            : ("grupamento", $"{(1m / split.Factor).ToString("0.########", CultureInfo.InvariantCulture)} para 1");
        return $"{asset}: a fonte de cotações indica um {kind} de {ratio} em {split.ExDate:dd/MM/yyyy} que não está registrado. Confira e registre o evento para a quantidade ficar certa.";
    }

    /// <summary>Stored quotes by normalised symbol, in the currency of the exchange.</summary>
    public async Task<IReadOnlyDictionary<string, QuoteHistory>> LoadQuotesAsync(IEnumerable<string?> tickers, DateOnly from, CancellationToken cancellationToken)
    {
        // Exchange rates are few and always needed once a foreign asset shows up.
        var symbols = tickers.Select(MarketSymbols.Normalize).Where(x => x.Length > 0).Distinct().ToList();
        var since = from.AddDays(-StaleQuoteDays);
        var rows = await dbContext.MarketPrices.AsNoTracking()
            .Where(x => x.PriceDate >= since && (symbols.Contains(x.Symbol) || x.Symbol.EndsWith("BRL=X")))
            .Select(x => new { x.Symbol, x.PriceDate, x.Close, x.CurrencyCode })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(x => x.Symbol)
            .ToDictionary(x => x.Key, x => new QuoteHistory(x.First().CurrencyCode, new PriceSeries(x.Select(p => (p.PriceDate, p.Close)))));
    }

    public static PriceSeries? InReais(QuoteHistory quote, IReadOnlyDictionary<string, QuoteHistory> quotes) =>
        quote.CurrencyCode == "BRL" ? quote.Series
        : quotes.TryGetValue(MarketSymbols.ExchangeRate(quote.CurrencyCode), out var rate) ? quote.Series.ConvertWith(rate.Series)
        : null;

    private async Task<IndexHistory> LoadIndicesAsync(DateOnly start, CancellationToken cancellationToken)
    {
        // Two months back so that the latest IPCA is known even for an asset bought this month.
        var since = new DateOnly(start.Year, start.Month, 1).AddMonths(-2);
        var rates = (await dbContext.IndexRates.AsNoTracking().Where(x => x.RefDate >= since).ToListAsync(cancellationToken)).ToLookup(x => x.IndexCode);
        Dictionary<DateOnly, decimal> Of(string code) => rates[code].ToDictionary(x => x.RefDate, x => x.Rate);
        return new IndexHistory(Of(IndexCodes.Cdi), Of(IndexCodes.Selic), Of(IndexCodes.Ipca));
    }

    private static (string Source, AssetPricing Pricing) PricingFor(
        Investment investment,
        DateOnly start,
        DateOnly today,
        IReadOnlyDictionary<string, QuoteHistory> quotes,
        IndexHistory indices,
        IEnumerable<InvestmentPriceMark> marks,
        List<DataWarningDto> warnings)
    {
        var symbol = MarketSymbols.Normalize(investment.Ticker);
        if (symbol.Length > 0)
        {
            quotes.TryGetValue(symbol, out var quote);
            if (quote is not null && InReais(quote, quotes) is { Count: > 0 } series)
            {
                var last = series.Dates[^1];
                if (investment.Quantity > 0 && last < today.AddDays(-StaleQuoteDays))
                    warnings.Add(new("stale_quote", $"{investment.Name}: última cotação em {last:dd/MM/yyyy}.", investment.Id));
                if (quote.CurrencyCode != "BRL")
                    warnings.Add(new("converted", $"{investment.Name}: cotação em {quote.CurrencyCode} convertida para reais.", investment.Id));
                return ("market", new AssetPricing(series));
            }

            // A price in another currency is never read as reais: without the exchange rate the asset stays at cost.
            var currency = quote?.CurrencyCode ?? investment.CurrencyCode;
            var rate = currency == "BRL" ? 1m
                : quotes.TryGetValue(MarketSymbols.ExchangeRate(currency), out var exchange) ? exchange.Series.ValueOn(today)
                : null;
            if (rate is null)
            {
                if (investment.Quantity > 0)
                    warnings.Add(new("fx_unavailable", $"{investment.Name}: sem câmbio de {currency} para real; o valor fica pelo custo.", investment.Id));
                return ("unavailable", new AssetPricing());
            }

            if (investment.Quantity > 0)
                warnings.Add(new("quote_unavailable", $"{investment.Name}: sem histórico de cotações; o valor fica igual ao último preço conhecido em todo o período (histórico plano).", investment.Id));
            return ("unavailable", investment.CurrentPrice > 0
                ? new AssetPricing(new PriceSeries([(start, investment.CurrentPrice * rate.Value)]))
                : new AssetPricing());
        }

        var accrual = AccrualFor(investment, start, today, indices);
        if (investment.IndexerType is not null && accrual is null)
            warnings.Add(new("index_unavailable", $"{investment.Name}: taxas do indexador ainda não disponíveis.", investment.Id));
        foreach (var month in accrual?.MissingMonths ?? [])
            warnings.Add(IpcaGapWarning(month) with { Message = $"{investment.Name}: {IpcaGapWarning(month).Message}", InvestmentId = investment.Id });
        return (accrual is null ? "manual" : "indexed", new AssetPricing(null, accrual, marks.ToDictionary(x => x.MarkDate, x => x.UnitPrice)));
    }

    public static DataWarningDto IpcaGapWarning(DateOnly month) =>
        new("index_gap", $"IPCA de {month:MM/yyyy} não está na base; usamos o mês anterior.");

    private static GrowthCurve? AccrualFor(Investment investment, DateOnly start, DateOnly today, IndexHistory indices)
    {
        switch (investment.IndexerType?.ToLowerInvariant())
        {
            case "cdi":
                return GrowthCurve.FromDailyRates(indices.Cdi, start, today, (double)(investment.IndexerRate ?? 100m) / 100);
            case "ipca":
                var spread = GrowthCurve.FromYearlyRateOnBusinessDays((double)(investment.IndexerAdditionalRate ?? 0m) / 100, start, today);
                return GrowthCurve.FromMonthlyRates(indices.Ipca, start, today)?.CombineWith(spread);
            case "pre":
                return GrowthCurve.FromYearlyRateOnBusinessDays((double)(investment.IndexerRate ?? 0m) / 100, start, today);
            default:
                return null;
        }
    }
}
