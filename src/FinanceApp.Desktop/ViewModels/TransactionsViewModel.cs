using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Contracts.Categories;
using FinanceApp.Desktop.Services;

namespace FinanceApp.Desktop.ViewModels;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public partial class TransactionsViewModel(ApiClient apiClient) : ObservableObject
{
    [ObservableProperty] private ObservableCollection<TransactionDto> allTransactions = [];
    [ObservableProperty] private ObservableCollection<TransactionDto> filteredTransactions = [];
    [ObservableProperty] private ObservableCollection<CategoryDto> expenseCategories = [];
    [ObservableProperty] private ObservableCollection<CategoryDto> incomeCategories = [];
    [ObservableProperty] private string selectedTypeFilter = "all"; // "all", "income", "expense"
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? errorMessage;

    partial void OnSelectedTypeFilterChanged(string value)
    {
        UpdateFilteredTransactions();
    }

    private void UpdateFilteredTransactions()
    {
        if (string.Equals(SelectedTypeFilter, "income", StringComparison.OrdinalIgnoreCase))
        {
            FilteredTransactions = new ObservableCollection<TransactionDto>(
                AllTransactions.Where(x => string.Equals(x.TransactionType, "income", StringComparison.OrdinalIgnoreCase)));
        }
        else if (string.Equals(SelectedTypeFilter, "expense", StringComparison.OrdinalIgnoreCase))
        {
            FilteredTransactions = new ObservableCollection<TransactionDto>(
                AllTransactions.Where(x => string.Equals(x.TransactionType, "expense", StringComparison.OrdinalIgnoreCase)));
        }
        else
        {
            FilteredTransactions = new ObservableCollection<TransactionDto>(AllTransactions);
        }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;

            var transactionsTask = apiClient.GetTransactionsAsync(null);
            var expenseCatsTask = apiClient.GetExpenseCategoriesAsync();
            var incomeCatsTask = apiClient.GetIncomeCategoriesAsync();

            await Task.WhenAll(transactionsTask, expenseCatsTask, incomeCatsTask);

            AllTransactions = new ObservableCollection<TransactionDto>(transactionsTask.Result);
            ExpenseCategories = new ObservableCollection<CategoryDto>(expenseCatsTask.Result);
            IncomeCategories = new ObservableCollection<CategoryDto>(incomeCatsTask.Result);

            UpdateFilteredTransactions();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Each write returns whether the server accepted it; the page shows success only then. A failure sets
    // ErrorMessage (shown as an error toast). A reload that fails after a write that worked is reported apart.

    [RelayCommand]
    public Task<bool> CreateTransactionAsync(UpsertTransactionRequest request) => WriteAsync(() => apiClient.CreateTransactionAsync(request));

    [RelayCommand]
    public Task<bool> DeleteTransactionAsync(Guid id) => WriteAsync(() => apiClient.DeleteTransactionAsync(id));

    [RelayCommand]
    public Task<bool> CreateExpenseCategoryAsync(CreateCategoryRequest request) => WriteAsync(() => apiClient.CreateExpenseCategoryAsync(request));

    [RelayCommand]
    public Task<bool> CreateIncomeCategoryAsync(CreateCategoryRequest request) => WriteAsync(() => apiClient.CreateIncomeCategoryAsync(request));

    [RelayCommand]
    public Task<bool> DeleteExpenseCategoryAsync(Guid id) => WriteAsync(() => apiClient.DeleteExpenseCategoryAsync(id));

    [RelayCommand]
    public Task<bool> DeleteIncomeCategoryAsync(Guid id) => WriteAsync(() => apiClient.DeleteIncomeCategoryAsync(id));

    private async Task<bool> WriteAsync(Func<Task> write)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            await write();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            IsBusy = false;
            return false;
        }

        await LoadAsync();
        return true;
    }
}
