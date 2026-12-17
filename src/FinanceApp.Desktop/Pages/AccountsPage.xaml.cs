using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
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

public sealed partial class AccountsPage : Page
{
    private static readonly CultureInfo PtBr = new("pt-BR");
    private static readonly string[] Variants = ["plum", "raised", "paper"];

    public AccountsViewModel ViewModel { get; }
    private DashboardViewModel Values => App.Host.Services.GetRequiredService<DashboardViewModel>();

    public AccountsPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<AccountsViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AccountsViewModel.Accounts)) DispatcherQueue.TryEnqueue(Render);
            if (e.PropertyName == nameof(AccountsViewModel.ErrorMessage) && !string.IsNullOrEmpty(ViewModel.ErrorMessage))
                App.Host.Services.GetRequiredService<InfoBarService>().Error(ViewModel.ErrorMessage);
        };
        Values.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DashboardViewModel.HideValues))
            {
                DispatcherQueue.TryEnqueue(Render);
                DispatcherQueue.TryEnqueue(() => Motion.PrivacyReveal(TotalText, CardStrip));
            }
        };
        Root.SizeChanged += (_, e) => ApplyDensity(e.NewSize);
        Loaded += async (_, _) =>
        {
            MotionFx.EditorialHeader(Header, Headline, "accounts");
            Motion.Stagger(new UIElement[] { Summary, CardScroller, BottomRow }, 70, 18);
            Render();
            await ViewModel.LoadCommand.ExecuteAsync(null);
        };
    }

    private void ApplyDensity(Windows.Foundation.Size size)
    {
        var compact = size.Width < 1360 || size.Height < 800;
        Headline.FontSize = compact ? 30 : 40;
        TotalText.FontSize = compact ? 42 : 60;
        Header.Margin = new Thickness(0, 0, 0, compact ? 10 : 18);
        Summary.Margin = new Thickness(0, 0, 0, compact ? 16 : 26);
        GapRow.Height = new GridLength(compact ? 16 : 21);
        var shortWindow = size.Height < 800; // 1280×720 and other short windows
        if (shortWindow) TotalText.FontSize = 36;
        IdentityCard.Padding = shortWindow ? new Thickness(20, 16, 20, 14) : new Thickness(21, 20, 21, 18);
        IdentityStack.RowSpacing = shortWindow ? 10 : 8;
        Grid.SetRow(IdentityButton, shortWindow ? 0 : 2);
        Grid.SetColumn(IdentityButton, shortWindow ? 1 : 0);
        IdentityButton.Margin = new Thickness(0, shortWindow ? 0 : 2, 0, 0);
        IdentityTitle.FontSize = shortWindow ? 20 : 23;
        IdentityText.FontSize = shortWindow ? 14 : 15;
        IdentityButton.Height = shortWindow ? 38 : 44;
        ManageCard.Padding = shortWindow ? new Thickness(20, 14, 20, 14) : new Thickness(21, 22, 21, 20);
    }

    private string Money(decimal value) => Values.HideValues ? "R$ —" : value.ToString("C2", PtBr);

    private static IEnumerable<AccountDto> Ordered(IEnumerable<AccountDto> items) =>
        items.OrderByDescending(a => a.IsActive).ThenBy(a => a.Name, StringComparer.CurrentCulture);

    private void Render()
    {
        var accounts = Ordered(ViewModel.Accounts ?? []).ToList();
        // Reais only; other currencies are shown apart, without conversion (FI16, SIM-17).
        var (reais, others) = AccountTotals.Of(accounts);
        TotalText.Text = Money(reais);
        ForeignTotalText.Text = AccountTotals.OthersText(others, Values.HideValues);
        ForeignTotalText.Visibility = others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Metric count: from zero on the first reveal of the session, then from the last total shown.
        if (ViewModel.Accounts is { Count: > 0 })
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Motion.CountUp(TotalText, "accounts.total"));
        var active = accounts.Count(a => a.IsActive);
        ActiveCountText.Text = active == 1 ? "1 conta ativa" : $"{active} contas ativas";

        BuildStrip(accounts);
    }

    // Tile Shuffle: cards keyed by account id glide from their previous place when the order changes
    // (an account activated or deactivated moves); the others stay put.
    private void BuildStrip(IReadOnlyList<AccountDto> accounts)
    {
        var before = MicroFx.CapturePositions(CardStrip);
        CardStrip.Children.Clear();
        EmptyCards.Visibility = accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < accounts.Count; i++)
        {
            var card = BuildCard(accounts[i], i);
            card.Tag = accounts[i].Id;
            CardStrip.Children.Add(card);
        }
        SizeCards();
        MicroFx.Flip(CardStrip, before, enterNew: false);
    }

#if DEBUG
    /// <summary>Motion probe: replays the shuffle with the current cards in reverse order (display only).</summary>
    internal void ProbeShuffle() => BuildStrip(Ordered(ViewModel.Accounts ?? []).Reverse().ToList());
