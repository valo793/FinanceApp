using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Contracts.Categories;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Controls.Analytics;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Pages;

public sealed partial class TransactionsPage : Page
{
    private readonly AccountActions _accountActions;
    private readonly Segmented _type;

    public TransactionsViewModel ViewModel { get; }
    private AccountsViewModel Accounts { get; }

    public TransactionsPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<TransactionsViewModel>();
        Accounts = App.Host.Services.GetRequiredService<AccountsViewModel>();
        InitializeComponent();
        _accountActions = new AccountActions(this, Accounts, RenderAccounts);
        _type = new Segmented(["Tudo", "Entradas", "Saídas"], Array.IndexOf(Types, ViewModel.SelectedTypeFilter), () => ViewModel.SelectedTypeFilter = Types[_type!.SelectedIndex]);
        TypeHost.Content = _type.Element;
        Fan.CardInvoked += id => ViewModel.SelectedAccountId = ViewModel.SelectedAccountId == id ? null : id;
        Strip.SlotInvoked += slot =>
        {
            if (slot.From != slot.To) ViewModel.SelectedMonth = slot.From; // a month of the whole period: open it
            else ViewModel.SelectedDay = ViewModel.SelectedDay == slot.From ? null : slot.From;
        };
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        Accounts.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AccountsViewModel.Accounts)) DispatcherQueue.TryEnqueue(RenderAccounts);
            if (e.PropertyName == nameof(AccountsViewModel.ErrorMessage) && !string.IsNullOrEmpty(Accounts.ErrorMessage))
                App.Host.Services.GetRequiredService<InfoBarService>().Error(Accounts.ErrorMessage);
        };
        // "Ocultar valores" is chosen on the Dashboard (or Ctrl+H) and applies here too.
        var values = App.Host.Services.GetRequiredService<DashboardViewModel>();
        ViewModel.HideValues = values.HideValues;
        values.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(DashboardViewModel.HideValues)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                ViewModel.HideValues = values.HideValues;
                RenderAccounts();
                Motion.PrivacyReveal(Kpis, TotalText, Fan, RowsList.ItemsPanelRoot);
            });
        };
        Root.SizeChanged += (_, e) => ApplyDensity(e.NewSize);
        RowsList.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape || ViewModel.SelectedAccountId is null) return;
            ViewModel.SelectedAccountId = null;
            e.Handled = true;
        };
        Loaded += async (_, _) =>
        {
            MotionFx.EditorialHeader(Header, Headline, "transactions");
            Motion.Stagger(new UIElement[] { Band, LedgerTop }, 70, 18);
            // A short list ends where its rows end, instead of stretching to the bottom of the window.
            if (RowsList.ItemsPanelRoot is { } rows && VisualTreeHelper.GetParent(rows) is ItemsPresenter presenter) presenter.VerticalAlignment = VerticalAlignment.Top;
            RenderAccounts();
            RenderCategories();
            RenderFilters();
            await Task.WhenAll(ViewModel.LoadCommand.ExecuteAsync(null), Accounts.LoadCommand.ExecuteAsync(null));
        };
    }

    private static readonly string[] Types = ["all", "income", "expense"];

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(TransactionsViewModel.ExpenseCategories) or nameof(TransactionsViewModel.IncomeCategories):
                DispatcherQueue.TryEnqueue(RenderCategories);
                break;
            case nameof(TransactionsViewModel.Days):
                DaysView.Source = ViewModel.Days;
                // Without rows the panel keeps the height it had, and the message below would float far down.
                if (RowsList.ItemsPanelRoot is { } panel) panel.Visibility = ViewModel.Days.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                break;
            case nameof(TransactionsViewModel.SelectedAccountId):
                Fan.Select(ViewModel.SelectedAccountId);
                AllAccountsButton.Visibility = ViewModel.SelectedAccountId is null ? Visibility.Collapsed : Visibility.Visible;
                break;
            // Announced at the end of every change of filters or entries.
            case nameof(TransactionsViewModel.CountText):
                RenderFilters();
                break;
            case nameof(TransactionsViewModel.IncomeTotalText) or nameof(TransactionsViewModel.ExpenseTotalText) or nameof(TransactionsViewModel.ResultTotalText):
                // Metric count on the totals: first reveal from zero, then from the last value shown.
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    Motion.CountUp(IncomeTotal, "tx.income");
                    Motion.CountUp(ExpenseTotal, "tx.expense");
                    Motion.CountUp(ResultTotal, "tx.result");
                });
                break;
            case nameof(TransactionsViewModel.ErrorMessage) when !string.IsNullOrEmpty(ViewModel.ErrorMessage):
                App.Host.Services.GetRequiredService<InfoBarService>().Error(ViewModel.ErrorMessage);
                break;
        }
    }

    private void ApplyDensity(Windows.Foundation.Size size)
    {
        var compact = size.Width < 1360 || size.Height < 800;
        Headline.FontSize = compact ? 24 : 28;
        Header.Margin = new Thickness(0, 0, 0, compact ? 12 : 18);
        Band.Height = compact ? 228 : size.Height >= 1000 ? 270 : 252;
        foreach (var figure in new[] { IncomeTotal, ExpenseTotal, ResultTotal }) figure.FontSize = compact ? 19 : 22;
        TotalText.FontSize = compact ? 23 : 26;
    }

    // ───────────── Contas ─────────────

    private void RenderAccounts()
    {
        var accounts = AccountActions.Ordered(Accounts.Accounts ?? []).ToList();
        ViewModel.Accounts = accounts;
        if (ViewModel.SelectedAccountId is { } chosen && accounts.All(a => a.Id != chosen)) ViewModel.SelectedAccountId = null;

        var hide = ViewModel.HideValues;
        // Reais only; other currencies are shown apart, without conversion (FI16, SIM-17).
        var (reais, others) = AccountTotals.Of(accounts);
        TotalText.Text = AccountTotals.Balance(reais, "BRL", hide);
        ForeignTotalText.Text = AccountTotals.OthersText(others, hide);
        ForeignTotalText.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (accounts.Count > 0)
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Motion.CountUp(TotalText, "accounts.total"));

        EmptyCards.Visibility = accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Fan.Show(accounts.Select((a, i) => new FanCard(a.Id, a.Name, (a.CurrentBalanceCached < 0 && !hide ? "– " : "") + AccountTotals.Balance(Math.Abs(a.CurrentBalanceCached), a.CurrencyCode, hide),
            CardArtStore.TypeLabel(a.AccountType), a.CurrencyCode, AccountActions.VariantFor(a, i),
            CardArtStore.Load(a.Id, CardArtStore.Slot.Logo), CardArtStore.Load(a.Id, CardArtStore.Slot.Card), a.IsActive, AccountMenu(a))).ToList(), ViewModel.SelectedAccountId);
    }

    private MenuFlyout AccountMenu(AccountDto account)
    {
        var menu = new MenuFlyout();
        Add("Personalizar imagem", "\uE91B", () => _accountActions.PersonalizeAsync(account.Id));
        Add("Editar contas", "\uE70F", _accountActions.EditAccountsAsync);
        Add("Excluir conta", "\uE74D", () => _accountActions.DeleteAccountAsync(account));
        return menu;

        void Add(string text, string icon, Func<Task> run)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = icon } };
            item.Click += async (_, _) => await run();
            menu.Items.Add(item);
        }
    }

    private void AllAccounts_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SelectedAccountId = null;
        Fan.Focus(FocusState.Programmatic); // the button that had the focus is gone
    }

    private async void AddAccount_Click(object sender, RoutedEventArgs e) => await _accountActions.OpenCreateAsync();

    private async void EditAccounts_Click(object sender, RoutedEventArgs e) => await _accountActions.EditAccountsAsync();

    private async void Personalize_Click(object sender, RoutedEventArgs e) => await _accountActions.PersonalizeAsync(ViewModel.SelectedAccountId);

