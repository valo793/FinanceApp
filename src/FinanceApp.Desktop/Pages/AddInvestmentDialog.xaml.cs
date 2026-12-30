using System;
using System.Linq;
using System.Threading.Tasks;
using FinanceApp.Contracts.Investments;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Globalization.NumberFormatting;

namespace FinanceApp.Desktop.Pages;

/// <summary>Figma Modal/Novo investimento. Same public surface the Investments page already reads.</summary>
public sealed partial class AddInvestmentDialog : ContentDialog
{
    private readonly ApiClient _apiClient;
    private bool _isValidating;

    private static decimal Safe(double v) => double.IsNaN(v) ? 0m : (decimal)v;

    public string InvestmentName => NameInput.Text.Trim();
    public string? Ticker => string.IsNullOrWhiteSpace(TickerInput.Text) ? null : TickerInput.Text.Trim().ToUpper();
    public string AssetType => (AssetTypeInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "stock";
    public decimal Quantity => Safe(QuantityInput.Value);
    public decimal AveragePrice => Safe(AveragePriceInput.Value);
    public decimal CurrentPrice => Safe(CurrentPriceInput.Value);
    public string RiskLevel => (RiskLevelInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "moderate";
    public bool IsWatchlist => IsWatchlistInput.IsChecked ?? false;

    /// <summary>Opening from the Watchlist tab starts the form as a watched asset.</summary>
    public void PresetWatchlist(bool watchlist) => IsWatchlistInput.IsChecked = watchlist;

    public string? IndexerType => IndexerPanel.Visibility == Visibility.Visible ? (IndexerTypeInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() : null;
    public decimal? IndexerRate => IndexerPanel.Visibility == Visibility.Visible ? Safe(IndexerRateInput.Value) : null;
    public decimal? IndexerAdditionalRate => IndexerPanel.Visibility == Visibility.Visible && AdditionalField.Visibility == Visibility.Visible ? Safe(IndexerAdditionalRateInput.Value) : null;

    private Guid? _existingAccountId;
    private bool _isEditing;
    private DateOnly? _existingPurchaseDate;

    public Guid? AccountId => AccountInput.SelectedValue as Guid?;
    public DateOnly? PurchaseDate => PurchaseDateInput.Date.HasValue ? DateOnly.FromDateTime(PurchaseDateInput.Date.Value.DateTime) : null;

    public AddInvestmentDialog()
    {
        InitializeComponent();
        Frame.Owner = this;
        var pt = new[] { "pt-BR" };
        AveragePriceInput.NumberFormatter = new DecimalFormatter(pt, "BR") { FractionDigits = 2, IsGrouped = true };
        CurrentPriceInput.NumberFormatter = new DecimalFormatter(pt, "BR") { FractionDigits = 2, IsGrouped = true };
        QuantityInput.NumberFormatter = new DecimalFormatter(pt, "BR") { FractionDigits = 0, IsGrouped = true };
        IndexerRateInput.NumberFormatter = new DecimalFormatter(pt, "BR") { FractionDigits = 0 };
        IndexerAdditionalRateInput.NumberFormatter = new DecimalFormatter(pt, "BR") { FractionDigits = 2 };
        _apiClient = App.Host.Services.GetRequiredService<ApiClient>();
        Loaded += AddInvestmentDialog_Loaded;
        Opened += (_, _) =>
        {
            ApplyDensity();
            Ticker_TextChanged(this, null!);
            (TickerPanel.Visibility == Visibility.Visible ? (Control)TickerInput : NameInput).Focus(FocusState.Programmatic);
        };
    }

    // Short windows (720 px) tighten the two lower panels so the whole form fits without scrolling.
    private void ApplyDensity()
    {
        if (XamlRoot is null) return;
        // The Figma width (1236) leaves no margin in a 1280 window: keep at least 24 px each side.
        Frame.Width = Math.Min(1236, XamlRoot.Size.Width - 50);
        if (XamlRoot.Size.Height >= 800) return;
        AcquisitionPanel.Padding = RiskPanel.Padding = new Thickness(20, 16, 20, 16);
        AcquisitionGrid.Margin = new Thickness(0, 12, 0, 0);
        AcquisitionGrid.RowSpacing = 10;
        BodyGrid.RowSpacing = 12;
        IsWatchlistInput.Margin = new Thickness(0, 8, 0, 0);
        if (RiskPanel.Child is StackPanel risk)
        {
            foreach (var label in risk.Children.OfType<TextBlock>().Where(t => t.Margin.Top >= 18))
                label.Margin = new Thickness(0, 10, 0, 6);
        }
    }

    private async void AddInvestmentDialog_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var accounts = await _apiClient.GetAccountsAsync();
            AccountInput.ItemsSource = accounts;
            if (_existingAccountId.HasValue)
            {
                AccountInput.SelectedValue = _existingAccountId.Value;
            }
            else if (accounts.Count == 1 && !_isEditing)
            {
                AccountInput.SelectedIndex = 0;
            }
        }
        catch (Exception ex)
        {
            // Said out loud: an empty list would look like "you have no accounts".
            AccountInput.PlaceholderText = "Contas indisponíveis agora";
            ShowStatus($"Não foi possível carregar suas contas: {ex.Message}", "FaSoftBrush");
        }

        if (_existingPurchaseDate.HasValue)
        {
            PurchaseDateInput.Date = new DateTimeOffset(_existingPurchaseDate.Value.ToDateTime(TimeOnly.MinValue));
        }
    }

    public AddInvestmentDialog(InvestmentDto existing) : this()
    {
        Frame.Eyebrow = "INVESTIMENTOS / CARTEIRA";
        Frame.Heading = "Editar investimento";
        Frame.PrimaryText = "Salvar alterações";
        NameInput.Text = existing.Name;
        TickerInput.Text = existing.Ticker ?? string.Empty;
        QuantityInput.Value = (double)existing.Quantity;
        AveragePriceInput.Value = (double)existing.AveragePrice;
        CurrentPriceInput.Value = (double)existing.CurrentPrice;
        IsWatchlistInput.IsChecked = existing.IsWatchlist;

        _isEditing = true;
        _existingAccountId = existing.AccountId;
        _existingPurchaseDate = existing.PurchaseDate;

        SetComboBoxSelectedTag(AssetTypeInput, existing.AssetType);
        SetComboBoxSelectedTag(RiskLevelInput, existing.RiskLevel);

        if (HasIndexer(existing.AssetType))
        {
            IndexerPanel.Visibility = Visibility.Visible;
            if (existing.IndexerType != null)
            {
                SetComboBoxSelectedTag(IndexerTypeInput, existing.IndexerType);
                IndexerRateInput.Value = (double)(existing.IndexerRate ?? 0m);
                if (existing.IndexerType == "ipca")
                {
                    ShowAdditional(true);
                    IndexerAdditionalRateInput.Value = (double)(existing.IndexerAdditionalRate ?? 0m);
                }
            }
        }
    }

    private static bool HasIndexer(string? assetType) => assetType is "cdb" or "lca" or "tesouro";

    private static void SetComboBoxSelectedTag(ComboBox comboBox, string tagValue)
    {
        for (int i = 0; i < comboBox.Items.Count; i++)
        {
            if (comboBox.Items[i] is ComboBoxItem item && item.Tag?.ToString() == tagValue)
            {
                comboBox.SelectedIndex = i;
                break;
            }
        }
    }

    private void AssetTypeInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IndexerPanel == null || TickerPanel == null) return;