#endif

    private static string VariantFor(AccountDto a, int index) => CardArtStore.LoadVariant(a.Id) ?? Variants[index % Variants.Length];

    private AccountCard BuildCard(AccountDto a, int index)
    {
        var card = new AccountCard
        {
            Variant = VariantFor(a, index),
            Title = a.Name,
            Balance = AccountTotals.Balance(a.CurrentBalanceCached, a.CurrencyCode, Values.HideValues),
            TypeLabel = CardArtStore.TypeLabel(a.AccountType),
            Meta = $"{a.CurrencyCode} · {(a.IsActive ? "Ativa" : "Inativa")}",
            Logo = CardArtStore.Load(a.Id, CardArtStore.Slot.Logo),
            CardImage = CardArtStore.Load(a.Id, CardArtStore.Slot.Card),
            Opacity = a.IsActive ? 1 : 0.55,
            IsTabStop = true,
            UseSystemFocusVisuals = true
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card, $"{a.Name}, {CardArtStore.TypeLabel(a.AccountType)}, saldo {AccountTotals.Balance(a.CurrentBalanceCached, a.CurrencyCode, Values.HideValues)}");
        Motion.AttachHoverLift(card);

        var menu = new MenuFlyout();
        var personalize = new MenuFlyoutItem { Text = "Personalizar imagem", Icon = new FontIcon { Glyph = "" } };
        personalize.Click += async (_, _) => await PersonalizeAsync(a.Id);
        var edit = new MenuFlyoutItem { Text = "Editar contas", Icon = new FontIcon { Glyph = "" } };
        edit.Click += async (_, _) => await EditAccountsAsync();
        var delete = new MenuFlyoutItem { Text = "Excluir conta", Icon = new FontIcon { Glyph = "\uE74D" } };
        delete.Click += async (_, _) => await DeleteAccountAsync(a);
        menu.Items.Add(personalize);
        menu.Items.Add(edit);
        menu.Items.Add(delete);
        card.ContextFlyout = menu;
        return card;
    }

    // Three cards fill the row exactly (Figma); more scroll horizontally at the same width.
    private void CardScroller_SizeChanged(object sender, SizeChangedEventArgs e) => SizeCards();

    private void SizeCards()
    {
        // The scroller carries 12 px of overflow room on each side (XAML): size the cards to the row, not to the room.
        var room = CardStrip.Padding;
        var w = CardScroller.ActualWidth - room.Left - room.Right;
        var h = CardScroller.ActualHeight - room.Top - room.Bottom;
        if (w <= 0) return;
        var cardWidth = Math.Floor((w - 2 * CardStrip.Spacing) / 3);
        foreach (var child in CardStrip.Children.OfType<FrameworkElement>())
        {
            child.Width = cardWidth;
            child.Height = Math.Max(0, h - (CardStrip.Children.Count > 3 ? 14 : 0));
        }
    }

    // ───────────── Create ─────────────

    /// <summary>
    /// Deletes an account (FI16). The server refuses one with entries, recurrences or assets, whose deletion would change
    /// past balances; its answer is shown as it comes.
    /// </summary>
    private async Task DeleteAccountAsync(AccountDto account)
    {
        var ok = await DesignedDialog.ConfirmAsync(XamlRoot, "CONTAS", $"Excluir “{account.Name}”?",
            "Só uma conta sem lançamentos, recorrências ou ativos pode ser excluída. Para tirar uma conta dos saldos sem mudar o histórico, desative-a em Editar contas.",
            "Excluir");
        if (!ok) return;
        if (await ViewModel.DeleteAccountAsync(account.Id))
            App.Host.Services.GetRequiredService<InfoBarService>().Success("Conta excluída.");
    }

    private async void AddAccount_Click(object sender, RoutedEventArgs e) => await OpenCreateAsync();

    public async Task OpenCreateAsync()
    {
        var dialog = new AddAccountDialog();
        var result = await dialog.ShowSafelyAsync(this);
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

        var before = (ViewModel.Accounts ?? []).Select(a => a.Id).ToHashSet();
        await ViewModel.CreateAccountCommand.ExecuteAsync(request);
        if (!string.IsNullOrEmpty(ViewModel.ErrorMessage)) return;

        // Attach the chosen card identity to the account the API just created.
        var created = (ViewModel.Accounts ?? []).FirstOrDefault(a => !before.Contains(a.Id) && a.Name == request.Name);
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
            Render();
        }
        App.Host.Services.GetRequiredService<InfoBarService>().Success("Conta criada.");
    }

    // ───────────── Identity ─────────────

    private async void Personalize_Click(object sender, RoutedEventArgs e) => await PersonalizeAsync(null);

    private async Task PersonalizeAsync(Guid? preselect)
    {
        var accounts = Ordered(ViewModel.Accounts ?? []).ToList();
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

        var variantButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        var variantNames = new (string Key, string Label)[] { ("plum", "Ameixa"), ("raised", "Grafite"), ("paper", "Papel") };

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
            var b = new Button { Content = label, Tag = key, Height = 40, Padding = new Thickness(16, 0, 16, 0) };
            b.Click += (_, _) => { variant = key; Refresh(); };
            variantButtons.Children.Add(b);
        }

        picker.SelectionChanged += (_, _) =>
        {
            logoPath = imagePath = null; clearLogo = clearImage = false;
            if (picker.SelectedItem is AccountDto a) variant = VariantFor(a, accounts.IndexOf(a));
            Refresh();
        };

        var chooseLogo = new Button { Content = "Escolher logo", Style = (Style)Application.Current.Resources["FaRaisedButton"], Height = 44, Padding = new Thickness(18, 0, 18, 0) };
        chooseLogo.Click += async (_, _) => { var p = await CardArtStore.PickImageAsync(); if (p is not null) { logoPath = p; clearLogo = false; Refresh(); } };
        var chooseImage = new Button { Content = "Escolher imagem do cartão", Style = (Style)Application.Current.Resources["FaRaisedButton"], Height = 44, Padding = new Thickness(18, 0, 18, 0) };
        chooseImage.Click += async (_, _) => { var p = await CardArtStore.PickImageAsync(); if (p is not null) { imagePath = p; clearImage = false; Refresh(); } };
        var clear = new Button { Content = "Remover imagens", Style = (Style)Application.Current.Resources["FaLinkButton"], Height = 44 };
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

        var (dialog, frame) = DesignedDialog.Create(XamlRoot, "CONTAS / IDENTIDADE", "Personalizar cartão", "Salvar", body, 1000);
        if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;
        if (picker.SelectedItem is not AccountDto target) return;

        try
        {
            CardArtStore.SaveVariant(target.Id, variant);
            if (clearLogo) CardArtStore.Remove(target.Id, CardArtStore.Slot.Logo);
            if (clearImage) CardArtStore.Remove(target.Id, CardArtStore.Slot.Card);
            if (logoPath is not null) await CardArtStore.SaveAsync(target.Id, CardArtStore.Slot.Logo, logoPath);
            if (imagePath is not null) await CardArtStore.SaveAsync(target.Id, CardArtStore.Slot.Card, imagePath);
            Render();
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

    private async void EditAccounts_Click(object sender, RoutedEventArgs e) => await EditAccountsAsync();

    private async Task EditAccountsAsync()
    {
        var accounts = Ordered(ViewModel.Accounts ?? []).ToList();
        if (accounts.Count == 0) return;

        var rows = new StackPanel { Spacing = 4 };
        var states = new Dictionary<Guid, (ToggleSwitch Active, CheckBox NetWorth)>();
        foreach (var a in accounts)
        {
            var row = new Grid { Padding = new Thickness(16, 10, 12, 10), CornerRadius = new CornerRadius(16), Background = (Brush)Application.Current.Resources["FaRaisedBrush"], ColumnSpacing = 16 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = a.Name, FontSize = 16, Foreground = (Brush)Application.Current.Resources["FaInkBrush"], TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = $"{CardArtStore.TypeLabel(a.AccountType)} · {a.CurrencyCode} · saldo inicial {a.OpeningBalance.ToString("C2", PtBr)}", FontSize = 13, Foreground = (Brush)Application.Current.Resources["FaMutedBrush"] });
            row.Children.Add(text);
            var netWorth = new CheckBox { Content = "Patrimônio", IsChecked = a.IncludeInNetWorth, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(netWorth, $"Incluir {a.Name} no patrimônio líquido");
            Grid.SetColumn(netWorth, 1);
            row.Children.Add(netWorth);
            var active = new ToggleSwitch { IsOn = a.IsActive, OnContent = "Ativa", OffContent = "Inativa", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(active, $"Conta {a.Name} ativa");
            Grid.SetColumn(active, 2);
            row.Children.Add(active);
            rows.Children.Add(row);
            states[a.Id] = (active, netWorth);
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

        var (dialog, _) = DesignedDialog.Create(XamlRoot, "CONTAS / ORGANIZAÇÃO", "Gerenciar contas", "Salvar alterações", body, 720);
        if (await dialog.ShowSafelyAsync(this) != ContentDialogResult.Primary) return;

        var changed = 0;
        foreach (var a in accounts)
        {
            var (activeSwitch, netWorthBox) = states[a.Id];
            var isActive = activeSwitch.IsOn;
            var include = netWorthBox.IsChecked == true;
            if (isActive == a.IsActive && include == a.IncludeInNetWorth) continue;

            var request = new UpdateAccountRequest
            {
                Name = a.Name,
                AccountType = a.AccountType,
                CurrencyCode = a.CurrencyCode,
                OpeningBalance = a.OpeningBalance,
                IncludeInNetWorth = include,
                IsManual = a.IsManual,
                IsActive = isActive,
                LockVersion = a.LockVersion
            };
            await ViewModel.UpdateAccountCommand.ExecuteAsync((a.Id, request));
            if (!string.IsNullOrEmpty(ViewModel.ErrorMessage)) return;
            changed++;
        }
        if (changed > 0)
        {
            App.Host.Services.GetRequiredService<InfoBarService>().Success(changed == 1 ? "Conta atualizada." : $"{changed} contas atualizadas.");
        }
    }
}
