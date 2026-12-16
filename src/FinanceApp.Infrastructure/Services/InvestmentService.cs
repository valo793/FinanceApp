using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.Investments;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinanceApp.Infrastructure.Services;

public sealed class InvestmentService(FinanceDbContext dbContext, IAssetPriceService priceService, ICustodyService custodyService, IClock clock) : IInvestmentService
{
    public async Task<IReadOnlyCollection<InvestmentDto>> ListAsync(Guid userId, Guid? walletId, bool? isWatchlist, CancellationToken cancellationToken)
    {
        var query = dbContext.Investments.Where(x => x.UserId == userId && x.IsActive);
        if (walletId.HasValue)
        {
            query = query.Where(x => x.WalletId == walletId.Value);
        }
        if (isWatchlist.HasValue)
        {
            query = query.Where(x => x.IsWatchlist == isWatchlist.Value);
        }

        var entities = await query.OrderBy(x => x.Name).ToListAsync(cancellationToken);
        
        var dtos = new List<InvestmentDto>();
        foreach (var entity in entities)
        {
            var yield = await custodyService.GetAccumulatedYieldAsync(userId, entity.Id, cancellationToken);
            dtos.Add(Map(entity, yield));
        }
        return dtos;
    }

    public async Task<InvestmentDto> GetAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.Investments.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Investimento não encontrado.");
        
