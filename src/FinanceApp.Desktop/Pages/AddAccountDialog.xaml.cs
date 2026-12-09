using System.Globalization;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Pages;

public sealed partial class AddAccountDialog : ContentDialog
{
    private static readonly CultureInfo PtBr = new("pt-BR");
    private string _variant = "plum";
    private bool _ready;

    public AddAccountDialog()
    {
        ArtMenu = BuildArtMenu();
        InitializeComponent();
        Frame.Owner = this;
        BalanceInput.NumberFormatter = new Windows.Globalization.NumberFormatting.DecimalFormatter
        {
            FractionDigits = 2,
            IsGrouped = true,
            NumberRounder = new Windows.Globalization.NumberFormatting.IncrementNumberRounder { Increment = 0.01 }
        };
        Opened += (_, _) => NameInput.Focus(FocusState.Programmatic);
        _ready = true; // SelectionChanged fires while InitializeComponent is still creating later fields
        UpdatePreview();
    }

    public MenuFlyout ArtMenu { get; }

    public string AccountName => NameInput.Text.Trim();
    public string AccountType => (TypeInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "checking";
    public decimal OpeningBalance => double.IsNaN(BalanceInput.Value) ? 0m : (decimal)BalanceInput.Value;
    public string CurrencyCode => (CurrencyInput.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "BRL";
    public bool IncludeInNetWorth => NetWorthInput.IsChecked ?? true;

    /// <summary>Card identity chosen here; kept on this device by <see cref="CardArtStore"/> after creation.</summary>
    public string CardVariant => _variant;
    public string? LogoPath { get; private set; }
    public string? CardImagePath { get; private set; }

    private MenuFlyout BuildArtMenu()
    {
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var logo = new MenuFlyoutItem { Text = "Escolher logo…" };
        logo.Click += async (_, _) => { var p = await CardArtStore.PickImageAsync(); if (p is not null) { LogoPath = p; UpdatePreview(); } };
        var image = new MenuFlyoutItem { Text = "Escolher imagem do cartão…" };
        image.Click += async (_, _) => { var p = await CardArtStore.PickImageAsync(); if (p is not null) { CardImagePath = p; UpdatePreview(); } };
        var clear = new MenuFlyoutItem { Text = "Remover imagens" };
        clear.Click += (_, _) => { LogoPath = CardImagePath = null; UpdatePreview(); };
        menu.Items.Add(logo);
        menu.Items.Add(image);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(clear);
        return menu;
    }

    private void Input_Changed(object sender, object e) => UpdatePreview();

    private void Balance_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args) => UpdatePreview();

    private void Variant_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string v }) { _variant = v; UpdatePreview(); }
    }

    private void UpdatePreview()
    {
        if (!_ready) return;
        Preview.Variant = _variant;
        Preview.Title = string.IsNullOrWhiteSpace(NameInput.Text) ? "Minha conta" : NameInput.Text.Trim();
        Preview.TypeLabel = (TypeInput.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Conta corrente";
        var culture = CurrencyCode switch { "USD" => new CultureInfo("en-US"), "EUR" => new CultureInfo("de-DE"), _ => PtBr };
        Preview.Balance = OpeningBalance.ToString("C2", culture);
        Preview.Meta = $"{CurrencyCode} · Ativa";
        Preview.Logo = CardArtStore.FromPath(LogoPath);
        Preview.CardImage = CardArtStore.FromPath(CardImagePath);

        IdentityText.Text = (LogoPath, CardImagePath) switch
        {
            (not null, not null) => "Logo e imagem do cartão selecionados",
            (not null, null) => "Logo selecionado",
            (null, not null) => "Imagem do cartão selecionada",
            _ => "Adicionar logo ou imagem do cartão"
        };

        foreach (var chip in new[] { PlumChip, RaisedChip, PaperChip })
        {
            var selected = (string)chip.Tag == _variant;
            chip.Style = (Style)Application.Current.Resources[selected ? "FaSoftButton" : "FaRaisedButton"];
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(chip, selected ? "Selecionado" : "");
        }
    }

    private void Frame_PrimaryRequested(object? sender, DialogPrimaryEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameInput.Text))
        {
            e.Cancel = true;
            e.Error = "Dê um nome para a conta.";
            NameInput.Focus(FocusState.Programmatic);
        }
    }
}