#if DEBUG
    /// <summary>Probe: activates the n-th card, as a click does.</summary>
    internal void ProbeCard(int index) => ViewModel.SelectedAccountId = ViewModel.Accounts.ElementAtOrDefault(index)?.Id;

    /// <summary>Probe: "all" shows every month, "yyyy-MM" one (the month menu closes while the window is in the background).</summary>
    internal void ProbeMonth(string month) => ViewModel.SelectedMonth = month == "all" ? null : DateOnly.ParseExact(month + "-01", "yyyy-MM-dd");
#endif

    // ───────────── Categorias ─────────────

    private void RenderCategories()
    {
        // A category deleted while it filtered the list would leave it empty, without a chip to undo it.
        if (ViewModel.SelectedCategoryId is not null && ViewModel.SelectedCategoryName is null) ViewModel.SelectedCategoryId = null;
        Fill(ExpenseCategoryList, TransactionsViewModel.Active(ViewModel.ExpenseCategories), expense: true, "Nenhuma categoria ainda.");
        Fill(IncomeCategoryList, TransactionsViewModel.Active(ViewModel.IncomeCategories), expense: false, "Nenhuma fonte ainda.");
    }

    private void Fill(StackPanel list, IReadOnlyList<CategoryDto> categories, bool expense, string empty)
    {
        list.Children.Clear();
        foreach (var category in categories)
        {
            var row = new Grid { ColumnSpacing = 2 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            label.Children.Add(new LineIcon { Kind = TransactionsViewModel.IconFor(category), Width = 18, Height = 18, Foreground = TransactionsViewModel.ColorOf(category) });
            label.Children.Add(new TextBlock { Text = category.Name, FontWeight = Microsoft.UI.Text.FontWeights.Normal, MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis });
            var filter = new Button
            {
                Content = label, Style = (Style)Application.Current.Resources["FaButtonBase"], Background = (Brush)Application.Current.Resources["FaTransparentBrush"],
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 0, 8, 0)
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(filter, $"Mostrar só {category.Name}");
            filter.Click += (_, _) => { CategoriesFlyout.Hide(); ViewModel.SelectedCategoryId = category.Id; };
            row.Children.Add(filter);

            var menu = new MenuFlyout();
            var edit = new MenuFlyoutItem { Text = "Editar", Icon = new FontIcon { Glyph = "\uE70F" } };
            edit.Click += async (_, _) => { CategoriesFlyout.Hide(); await EditCategoryAsync(category, expense); };
            var delete = new MenuFlyoutItem { Text = "Excluir", Icon = new FontIcon { Glyph = "\uE74D" } };
            delete.Click += async (_, _) => { CategoriesFlyout.Hide(); await DeleteCategoryAsync(category.Id, category.Name, expense); };
            menu.Items.Add(edit);
            menu.Items.Add(delete);
            var more = new Button
            {
                Content = new LineIcon { Kind = "more", Width = 18, Height = 18 }, Flyout = menu, Style = (Style)Application.Current.Resources["FaButtonBase"],
                Background = (Brush)Application.Current.Resources["FaTransparentBrush"], Width = 38, Padding = new Thickness(0)
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more, $"Opções de {category.Name}");
            Grid.SetColumn(more, 1);
            row.Children.Add(more);
            list.Children.Add(row);
        }
        if (categories.Count == 0) list.Children.Add(new TextBlock { Text = empty, Style = (Style)Application.Current.Resources["FaMutedText"], Margin = new Thickness(0, 6, 0, 6) });
    }

    private async Task EditCategoryAsync(CategoryDto category, bool expense)
    {
        var dialog = new AddCategoryDialog { IsExpense = expense, XamlRoot = this.XamlRoot };
        dialog.LoadForEdit(category);
        if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;
        if (string.IsNullOrWhiteSpace(dialog.CategoryName)) return;

        var request = new UpdateCategoryRequest
        {
            Name = dialog.CategoryName,
            Color = dialog.CategoryColor,
            Icon = dialog.CategoryIcon,
            DisplayOrder = category.DisplayOrder,
            IsActive = category.IsActive,
            MonthlyBudgetLimit = expense ? dialog.CategoryBudgetLimit : category.MonthlyBudgetLimit,
            LockVersion = category.LockVersion
        };
        if (await ViewModel.UpdateCategoryAsync(category.Id, request, expense))
            App.Host.Services.GetRequiredService<InfoBarService>().Success(expense ? "Categoria atualizada." : "Fonte atualizada.");
    }

    private async Task DeleteCategoryAsync(Guid id, string name, bool expense)
    {
        var ok = await DesignedDialog.ConfirmAsync(XamlRoot, expense ? "CATEGORIA DE DESPESA" : "FONTE DE RECEITA",
            $"Excluir “{name}”?", "Lançamentos existentes não são apagados. Esta ação não pode ser desfeita.", "Excluir");
        if (!ok) return;
        var done = expense ? await ViewModel.DeleteExpenseCategoryAsync(id) : await ViewModel.DeleteIncomeCategoryAsync(id);
        if (done) App.Host.Services.GetRequiredService<InfoBarService>().Success(expense ? "Categoria excluída." : "Fonte excluída.");
    }

    // ───────────── Filters ─────────────

    /// <summary>The strip and one removable chip per filter in force.</summary>
    private void RenderFilters()
    {
        Strip.Show(ViewModel.Flow, ViewModel.SelectedDay, ViewModel.Money);
        Chips.Children.Clear();
        if (ViewModel.SelectedAccountName is { } account) Chip(account, () => ViewModel.SelectedAccountId = null);
        if (ViewModel.SelectedCategoryName is { } category) Chip(category, () => ViewModel.SelectedCategoryId = null);
        if (ViewModel.SelectedDay is { } day) Chip($"dia {day.Day}", () => ViewModel.SelectedDay = null);
        if (ViewModel.StatusFilter != "all") Chip(ViewModel.StatusFilter == "planned" ? "Previstos" : "Confirmados", () => ViewModel.StatusFilter = "all");

        void Chip(string text, Action remove)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            content.Children.Add(new TextBlock { Text = text });
            content.Children.Add(new LineIcon { Kind = "close", Width = 10, Height = 10 });
            var chip = new Button
            {
                Content = content, Style = (Style)Application.Current.Resources["FaChipButton"], FontSize = 13, MinHeight = 28, Padding = new Thickness(10, 0, 10, 1),
                Background = (Brush)Application.Current.Resources["FaDarkBrush"], Foreground = (Brush)Application.Current.Resources["FaSoftBrush"]
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(chip, $"Remover filtro {text}");
            chip.Click += (_, _) => remove();
            Chips.Children.Add(chip);
        }
    }

    private void MonthButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var option in ViewModel.MonthOptions)
        {
            var item = new RadioMenuFlyoutItem { Text = option.Label, GroupName = "month", IsChecked = option.Month == ViewModel.SelectedMonth };
            var month = option.Month;
            item.Click += (_, _) => ViewModel.SelectedMonth = month;
            menu.Items.Add(item);
        }
        menu.ShowAt(MonthButton);
    }

    private void StatusMenu_Opening(object sender, object e)
    {
        foreach (var item in StatusMenu.Items.OfType<RadioMenuFlyoutItem>()) item.IsChecked = (string)item.Tag == ViewModel.StatusFilter;
    }

    private void StatusOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioMenuFlyoutItem { Tag: string tag }) ViewModel.StatusFilter = tag;
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearFilters();
        _type.Set(0);
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"extrato-{DateTime.Now:yyyy-MM}" };
            picker.FileTypeChoices.Add("CSV", [".csv"]);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(ViewModel.BuildCsv())).ToArray();
            await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
            App.Host.Services.GetRequiredService<InfoBarService>().Success($"Extrato exportado: {file.Name}");
        }
        catch (Exception ex)
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Error($"Não foi possível exportar: {ex.Message}");
        }
    }

    // ───────────── Rows ─────────────

    private void Row_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: Guid id } element) return;
        var menu = new MenuFlyout();
        if (ViewModel.Rows.FirstOrDefault(x => x.Source.Id == id) is { IsEditable: true } row)
        {
            var edit = new MenuFlyoutItem { Text = "Editar lançamento", Icon = new FontIcon { Glyph = "\uE70F" } };
            edit.Click += async (_, _) => await EditTransactionAsync(row.Source);
            menu.Items.Add(edit);
        }
        var delete = new MenuFlyoutItem { Text = "Excluir lançamento", Icon = new FontIcon { Glyph = "" } };
        delete.Click += async (_, _) => await DeleteTransactionAsync(id);
        menu.Items.Add(delete);
        if (args.TryGetPosition(element, out var point)) menu.ShowAt(element, point);
        else menu.ShowAt(element);
        args.Handled = true;
    }

    /// <summary>A click or Enter on a row opens it.</summary>
    private async void RowsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not TransactionRow row) return;
        if (row.IsEditable) await EditTransactionAsync(row.Source);
        else App.Host.Services.GetRequiredService<InfoBarService>().Info("Só receitas e gastos são editados no extrato.");
    }

    private async void RowsList_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (FocusManager.GetFocusedElement(XamlRoot) is not ListViewItem { Content: TransactionRow row }) return;
        if (e.Key == Windows.System.VirtualKey.Delete)
        {
            e.Handled = true;
            await DeleteTransactionAsync(row.Source.Id);
        }
        else if (e.Key == Windows.System.VirtualKey.F2 && row.IsEditable)
        {
            e.Handled = true;
            await EditTransactionAsync(row.Source);
        }
    }

    /// <summary>Opens an income or expense to change it (FI16). The rest of the entry (status, due date, link to a recurrence) is kept.</summary>
    public async Task EditTransactionAsync(TransactionDto entry)
    {
        try
        {
            var apiClient = App.Host.Services.GetRequiredService<ApiClient>();
            var type = entry.TransactionType;
            var accounts = await apiClient.GetAccountsAsync();
            var categories = type == "income" ? await apiClient.GetIncomeCategoriesAsync() : await apiClient.GetExpenseCategoriesAsync();
            var dialog = new AddTransactionDialog(accounts, categories, [], type) { XamlRoot = this.XamlRoot };
            dialog.LoadForEdit(entry);
            if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;
            if (string.IsNullOrWhiteSpace(dialog.Description) || dialog.Amount <= 0) return;

            var request = new UpsertTransactionRequest
            {
                TransactionType = type,
                Description = dialog.Description,
                Status = entry.Status,
                AccountId = dialog.AccountId,
                ExpenseCategoryId = type == "expense" ? dialog.CategoryId : null,
                IncomeCategoryId = type == "income" ? dialog.CategoryId : null,
                CompetenceDate = dialog.CompetenceDate,
                DueDate = entry.DueDate,
                PaidAt = entry.PaidAt,
                // A planned entry has only the expected amount until it is confirmed.
                AmountExpected = dialog.Amount,
                AmountActual = entry.AmountActual is null ? null : dialog.Amount,
                CurrencyCode = entry.CurrencyCode,
                IsFixed = entry.IsFixed,
                LockVersion = entry.LockVersion
            };
            if (!await ViewModel.UpdateTransactionAsync((entry.Id, request))) return;
            App.Host.Services.GetRequiredService<InfoBarService>().Success("Lançamento atualizado.");
            await Accounts.LoadCommand.ExecuteAsync(null); // the balances of the cards moved with the entry
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = ex.Message;
        }
    }

    private async Task DeleteTransactionAsync(Guid id)
    {
        var ok = await DesignedDialog.ConfirmAsync(XamlRoot, "EXTRATO", "Excluir lançamento?",
            "O lançamento será removido do extrato e dos totais. Esta ação não pode ser desfeita.", "Excluir");
        if (!ok) return;
        if (!await ViewModel.DeleteTransactionAsync(id)) return;
        App.Host.Services.GetRequiredService<InfoBarService>().Success("Lançamento excluído.");
        await Accounts.LoadCommand.ExecuteAsync(null);
    }

    // ───────────── Create ─────────────

    public Task OpenCreateAsync(string kind) => kind == "account" ? _accountActions.OpenCreateAsync() : kind == "income"
        ? OpenAddTransactionDialogAsync("income", "Nova receita")
        : OpenAddTransactionDialogAsync("expense", "Novo gasto");

    private async void AddIncome_Click(object sender, RoutedEventArgs e) => await OpenAddTransactionDialogAsync("income", "Nova receita");

    private async void AddExpense_Click(object sender, RoutedEventArgs e) => await OpenAddTransactionDialogAsync("expense", "Novo gasto");

    private async Task OpenAddTransactionDialogAsync(string type, string title)
    {
        try
        {
            var apiClient = App.Host.Services.GetRequiredService<ApiClient>();
            var accounts = await apiClient.GetAccountsAsync();
            var categories = type == "income"
                ? await apiClient.GetIncomeCategoriesAsync()
                : await apiClient.GetExpenseCategoriesAsync();
            var investments = await apiClient.GetInvestmentsAsync();

            var dialog = new AddTransactionDialog(accounts, categories, investments, type)
            {
                XamlRoot = this.XamlRoot
            };

            var result = await dialog.ShowSafelyAsync(this);
            if (result != ContentDialogResult.Primary) return;
            if (string.IsNullOrWhiteSpace(dialog.Description) || dialog.Amount <= 0) return;

            var request = new UpsertTransactionRequest
            {
                TransactionType = type,
                Description = dialog.Description,
                AmountExpected = dialog.Amount,
                AmountActual = dialog.Amount,
                CompetenceDate = dialog.CompetenceDate,
                AccountId = dialog.AccountId,
                ExpenseCategoryId = type == "expense" ? dialog.CategoryId : null,
                IncomeCategoryId = type == "income" ? dialog.CategoryId : null,
                Status = "confirmed",
                IsFixed = dialog.IsFixed
            };

            // Nothing more happens when the entry was refused: no success message and no recurrence.
            if (!await ViewModel.CreateTransactionAsync(request)) return;
            App.Host.Services.GetRequiredService<InfoBarService>().Success(type == "income" ? "Receita registrada." : "Gasto registrado.");
            await Accounts.LoadCommand.ExecuteAsync(null);

            if (dialog.IsFixed && dialog.AccountId.HasValue)
            {
                var nextDate = dialog.Frequency switch
                {
                    "daily" => dialog.CompetenceDate.AddDays(dialog.IntervalValue),
                    "weekly" => dialog.CompetenceDate.AddDays(7 * dialog.IntervalValue),
                    "monthly" => dialog.CompetenceDate.AddMonths(dialog.IntervalValue),
                    "yearly" => dialog.CompetenceDate.AddYears(dialog.IntervalValue),
                    _ => dialog.CompetenceDate.AddMonths(dialog.IntervalValue)
                };

                try
                {
                    await apiClient.CreateRecurringTransactionAsync(new CreateRecurringRequest
                    {
                        TransactionKind = type,
                        AccountId = dialog.AccountId.Value,
                        ExpenseCategoryId = type == "expense" ? dialog.CategoryId : null,
                        IncomeCategoryId = type == "income" ? dialog.CategoryId : null,
                        Description = dialog.Description,
                        Frequency = dialog.Frequency,
                        IntervalValue = dialog.IntervalValue,
                        StartDate = nextDate,
                        DefaultAmount = dialog.Amount,
                        AutoConfirm = dialog.AutoConfirm,
                        CurrencyCode = "BRL"
                    });
                }
                catch (Exception ex)
                {
                    App.Host.Services.GetRequiredService<InfoBarService>().Error(
                        $"O lançamento foi registrado, mas a recorrência não foi criada: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            ViewModel.ErrorMessage = ex.Message;
        }
    }

    private async void NewExpenseCategory_Click(object sender, RoutedEventArgs e) { CategoriesFlyout.Hide(); await CreateCategoryAsync(expense: true); }

    private async void NewIncomeCategory_Click(object sender, RoutedEventArgs e) { CategoriesFlyout.Hide(); await CreateCategoryAsync(expense: false); }

    public async Task CreateCategoryAsync(bool expense)
    {
        var dialog = new AddCategoryDialog { IsExpense = expense, XamlRoot = this.XamlRoot };
        if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;
        if (string.IsNullOrWhiteSpace(dialog.CategoryName)) return;

        var request = new CreateCategoryRequest
        {
            Name = dialog.CategoryName,
            Color = dialog.CategoryColor,
            Icon = dialog.CategoryIcon,
            MonthlyBudgetLimit = expense ? dialog.CategoryBudgetLimit : null
        };
        var done = expense ? await ViewModel.CreateExpenseCategoryAsync(request) : await ViewModel.CreateIncomeCategoryAsync(request);
        if (done) App.Host.Services.GetRequiredService<InfoBarService>().Success(expense ? "Categoria criada." : "Fonte criada.");
    }

    // Rows rise in staggered the first time each container is realised (first screenful only).
    private void RowsList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Phase != 0 || args.ItemIndex > 12) return;
        Motion.EnterFromBelow(args.ItemContainer, 10, MotionTokens.Short, args.ItemIndex * MotionTokens.StaggerStep);
    }
}