        var selectedTag = (AssetTypeInput.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        TickerInput.PlaceholderText = selectedTag == "tesouro" ? "Ex.: TD-SELIC-2029" : "Ex.: PETR4.SA";
        if (HasIndexer(selectedTag))
        {
            IndexerPanel.Visibility = Visibility.Visible;
            // A bond of Tesouro Direto may have the code of its official price; without one it follows the rate.
            if (selectedTag == "tesouro")
            {
                TickerPanel.Visibility = Visibility.Visible;
                return;
            }
            TickerPanel.Visibility = Visibility.Collapsed;
            TickerInput.Text = string.Empty;
            ValidationStatusText.Visibility = Visibility.Collapsed;
        }
        else
        {
            IndexerPanel.Visibility = Visibility.Collapsed;
            TickerPanel.Visibility = Visibility.Visible;
        }
    }

    private void IndexerTypeInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AdditionalField == null) return;
        ShowAdditional((IndexerTypeInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "ipca");
    }

    private void ShowAdditional(bool on)
    {
        AdditionalField.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        AdditionalColumn.Width = on ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    }

    // The identity tile previews the badge the asset gets in the lists (ticker or name initials).
    private void Ticker_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IdentityBadge is null || IdentityPlus is null || TickerInput is null || NameInput is null) return;
        var source = !string.IsNullOrWhiteSpace(TickerInput.Text) ? TickerInput.Text.Trim() : NameInput.Text.Trim();
        var letters = new string(source.Where(char.IsLetterOrDigit).Take(3).ToArray()).ToUpperInvariant();
        IdentityBadge.Text = letters;
        IdentityBadge.Visibility = letters.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdentityPlus.Visibility = letters.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void TickerInput_LostFocus(object sender, RoutedEventArgs e) => await RunTickerValidationAsync();

    private async void ValidateTickerButton_Click(object sender, RoutedEventArgs e) => await RunTickerValidationAsync();

    private void ShowStatus(string text, string brushKey)
    {
        ValidationStatusText.Text = text;
        ValidationStatusText.Foreground = (Brush)Application.Current.Resources[brushKey];
        ValidationStatusText.Visibility = Visibility.Visible;
    }

    private async Task RunTickerValidationAsync()
    {
        var ticker = TickerInput.Text?.Trim();
        if (string.IsNullOrWhiteSpace(ticker) || _isValidating) return;

        _isValidating = true;
        ValidationProgress.Visibility = Visibility.Visible;
        ValidationProgress.IsActive = true;
        ValidationStatusText.Visibility = Visibility.Collapsed;
        ValidateTickerButton.IsEnabled = false;

        try
        {
            var result = await _apiClient.ValidateTickerAsync(ticker);
            if (result != null && result.IsValid)
            {
                NameInput.Text = result.Name;
                CurrentPriceInput.Value = (double)result.CurrentPrice;
                SetComboBoxSelectedTag(AssetTypeInput, result.AssetType);
                ShowStatus("Ticker validado. Nome e preço atual preenchidos.", "FaGreenBrush");
            }
            else
            {
                ShowStatus("Ticker não encontrado. Confira o código (ex.: PETR4.SA).", "FaSoftBrush");
            }
        }
        catch
        {
            ShowStatus("Não foi possível validar agora. Você pode preencher manualmente.", "FaSoftBrush");
        }
        finally
        {
            ValidationProgress.IsActive = false;
            ValidationProgress.Visibility = Visibility.Collapsed;
            ValidateTickerButton.IsEnabled = true;
            _isValidating = false;
        }
    }

    private void Frame_PrimaryRequested(object? sender, DialogPrimaryEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameInput.Text))
        {
            e.Cancel = true; e.Error = "Informe o nome do ativo."; NameInput.Focus(FocusState.Programmatic);
        }
        else if (Quantity <= 0)
        {
            e.Cancel = true; e.Error = "A quantidade precisa ser maior que zero."; QuantityInput.Focus(FocusState.Programmatic);
        }
        else if (AveragePrice < 0 || CurrentPrice < 0)
        {
            e.Cancel = true; e.Error = "Os preços não podem ser negativos."; AveragePriceInput.Focus(FocusState.Programmatic);
        }
    }
}
