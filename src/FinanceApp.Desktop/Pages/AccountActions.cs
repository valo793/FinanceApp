using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Pages;

/// <summary>What can be done with the accounts, each in its dialog: create, edit, delete and personalise the card.</summary>
/// <param name="page">Page that shows the dialogs.</param>
/// <param name="viewModel">Accounts of the app.</param>
/// <param name="changed">Runs when only the look of a card changed, which the view model does not announce.</param>
internal sealed class AccountActions(Page page, AccountsViewModel viewModel, Action changed)
{
    private static readonly string[] Variants = ["plum", "indigo", "forest", "raised"];

    private static DashboardViewModel Values => App.Host.Services.GetRequiredService<DashboardViewModel>();

    public static IEnumerable<AccountDto> Ordered(IEnumerable<AccountDto> items) =>
        items.OrderByDescending(a => a.IsActive).ThenBy(a => a.Name, StringComparer.CurrentCulture);

    public static string VariantFor(AccountDto a, int index) => CardArtStore.LoadVariant(a.Id) ?? Variants[index % Variants.Length];

    // ───────────── Create ─────────────

    /// <summary>
    /// Deletes an account (FI16). The server refuses one with entries, recurrences or assets, whose deletion would change
    /// past balances; its answer is shown as it comes.
    /// </summary>
    public async Task DeleteAccountAsync(AccountDto account)
    {
        var ok = await DesignedDialog.ConfirmAsync(page.XamlRoot, "CONTAS", $"Excluir “{account.Name}”?",
            "Só uma conta sem lançamentos, recorrências ou ativos pode ser excluída. Para tirar uma conta dos saldos sem mudar o histórico, desative-a em Editar contas.",
            "Excluir");
        if (!ok) return;
        if (await viewModel.DeleteAccountAsync(account.Id))
            App.Host.Services.GetRequiredService<InfoBarService>().Success("Conta excluída.");
    }

    public async Task OpenCreateAsync()
    {
        var dialog = new AddAccountDialog(Variants[(viewModel.Accounts ?? []).Count % Variants.Length]);
        var result = await dialog.ShowSafelyAsync(page);
        if (result != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(dialog.AccountName))
        {
            return;
        }

        var request = new CreateAccountRequest
        {
            Name = dialog.AccountName,
            AccountType = dialog.AccountType,
            OpeningBalance = dialog.OpeningBalance,
            CurrencyCode = dialog.CurrencyCode,
            IncludeInNetWorth = dialog.IncludeInNetWorth,
            IsManual = true
        };

        var before = (viewModel.Accounts ?? []).Select(a => a.Id).ToHashSet();
        await viewModel.CreateAccountCommand.ExecuteAsync(request);
        if (!string.IsNullOrEmpty(viewModel.ErrorMessage)) return;

        // Attach the chosen card identity to the account the API just created.
        var created = (viewModel.Accounts ?? []).FirstOrDefault(a => !before.Contains(a.Id) && a.Name == request.Name);
        if (created is not null)
        {
            try
            {
                CardArtStore.SaveVariant(created.Id, dialog.CardVariant);
                if (dialog.LogoPath is { } logo) await CardArtStore.SaveAsync(created.Id, CardArtStore.Slot.Logo, logo);
                if (dialog.CardImagePath is { } image) await CardArtStore.SaveAsync(created.Id, CardArtStore.Slot.Card, image);
            }
            catch (Exception ex)
            {
                App.Host.Services.GetRequiredService<InfoBarService>().Warning($"Conta criada, mas a imagem não foi salva: {ex.Message}");
            }
            changed();
        }
        App.Host.Services.GetRequiredService<InfoBarService>().Success("Conta criada.");
    }

    // ───────────── Identity ─────────────

    public async Task PersonalizeAsync(Guid? preselect)
    {
        var accounts = Ordered(viewModel.Accounts ?? []).ToList();
        if (accounts.Count == 0)
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Info("Crie uma conta para personalizar o cartão.");
            return;
        }

