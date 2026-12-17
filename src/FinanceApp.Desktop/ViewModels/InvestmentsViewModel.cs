using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Contracts.Investments;
using FinanceApp.Desktop.Exceptions;
using FinanceApp.Desktop.Services;

namespace FinanceApp.Desktop.ViewModels;

public partial class InvestmentsViewModel(ApiClient apiClient, InfoBarService infoBarService, SessionStorage sessionStorage) : ObservableObject
{
    [ObservableProperty] private ObservableCollection<InvestmentDto> investments = [];
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? errorMessage;

    [ObservableProperty] private decimal totalInvested;
    [ObservableProperty] private decimal currentValue;
    [ObservableProperty] private decimal gainLossPercent;

    [ObservableProperty] private bool isWatchlistMode;
    [ObservableProperty] private ObservableCollection<InvestmentDto> filterInvestments = [];

    /// <summary>Period of the "Histórico" figure: 1M, 3M, 1Y or ALL.</summary>
    [ObservableProperty] private string selectedRange = "1M";

    /// <summary>
    /// Net time-weighted return of the real portfolio in <see cref="SelectedRange"/>, from analytics/performance
    /// (a fraction). Null while unknown: nothing invested in the period, Watchlist, or an API without analytics.
    /// </summary>
    [ObservableProperty] private double? historyReturn;

    /// <summary>True when the return could not be read (for example, an API without analytics).</summary>
    [ObservableProperty] private bool historyUnavailable;

    [ObservableProperty] private double aporteValue = 5000;

    public ObservableCollection<RebalanceItem> RebalanceItems { get; } = [];
    public ObservableCollection<ActionPlanItem> ActionPlanItems { get; } = [];

    [ObservableProperty] private string patrimonioProjetadoText = "R$ 0,00";

    /// <summary>Sum of the targets, and a note when it is not 100% (the plan still runs).</summary>
    [ObservableProperty] private string? targetSumWarning;

    private readonly RebalanceTargets _targets = new(sessionStorage.Folder, () => apiClient.AccessToken);
    private int _historyRequest;

    partial void OnIsWatchlistModeChanged(bool value) => _ = LoadAsync();

    partial void OnSelectedRangeChanged(string value) => _ = LoadHistoryAsync();

    partial void OnAporteValueChanged(double value) => RecalculateRebalance();

    [RelayCommand]
    private async Task LoadAsync()
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;

            var items = await apiClient.GetInvestmentsAsync(isWatchlist: IsWatchlistMode);
            var sortedItems = items.OrderByDescending(x => x.IsPinned).ToList();
            Investments = new ObservableCollection<InvestmentDto>(sortedItems);

            var summary = await apiClient.GetInvestmentSummaryAsync();
            TotalInvested = summary?.TotalInvested ?? 0;
            CurrentValue = summary?.CurrentValue ?? 0;
            GainLossPercent = summary?.GainLossPercent ?? 0;

            // Real assets only, for the search box.
            var realAssets = IsWatchlistMode ? await apiClient.GetInvestmentsAsync(isWatchlist: false) : items;
            var filterList = new List<InvestmentDto> { new() { Id = Guid.Empty, Name = "Todos os ativos" } };
            filterList.AddRange(realAssets);
            FilterInvestments = new ObservableCollection<InvestmentDto>(filterList);