        var yield = await custodyService.GetAccumulatedYieldAsync(userId, entity.Id, cancellationToken);
        return Map(entity, yield);
    }

    public async Task<InvestmentDto> CreateAsync(Guid userId, CreateInvestmentRequest request, CancellationToken cancellationToken)
    {
        // The desktop sends no wallet (empty id); any id it does send must be one of the user's wallets.
        if (request.WalletId != Guid.Empty && !await dbContext.Wallets.AnyAsync(x => x.Id == request.WalletId && x.UserId == userId, cancellationToken))
            throw new KeyNotFoundException("Carteira não encontrada.");
        await ValidateAccountOwnershipAsync(userId, request.AccountId, cancellationToken);
        var entity = new Investment(userId, request.WalletId, request.Name, request.Ticker, request.AssetType,
            request.Quantity, request.AveragePrice, request.CurrentPrice, request.CurrencyCode, request.RiskLevel,
            request.IndexerType, request.IndexerRate, request.IndexerAdditionalRate, request.IsWatchlist,
            request.AccountId, request.PurchaseDate, request.IsPinned);
        dbContext.Investments.Add(entity);
        await custodyService.AddMissingPositionEventAsync(entity, cancellationToken);
        if (entity.CurrentPrice != entity.AveragePrice)
        {
            await MarkPriceAsync(entity, cancellationToken);
        }
        await dbContext.SaveChangesAsync(cancellationToken);
        
        var yield = await custodyService.GetAccumulatedYieldAsync(userId, entity.Id, cancellationToken);
        return Map(entity, yield);
    }

    // Runs after any entry of the same user that is still recalculating this position.
    public Task<InvestmentDto> UpdateAsync(Guid userId, Guid id, UpdateInvestmentRequest request, CancellationToken cancellationToken) =>
        dbContext.InUserTransactionAsync(userId, () => UpdateCoreAsync(userId, id, request, cancellationToken), cancellationToken);

    private async Task<InvestmentDto> UpdateCoreAsync(Guid userId, Guid id, UpdateInvestmentRequest request, CancellationToken cancellationToken)
    {
        await ValidateAccountOwnershipAsync(userId, request.AccountId, cancellationToken);
        var entity = await dbContext.Investments.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Investimento não encontrado.");
        dbContext.ExpectVersion(entity, request.LockVersion);
        var previousPrice = entity.CurrentPrice;
        entity.Update(request.Name, request.Ticker, request.AssetType, request.Quantity, request.AveragePrice, request.CurrentPrice, request.RiskLevel, request.IsActive,
            request.IndexerType, request.IndexerRate, request.IndexerAdditionalRate, request.IsWatchlist,
            request.AccountId, request.PurchaseDate, request.IsPinned);
        await custodyService.AddMissingPositionEventAsync(entity, cancellationToken);
        if (entity.CurrentPrice != previousPrice)
        {
            await MarkPriceAsync(entity, cancellationToken);
        }
        await dbContext.SaveChangesAsync(cancellationToken);
        
        var yield = await custodyService.GetAccumulatedYieldAsync(userId, entity.Id, cancellationToken);
        return Map(entity, yield);
    }

    /// <summary>Keeps the price the user typed for assets that have no market quote.</summary>
    private async Task ValidateAccountOwnershipAsync(Guid userId, Guid? accountId, CancellationToken cancellationToken)
    {
        if (accountId is Guid id && !await dbContext.Accounts.AnyAsync(
                x => x.Id == id && x.UserId == userId && !x.IsDeleted, cancellationToken))
            throw new KeyNotFoundException("Conta não encontrada.");
    }

    private async Task MarkPriceAsync(Investment investment, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(investment.Ticker) || investment.IsWatchlist || investment.CurrentPrice <= 0)
        {
            return;
        }

        var today = clock.Today();
        var mark = await dbContext.InvestmentPriceMarks.FindAsync([investment.Id, today], cancellationToken);
        if (mark is null)
        {
            dbContext.InvestmentPriceMarks.Add(new InvestmentPriceMark(investment.UserId, investment.Id, today, investment.CurrentPrice));
        }
        else
        {
            mark.Update(investment.CurrentPrice);
        }
    }

    public async Task DeleteAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.Investments.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Investimento não encontrado.");
        entity.Deactivate();
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<InvestmentDto> TogglePinAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await dbContext.Investments.FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Investimento não encontrado.");

        bool newPinnedState = !entity.IsPinned;

        if (newPinnedState)
        {
            // Unpin all other investments in the same watchlist mode for this user
            var others = await dbContext.Investments
                .Where(x => x.UserId == userId && x.IsWatchlist == entity.IsWatchlist && x.Id != id && x.IsPinned)
                .ToListAsync(cancellationToken);
            
            foreach (var other in others)
            {
                other.SetPinned(false);
            }
        }

        entity.SetPinned(newPinnedState);
        await dbContext.SaveChangesAsync(cancellationToken);

        var yield = await custodyService.GetAccumulatedYieldAsync(userId, entity.Id, cancellationToken);
        return Map(entity, yield);
    }

    public async Task<PortfolioSummaryDto> GetPortfolioSummaryAsync(Guid userId, CancellationToken cancellationToken)
    {
        var investments = await dbContext.Investments
            .Where(x => x.UserId == userId && x.IsActive && !x.IsWatchlist)
            .ToListAsync(cancellationToken);

        var totalInvested = investments.Sum(x => x.TotalInvested);
        var currentValue = investments.Sum(x => x.CurrentValue);

        decimal totalYield = 0;
        foreach (var inv in investments)
        {
            totalYield += await custodyService.GetAccumulatedYieldAsync(userId, inv.Id, cancellationToken);
        }

        var gainLoss = currentValue - totalInvested;
        var totalReturn = gainLoss + totalYield;

        return new PortfolioSummaryDto
        {
            TotalInvested = totalInvested,
            CurrentValue = currentValue,
            GainLossPercent = totalInvested == 0 ? 0 : Math.Round((currentValue - totalInvested) / totalInvested * 100, 2),
            ActiveCount = investments.Count,
            TotalYield = totalYield,
            TotalReturn = totalReturn
        };
    }

    public async Task SyncPricesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var investments = await dbContext.Investments
            .Where(x => x.UserId == userId && x.IsActive && x.Ticker != null && x.Ticker != "")
            .ToListAsync(cancellationToken);

        var tickers = investments.Select(x => x.Ticker!).Distinct().ToList();
        if (tickers.Count == 0) return;

        var prices = await priceService.GetPricesAsync(tickers, cancellationToken);
        foreach (var investment in investments)
        {
            if (prices.TryGetValue(investment.Ticker!, out var price))
            {
                investment.UpdateCurrentPrice(price);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyCollection<InvestmentHistoryPointDto>> GetHistoryAsync(Guid userId, string? category, Guid? investmentId, CancellationToken cancellationToken)
    {
        var query = dbContext.InvestmentSnapshots
            .Where(x => x.UserId == userId && dbContext.Investments.Any(i => i.Id == x.InvestmentId && !i.IsWatchlist));

        if (investmentId.HasValue)
        {
            query = query.Where(x => x.InvestmentId == investmentId.Value);
        }
        else if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(x => dbContext.Investments.Any(i => i.Id == x.InvestmentId && i.AssetType == category));
        }

        var snapshots = await query.ToListAsync(cancellationToken);

        var history = snapshots
            .GroupBy(x => x.SnapshotDate)
            .Select(g => new InvestmentHistoryPointDto
            {
                Date = g.Key,
                Value = g.Sum(x => x.Value)
            })
            .OrderBy(x => x.Date)
            .ToList();

        // Days without a recorded snapshot have no point: nothing is filled in with today's value.
        return history;
    }

    public async Task<IReadOnlyCollection<CandlestickPointDto>> GetInvestmentCandlesticksAsync(Guid userId, Guid id, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var investment = await dbContext.Investments
            .FirstOrDefaultAsync(x => x.UserId == userId && x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("Investimento não encontrado.");

        // Without a ticker there are no quotes, so there are no candles: none are made up. The asset details
        // draw the index growth of fixed income through the analytics instead.
        if (string.IsNullOrWhiteSpace(investment.Ticker))
            return [];

        return await priceService.GetHistoricalCandlesticksAsync(investment.Ticker, from, to, cancellationToken);
    }

    private static InvestmentDto Map(Investment x, decimal accumulatedYield) => new()
    {
        Id = x.Id,
        WalletId = x.WalletId,
        Name = x.Name,
        Ticker = x.Ticker,
        AssetType = x.AssetType,
        Quantity = x.Quantity,
        AveragePrice = x.AveragePrice,
        CurrentPrice = x.CurrentPrice,
        CurrencyCode = x.CurrencyCode,
        RiskLevel = x.RiskLevel,
        IsActive = x.IsActive,
        IndexerType = x.IndexerType,
        IndexerRate = x.IndexerRate,
        IndexerAdditionalRate = x.IndexerAdditionalRate,
        IsWatchlist = x.IsWatchlist,
        AccountId = x.AccountId,
        PurchaseDate = x.PurchaseDate,
        IsPinned = x.IsPinned,
        TotalInvested = x.TotalInvested,
        CurrentValue = x.CurrentValue,
        GainLossPercent = x.GainLossPercent,
        LockVersion = x.LockVersion,
        AccumulatedYield = accumulatedYield,
        TotalReturn = (x.CurrentValue - x.TotalInvested) + accumulatedYield
    };
}
