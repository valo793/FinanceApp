using System;
using System.Linq;
using FinanceApp.Contracts.Auth;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; }

    public SettingsPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<SettingsViewModel>();
        InitializeComponent();
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.MfaEnabled)) DispatcherQueue.TryEnqueue(UpdateMfaText);
        };
        Root.SizeChanged += (_, e) => ApplyDensity(e.NewSize);
        Loaded += async (_, _) =>
        {
            MotionFx.EditorialHeader(Header, Headline, "settings");
            Motion.Stagger(new UIElement[] { IndexCard, AppearanceCard, DashboardCard, SecurityCard }, 60, 16);
            SyncMotion();
            await ViewModel.LoadCommand.ExecuteAsync(null);

            SelectComboBoxTag(ThemeInput, ViewModel.Theme);
            SelectComboBoxTag(WindowModeInput, ViewModel.WindowMode);
            SelectComboBoxTag(PeriodInput, ViewModel.DefaultDashboardPeriod);
            UpdateMfaText();

            if (this.XamlRoot?.Content is FrameworkElement root)
            {
                root.RequestedTheme = ViewModel.Theme == "light" ? ElementTheme.Light : ElementTheme.Dark;
            }
        };
    }

    private bool _syncingMotion;

    private void SyncMotion()
    {
        _syncingMotion = true;
        SelectComboBoxTag(MotionInput, Motion.Preference.ToString());
        _syncingMotion = false;
        MotionNote.Visibility = !Motion.SystemAnimationsEnabled && Motion.Preference != MotionPreference.Off
            ? Visibility.Visible : Visibility.Collapsed;
    }

    // Motion preference is a device setting: applied and stored immediately (motion.txt), no server call.
    private void MotionInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingMotion || MotionInput.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse<MotionPreference>(tag, out var pref)) Motion.Preference = pref;
        SyncMotion();
    }

    private void UpdateMfaText() =>
        MfaStatusText.Text = ViewModel.MfaEnabled
            ? "Ativa. Seu acesso pede o código do aplicativo autenticador."
            : "Uma camada extra para o seu acesso.";

    private void ApplyDensity(Windows.Foundation.Size size)
    {
        var compact = size.Width < 1360 || size.Height < 800;
        Headline.FontSize = compact ? 30 : 40;
        Header.Margin = new Thickness(0, 0, 0, compact ? 14 : 24);
        IndexTitle.FontSize = compact ? 28 : 34;
        var pad = compact ? new Thickness(22, 16, 22, 16) : new Thickness(25, 24, 25, 24);
        AppearanceCard.Padding = DashboardCard.Padding = SecurityCard.Padding = pad;
        var gap = new Thickness(0, compact ? 12 : 22, 0, 0);
        AppearanceGrid.Margin = DashboardGrid.Margin = SecurityRow.Margin = gap;
        Sections.RowSpacing = compact ? 12 : 21;
        foreach (var card in new[] { AppearanceCard, DashboardCard, SecurityCard })
        {
            var title = (card.Child as Panel)?.Children.OfType<TextBlock>().FirstOrDefault(t => (t.Tag as string) == "section");
            if (title is not null) title.FontSize = compact ? 20 : 23;
        }
        Row1.MinHeight = Row2.MinHeight = compact ? 0 : 176;
        Row3.MinHeight = compact ? 0 : 140;
        // Short windows size the sections to their content so nothing is squeezed.
        Row1.Height = compact ? GridLength.Auto : new GridLength(178, GridUnitType.Star);
        Row2.Height = compact ? GridLength.Auto : new GridLength(178, GridUnitType.Star);
        Row3.Height = compact ? GridLength.Auto : new GridLength(150, GridUnitType.Star);
    }

    private void SelectComboBoxTag(ComboBox comboBox, string? tagValue)
    {
        if (tagValue == null) return;
        for (int i = 0; i < comboBox.Items.Count; i++)
        {
            if (comboBox.Items[i] is ComboBoxItem item && item.Tag?.ToString() == tagValue)
            {
                comboBox.SelectedIndex = i;
                break;
            }
        }
    }

    private void Index_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var (card, target) = tag switch
        {
            "1" => (AppearanceCard, (Control)ThemeInput),
            "2" => (DashboardCard, ShowValuesInput),
            _ => (SecurityCard, MfaToggleButton)
        };
        card.StartBringIntoView();
        target.Focus(FocusState.Keyboard);
        Motion.PopIn(card, 260);
    }

    private async void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.Theme = (ThemeInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "dark";
        ViewModel.WindowMode = (WindowModeInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "windowed";
        ViewModel.DefaultDashboardPeriod = (PeriodInput.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "current_month";

        await ViewModel.SaveCommand.ExecuteAsync(null);

        if (this.XamlRoot?.Content is FrameworkElement root)
        {
            root.RequestedTheme = ViewModel.Theme == "light" ? ElementTheme.Light : ElementTheme.Dark;
        }
    }

    private static TextBox CodeBox() => new()
    {
        MaxLength = 6,
        PlaceholderText = "000000",
        FontSize = 20,
        CharacterSpacing = 200,
        InputScope = new Microsoft.UI.Xaml.Input.InputScope { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Number) } },
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    private async void MfaToggle_Click(object sender, RoutedEventArgs e)
    {
        var res = Application.Current.Resources;
        if (ViewModel.MfaEnabled)
        {
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(new TextBlock
            {
                Text = "Para desativar, digite o código atual do seu aplicativo autenticador.",
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)res["FaMutedText"],
                FontSize = 15
            });
            var codeBox = CodeBox();
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(codeBox, "Código de 6 dígitos");
            panel.Children.Add(codeBox);

            var (dialog, frame) = DesignedDialog.Create(XamlRoot, "CONFIGURAÇÕES / SEGURANÇA", "Desativar 2FA", "Desativar", panel, 560, requiredNote: false);
            frame.PrimaryRequested += (_, a) =>
            {
                if (codeBox.Text.Trim().Length != 6) { a.Cancel = true; a.Error = "Digite os 6 dígitos do código."; }
            };
            dialog.Opened += (_, _) => codeBox.Focus(FocusState.Programmatic);
            if (await dialog.ShowSafelyAsync(this) == ContentDialogResult.Primary)
            {
                await ViewModel.DisableMfaAsync(codeBox.Text.Trim());
            }
        }
        else
        {
            var setup = await ViewModel.GetMfaSetupAsync();
            if (setup == null) return;

            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(new TextBlock
            {
                Text = "Adicione a chave abaixo no seu aplicativo autenticador (Google Authenticator, Microsoft Authenticator…) e digite o código gerado.",
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)res["FaMutedText"],
                FontSize = 15
            });

            var secretGrid = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 4, 0, 4) };
            secretGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            secretGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var secretBox = new TextBox { Text = setup.SecretKey, IsReadOnly = true, FontFamily = new FontFamily("Consolas") };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(secretBox, "Chave do autenticador");
            secretGrid.Children.Add(secretBox);
            var copyBtn = new Button { Content = "Copiar", Style = (Style)res["FaRaisedButton"], Height = 47 };
            copyBtn.Click += (_, _) =>
            {
                var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
                package.SetText(setup.SecretKey);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
                copyBtn.Content = "Copiada";
            };
            Grid.SetColumn(copyBtn, 1);
            secretGrid.Children.Add(copyBtn);
            panel.Children.Add(secretGrid);

            panel.Children.Add(new TextBlock { Text = "Código de 6 dígitos *", Style = (Style)res["FaLabelText"], FontSize = 14, Margin = new Thickness(0, 6, 0, 0) });
            var codeBox = CodeBox();
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(codeBox, "Código de 6 dígitos");
            panel.Children.Add(codeBox);

            var (dialog, frame) = DesignedDialog.Create(XamlRoot, "CONFIGURAÇÕES / SEGURANÇA", "Ativar 2FA", "Ativar", panel, 600, requiredNote: true);
            frame.PrimaryRequested += (_, a) =>
            {
                if (codeBox.Text.Trim().Length != 6) { a.Cancel = true; a.Error = "Digite os 6 dígitos do código."; }
            };
            dialog.Opened += (_, _) => codeBox.Focus(FocusState.Programmatic);
            if (await dialog.ShowSafelyAsync(this) == ContentDialogResult.Primary)
            {
                await ViewModel.EnableMfaAsync(new MfaEnableRequest
                {
                    SecretKey = setup.SecretKey,
                    Code = codeBox.Text.Trim()
                });
            }
        }
    }
}