            await LoadHistoryAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Error($"Falha ao carregar investimentos: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// The "Histórico" figure is the portfolio's time-weighted return from the server. It used to add up the unit
    /// prices of different assets (one request per asset), which is not the portfolio's return.
    /// </summary>
    [RelayCommand]
    public async Task LoadHistoryAsync()
    {
        var request = ++_historyRequest;
        if (IsWatchlistMode)
        {
            HistoryReturn = null;
            HistoryUnavailable = false;
            return;
        }

        try
        {
            var value = await apiClient.GetPortfolioReturnAsync(HistoryFigure.MonthsOf(SelectedRange));
            if (request != _historyRequest) return; // another range was chosen meanwhile
            HistoryReturn = value;
            HistoryUnavailable = false;
        }
        catch (Exception)
        {
            if (request != _historyRequest) return;
            HistoryReturn = null;
            HistoryUnavailable = true;
        }
    }

    [RelayCommand]
    public async Task CreateInvestmentAsync(CreateInvestmentRequest request)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            await apiClient.CreateInvestmentAsync(request);
            infoBarService.Success("Investimento adicionado com sucesso!");
            await LoadAsync();
        }
        catch (ConcurrencyConflictException ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Warning(ex.Message);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Error($"Erro ao adicionar investimento: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task UpdateInvestmentAsync((Guid Id, UpdateInvestmentRequest Request) tuple)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            await apiClient.UpdateInvestmentAsync(tuple.Id, tuple.Request);
            infoBarService.Success("Investimento atualizado com sucesso!");
            await LoadAsync();
        }
        catch (ConcurrencyConflictException ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Warning(ex.Message);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Error($"Erro ao atualizar investimento: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task DeleteInvestmentAsync(Guid id)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            await apiClient.DeleteInvestmentAsync(id);
            infoBarService.Success("Investimento excluído com sucesso!");
            await LoadAsync();
        }
        catch (ConcurrencyConflictException ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Warning(ex.Message);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Error($"Erro ao excluir investimento: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Pins or unpins the asset. A failure is shown as an error toast; before, it vanished silently.</summary>
    [RelayCommand]
    public async Task<bool> TogglePinAsync(Guid id)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            await apiClient.TogglePinInvestmentAsync(id);
        }
        catch (Exception ex)
        {
            ErrorMessage = "Erro ao alternar o destaque do ativo: " + ex.Message;
            infoBarService.Error(ErrorMessage);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
        await LoadAsync();
        return true;
    }

    /// <summary>
    /// Fills the planner from the person's own assets, grouped by class, with the targets saved on this device.
    /// Nothing is invented: an empty portfolio gives an empty planner.
    /// </summary>
    public void LoadRebalanceData()
    {
        var classes = RebalancePlanner.Classes(
            Investments.Select(x => ((string?)x.AssetType, x.CurrentValue)), _targets.Load());

        RebalanceItems.Clear();
        foreach (var c in classes)
            RebalanceItems.Add(new RebalanceItem { CategoryName = c.Name, CurrentValue = c.Value, TargetPercentage = c.Target, OnTargetChanged = OnTargetEdited });

        RecalculateRebalance();
    }

    private void OnTargetEdited()
    {
        _targets.Save(Classes());
        RecalculateRebalance();
    }

    private List<RebalanceClass> Classes() =>
        RebalanceItems.Select(x => new RebalanceClass(x.CategoryName, x.CurrentValue, x.TargetPercentage)).ToList();

    public void RecalculateRebalance()
    {
        var classes = Classes();
        var total = classes.Sum(x => x.Value);
        var contribution = (decimal)Math.Max(0, AporteValue);
        PatrimonioProjetadoText = $"R$ {total + contribution:N2}";

        foreach (var item in RebalanceItems)
        {
            item.CurrentPercentage = total > 0 ? (double)(item.CurrentValue / total * 100) : 0;
            item.Refresh();
        }

        var sum = RebalancePlanner.TargetSum(classes);
        TargetSumWarning = classes.Count == 0 || Math.Abs(sum - 100) < 0.05
            ? null
            : $"As metas somam {sum:N1}%. Ajuste para 100%.";

        ActionPlanItems.Clear();
        foreach (var step in RebalancePlanner.Plan(classes, contribution))
            ActionPlanItems.Add(new ActionPlanItem { ClassName = step.ClassName, ActionType = step.Action, Value = step.Value });
    }
}

public class RebalanceItem : ObservableObject
{
    public string CategoryName { get; set; } = string.Empty;
    public decimal CurrentValue { get; set; }
    public double CurrentPercentage { get; set; }
    public string CurrentPercentageText => $"{CurrentPercentage:N1}%";

    private double _targetPercentage;
    public double TargetPercentage
    {
        get => _targetPercentage;
        set
        {
            if (SetProperty(ref _targetPercentage, value))
            {
                OnTargetChanged?.Invoke();
            }
        }
    }

    public Action? OnTargetChanged { get; set; }

    public void Refresh() => OnPropertyChanged(nameof(CurrentPercentageText));
}

public class ActionPlanItem
{
    public string ClassName { get; set; } = string.Empty;
    public string ActionType { get; set; } = RebalancePlanner.Aportar;
    public decimal Value { get; set; }
    public string ValueText => $"R$ {Value:N2}";
}