        var picker = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, DisplayMemberPath = "Name", ItemsSource = accounts };
        picker.SelectedIndex = Math.Max(0, preselect is { } id ? accounts.FindIndex(a => a.Id == id) : 0);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(picker, "Conta");

        var preview = new AccountCard { Height = 250 };
        string? logoPath = null, imagePath = null;
        bool clearLogo = false, clearImage = false;
        string variant = "plum";

        var variantButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var variantNames = new (string Key, string Label)[] { ("plum", "Ameixa"), ("indigo", "Índigo"), ("forest", "Floresta"), ("raised", "Grafite"), ("paper", "Papel") };

        void Refresh()
        {
            if (picker.SelectedItem is not AccountDto a) return;
            preview.Variant = variant;
            preview.Title = a.Name;
            preview.Balance = AccountTotals.Balance(a.CurrentBalanceCached, a.CurrencyCode, Values.HideValues);
            preview.TypeLabel = CardArtStore.TypeLabel(a.AccountType);
            preview.Meta = $"{a.CurrencyCode} · {(a.IsActive ? "Ativa" : "Inativa")}";
            preview.Logo = clearLogo ? null : logoPath is not null ? CardArtStore.FromPath(logoPath) : CardArtStore.Load(a.Id, CardArtStore.Slot.Logo);
            preview.CardImage = clearImage ? null : imagePath is not null ? CardArtStore.FromPath(imagePath) : CardArtStore.Load(a.Id, CardArtStore.Slot.Card);
            // Live preview: the card answers each change with a short settle.
            if (preview.IsLoaded) Motion.PopIn(preview, MotionTokens.Fast, 0.98f, 0.5f);
            foreach (var b in variantButtons.Children.OfType<Button>())
            {
                var selected = (string)b.Tag == variant;
                b.Style = (Style)Application.Current.Resources[selected ? "FaSoftButton" : "FaRaisedButton"];
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(b, selected ? "Selecionado" : "");
            }
        }

        foreach (var (key, label) in variantNames)
        {
            var b = new Button { Content = label, Tag = key, Height = 38, Padding = new Thickness(12, 0, 12, 0) };
            b.Click += (_, _) => { variant = key; Refresh(); };
            variantButtons.Children.Add(b);
        }

        picker.SelectionChanged += (_, _) =>
        {
            logoPath = imagePath = null; clearLogo = clearImage = false;
            if (picker.SelectedItem is AccountDto a) variant = VariantFor(a, accounts.IndexOf(a));
            Refresh();
        };

        var chooseLogo = new Button { Content = "Escolher logo", Style = (Style)Application.Current.Resources["FaRaisedButton"], Height = 38, Padding = new Thickness(18, 0, 18, 0) };
        chooseLogo.Click += async (_, _) => { var p = await CardArtStore.PickImageAsync(); if (p is not null) { logoPath = p; clearLogo = false; Refresh(); } };
        var chooseImage = new Button { Content = "Escolher imagem do cartão", Style = (Style)Application.Current.Resources["FaRaisedButton"], Height = 38, Padding = new Thickness(18, 0, 18, 0) };
        chooseImage.Click += async (_, _) => { var p = await CardArtStore.PickImageAsync(); if (p is not null) { imagePath = p; clearImage = false; Refresh(); } };
        var clear = new Button { Content = "Remover imagens", Style = (Style)Application.Current.Resources["FaLinkButton"], Height = 38 };
        clear.Click += (_, _) => { logoPath = imagePath = null; clearLogo = clearImage = true; Refresh(); };

        var left = new StackPanel { Spacing = 16 };
        left.Children.Add(Eyebrow("01 / PRÉVIA DO CARTÃO"));
        left.Children.Add(preview);
        var right = new StackPanel { Spacing = 14 };
        right.Children.Add(Eyebrow("02 / IDENTIDADE"));
        right.Children.Add(Label("Conta"));
        right.Children.Add(picker);
        right.Children.Add(Label("Superfície"));
        right.Children.Add(variantButtons);
        right.Children.Add(Label("Imagem"));
        var imageButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        imageButtons.Children.Add(chooseLogo);
        imageButtons.Children.Add(chooseImage);
        right.Children.Add(imageButtons);
        right.Children.Add(clear);
        right.Children.Add(new TextBlock { Text = "As imagens ficam salvas apenas neste computador.", Style = (Style)Application.Current.Resources["FaMutedText"], FontSize = 13 });

        var body = new Grid { ColumnSpacing = 40 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.Children.Add(left);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        if (picker.SelectedItem is AccountDto first) variant = VariantFor(first, accounts.IndexOf(first));
        Refresh();

        var (dialog, frame) = DesignedDialog.Create(page.XamlRoot, "CONTAS / IDENTIDADE", "Personalizar cartão", "Salvar", body, 1000);
        if (await dialog.ShowSafelyAsync(page) != ContentDialogResult.Primary) return;
        if (picker.SelectedItem is not AccountDto target) return;

        try
        {
            CardArtStore.SaveVariant(target.Id, variant);
            if (clearLogo) CardArtStore.Remove(target.Id, CardArtStore.Slot.Logo);
            if (clearImage) CardArtStore.Remove(target.Id, CardArtStore.Slot.Card);
            if (logoPath is not null) await CardArtStore.SaveAsync(target.Id, CardArtStore.Slot.Logo, logoPath);
            if (imagePath is not null) await CardArtStore.SaveAsync(target.Id, CardArtStore.Slot.Card, imagePath);
            changed();
            App.Host.Services.GetRequiredService<InfoBarService>().Success($"Cartão de “{target.Name}” atualizado.");
        }
        catch (Exception ex)
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Error($"Não foi possível salvar a imagem: {ex.Message}");
        }
    }

    private static TextBlock Eyebrow(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["FaEyebrowText"], FontSize = 12, CharacterSpacing = 0 };
    private static TextBlock Label(string text) => new() { Text = text, Style = (Style)Application.Current.Resources["FaLabelText"], FontSize = 14 };

    // ───────────── Manage ─────────────

    public async Task EditAccountsAsync()
    {
        var accounts = Ordered(viewModel.Accounts ?? []).ToList();
        if (accounts.Count == 0) return;

        var rows = new StackPanel { Spacing = 4 };
        var states = new Dictionary<Guid, (ToggleSwitch Active, CheckBox NetWorth, NumberBox Opening)>();
        foreach (var a in accounts)
        {
            var row = new Grid { Padding = new Thickness(16, 10, 12, 10), CornerRadius = new CornerRadius(10), Background = (Brush)Application.Current.Resources["FaRaisedBrush"], ColumnSpacing = 16 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = a.Name, FontSize = 16, Foreground = (Brush)Application.Current.Resources["FaInkBrush"], TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = $"{CardArtStore.TypeLabel(a.AccountType)} · {a.CurrencyCode}", FontSize = 13, Foreground = (Brush)Application.Current.Resources["FaMutedBrush"] });
            row.Children.Add(text);
            var netWorth = new CheckBox { Content = "Patrimônio", IsChecked = a.IncludeInNetWorth, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(netWorth, $"Incluir {a.Name} no patrimônio líquido");
            Grid.SetColumn(netWorth, 2);
            row.Children.Add(netWorth);
            var active = new ToggleSwitch { IsOn = a.IsActive, OnContent = "Ativa", OffContent = "Inativa", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(active, $"Conta {a.Name} ativa");
            Grid.SetColumn(active, 3);
            row.Children.Add(active);
            var opening = new NumberBox
            {
                Header = "Saldo inicial",
                Value = (double)a.OpeningBalance,
                Width = 150,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden,
                NumberFormatter = new Windows.Globalization.NumberFormatting.DecimalFormatter(["pt-BR"], "BR") { FractionDigits = 2, IsGrouped = true }
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(opening, $"Saldo inicial de {a.Name}");
            ToolTipService.SetToolTip(opening, "O que a conta já tinha antes do primeiro lançamento. Num cartão, use valor negativo para o que já se devia.");
            Grid.SetColumn(opening, 1);
            row.Children.Add(opening);
            rows.Children.Add(row);
            states[a.Id] = (active, netWorth, opening);
        }

        var note = new TextBlock
        {
            Text = "Contas inativas deixam de entrar no saldo disponível. Nenhum lançamento é apagado.",
            Style = (Style)Application.Current.Resources["FaMutedText"],
            FontSize = 13,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var body = new StackPanel();
        body.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        body.Children.Add(note);

        var (dialog, _) = DesignedDialog.Create(page.XamlRoot, "CONTAS / ORGANIZAÇÃO", "Gerenciar contas", "Salvar alterações", body, 860);
        if (await dialog.ShowSafelyAsync(page) != ContentDialogResult.Primary) return;

        var changed = 0;
        foreach (var a in accounts)
        {
            var (activeSwitch, netWorthBox, openingBox) = states[a.Id];
            var isActive = activeSwitch.IsOn;
            var include = netWorthBox.IsChecked == true;
            // An emptied field keeps the balance the account had.
            var openingBalance = double.IsNaN(openingBox.Value) ? a.OpeningBalance : Math.Round((decimal)openingBox.Value, 2);
            if (isActive == a.IsActive && include == a.IncludeInNetWorth && openingBalance == a.OpeningBalance) continue;

            var request = new UpdateAccountRequest
            {
                Name = a.Name,
                AccountType = a.AccountType,
                CurrencyCode = a.CurrencyCode,
                OpeningBalance = openingBalance,
                IncludeInNetWorth = include,
                IsManual = a.IsManual,
                IsActive = isActive,
                LockVersion = a.LockVersion
            };
            await viewModel.UpdateAccountCommand.ExecuteAsync((a.Id, request));
            if (!string.IsNullOrEmpty(viewModel.ErrorMessage)) return;
            changed++;
        }
        if (changed > 0)
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Success(changed == 1 ? "Conta atualizada." : $"{changed} contas atualizadas.");
        }
    }
}
