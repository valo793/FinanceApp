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
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(SaveText, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        ThemeInput.SelectionChanged += (_, _) => UpdateSync();
        WindowModeInput.SelectionChanged += (_, _) => UpdateSync();
        PeriodInput.SelectionChanged += (_, _) => UpdateSync();
        ShowValuesInput.Toggled += (_, _) => UpdateSync();
        Unloaded += (_, _) => StopBreathing();
        Loaded += async (_, _) =>
        {
            MotionFx.EditorialHeader(Header, Headline, "settings");
            Motion.Stagger(new UIElement[] { IndexCard, AppearanceCard, DashboardCard, SecurityCard }, 60, 16);
            SyncMotion(); FillTransitions();
            await ViewModel.LoadCommand.ExecuteAsync(null);

            SelectComboBoxTag(ThemeInput, ViewModel.Theme);
            SelectComboBoxTag(WindowModeInput, ViewModel.WindowMode);
            SelectComboBoxTag(PeriodInput, ViewModel.DefaultDashboardPeriod);
            UpdateMfaText();
            _savedState = CurrentState();
            SetSync(SyncState.Saved, animate: false);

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

    private bool _syncingTransition;

    private void FillTransitions()
    {
        _syncingTransition = true;
        TransitionInput.Items.Clear();
        foreach (var (kind, label) in PageTransitions.Catalog)
        {
            var item = new ComboBoxItem { Tag = kind.ToString(), Content = label };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, label);
            TransitionInput.Items.Add(item);
            if (kind == PageTransitions.Preference) TransitionInput.SelectedItem = item;
        }
        _syncingTransition = false;
    }

    private void TransitionInput_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingTransition || TransitionInput.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse<PageTransitionKind>(tag, out var kind)) PageTransitions.Preference = kind;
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

        SetSync(SyncState.Saving);
        await ViewModel.SaveCommand.ExecuteAsync(null);
        // "Salvo" only after the server accepted the change; a failure keeps "Não salvo".
        if (ViewModel.ErrorMessage is null) _savedState = CurrentState();
        UpdateSync(force: true);

        if (this.XamlRoot?.Content is FrameworkElement root)
        {
            root.RequestedTheme = ViewModel.Theme == "light" ? ElementTheme.Light : ElementTheme.Dark;
        }
    }

    // ───────────── Save Sync ─────────────
    // Reference (CONFIRM "save"): a badge with a signal dot. Não salvo: amber dot; Salvando…: the dot breathes
    // (opacity 1 → .2 → 1 every .7 s); Salvo: pink dot on a pink-tinted badge. The text cross-fades between states.

    private enum SyncState { Unsaved, Saving, Saved }
    private string? _savedState;
    private SyncState? _sync;

    private string CurrentState() => string.Join("|",
        (ThemeInput.SelectedItem as ComboBoxItem)?.Tag, (WindowModeInput.SelectedItem as ComboBoxItem)?.Tag,
        (PeriodInput.SelectedItem as ComboBoxItem)?.Tag, ShowValuesInput.IsOn);

    private void UpdateSync(bool force = false)
    {
        if (_savedState is null || (_sync == SyncState.Saving && !force)) return;
        SetSync(CurrentState() == _savedState ? SyncState.Saved : SyncState.Unsaved);
    }

    private void SetSync(SyncState state, bool animate = true)
    {
        if (_sync == state) return;
        _sync = state;
        SaveText.Text = state switch { SyncState.Saving => "Salvando…", SyncState.Saved => "Salvo", _ => "Não salvo" };
        SaveSignal.Fill = new Microsoft.UI.Xaml.Media.SolidColorBrush(state == SyncState.Unsaved
            ? Windows.UI.Color.FromArgb(0xFF, 0xC9, 0x94, 0x51) : Windows.UI.Color.FromArgb(0xFF, 0xCE, 0x31, 0x77));
        SaveBadge.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(state == SyncState.Saved
            ? Windows.UI.Color.FromArgb(0x29, 0xF3, 0x4F, 0x99) : Windows.UI.Color.FromArgb(0x1A, 0xF4, 0xEF, 0xE7));
        if (state == SyncState.Saving) StartBreathing(); else StopBreathing();
        if (animate && Motion.FadesEnabled) MotionFx.FadeInOver(SaveText, Motion.AnimationsEnabled ? MotionTokens.Micro : MotionTokens.ReducedFade);
    }

    private void StartBreathing()
    {
        if (!Motion.AnimationsEnabled) return;
        var v = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(SaveSignal);
        var a = v.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0f, 1f);
        a.InsertKeyFrame(.5f, .2f, v.Compositor.CreateLinearEasingFunction());
        a.InsertKeyFrame(1f, 1f, v.Compositor.CreateLinearEasingFunction());
        a.Duration = TimeSpan.FromMilliseconds(700);
        a.IterationBehavior = Microsoft.UI.Composition.AnimationIterationBehavior.Forever;
        v.StartAnimation("Opacity", a);
    }

    private void StopBreathing()
    {
        var v = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(SaveSignal);
        v.StopAnimation("Opacity");
        v.Opacity = 1;
    }

#if DEBUG
    /// <summary>Motion probe: plays the badge states without saving anything.</summary>
    internal void ProbeSaveSync(int step) => SetSync(step switch { 0 => SyncState.Unsaved, 1 => SyncState.Saving, _ => SyncState.Saved });
#endif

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
                var codes = await ViewModel.EnableMfaAsync(new MfaEnableRequest
                {
                    SecretKey = setup.SecretKey,
                    Code = codeBox.Text.Trim()
                });
                if (codes is { Count: > 0 })
                    await ShowBackupCodesAsync(codes);
            }
        }
    }

    /// <summary>The recovery codes are shown only here, once: the server keeps only their hashes.</summary>
    private async System.Threading.Tasks.Task ShowBackupCodesAsync(IReadOnlyList<string> codes)
    {
        var res = Application.Current.Resources;
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock
        {
            Text = "Guarde estes códigos num lugar seguro. Cada um entra uma única vez, no lugar do código do aplicativo, se você perder o celular. Eles não serão mostrados de novo.",
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)res["FaMutedText"],
            FontSize = 15
        });
        var text = string.Join(Environment.NewLine, codes);
        var list = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 18
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(list, "Códigos de recuperação");
        panel.Children.Add(list);
        var copy = new Button { Content = "Copiar códigos", Style = (Style)res["FaRaisedButton"], Height = 47 };
        copy.Click += (_, _) =>
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            copy.Content = "Copiados";
        };
        panel.Children.Add(copy);

        var (dialog, _) = DesignedDialog.Create(XamlRoot, "CONFIGURAÇÕES / SEGURANÇA", "Códigos de recuperação", "Já guardei", panel, 560, requiredNote: false);
        await dialog.ShowSafelyAsync(this);
    }
}
