using System;
using System.IO;
using System.Text.Json;
using FinanceApp.Contracts.Auth;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace FinanceApp.Desktop.Pages;

/// <summary>Login (Figma 01) and Cadastro (Figma 02) as two modes of one page.</summary>
public sealed partial class LoginPage : Page
{
    private bool _registerMode;

    public LoginViewModel ViewModel { get; }

    public LoginPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<LoginViewModel>();
        InitializeComponent();

        Loaded += (_, _) =>
        {
            EnvironmentText.Text = DescribeEnvironment();
            Motion.EnterFromBelow(ArtCard, 18, 460);
            PlayEditorial(firstLoad: true);
            EmailInput.Focus(FocusState.Programmatic);
            ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= ViewModel_PropertyChanged;

        // The view model is a singleton and a new LoginPage is created on every sign-out,
        // so the MFA prompt is attached only while this page is on screen.
        Loaded += (_, _) => ViewModel.MfaChallengeRequested += OnMfaChallenge;
        Unloaded += (_, _) => ViewModel.MfaChallengeRequested -= OnMfaChallenge;
    }

    private void OnMfaChallenge(string challengeToken)
    {
        DispatcherQueue.TryEnqueue(async () => await AskMfaAsync(challengeToken));
    }

    // The Figma caption reads "Dados demonstrativos · ambiente de apresentação"; this build talks to the
    // real staging API, so the caption names the environment instead of claiming demo data.
    private static string DescribeEnvironment()
    {
        var url = Environment.GetEnvironmentVariable("Api__BaseUrl");
        if (string.IsNullOrWhiteSpace(url)) return "Ambiente local";
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? $"Conectado a {uri.Host}:{uri.Port}" : "Ambiente configurado";
    }

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var w = e.NewSize.Width; var h = e.NewSize.Height;
        var side = ShellLayout.SideMargin(w);
        TopBar.Padding = new Thickness(side, h < 800 ? 26 : 33, side, 0);
        Body.Padding = new Thickness(side, 0, side, 0);
        TopRow.Height = new GridLength(Math.Clamp(h * 0.12, 84, 140));
        BottomRow.Height = new GridLength(Math.Clamp(h * 0.133, 32, 170));
        GapColumn.Width = new GridLength(w < 1360 ? 48 : 80);
        TrailColumn.Width = new GridLength(w < 1360 ? 60 : 161, GridUnitType.Star);

        var compact = h < 800 || w < 1360;
        foreach (var line in new[] { ArtLineOne, ArtLineTwo })
        {
            line.FontSize = compact ? 48 : 64;
            line.LineHeight = compact ? 54 : 70;
        }
        ArtCard.Padding = compact ? new Thickness(32, 32, 32, 28) : new Thickness(40, 44, 40, 36);
        FormTitle.FontSize = compact ? 34 : 40;

        // Short windows: the four-field Cadastro form must fit above the fold (its scrollbar is hidden).
        var shortWindow = h < 800;
        if (shortWindow) BottomRow.Height = new GridLength(Math.Clamp(h * 0.06, 24, 60));
        FormTitle.Margin = new Thickness(0, shortWindow ? 12 : 13, 0, 0);
        PlaceForm();
        foreach (var child in Form.Children)
        {
            if (child is StackPanel group && group.Margin.Top is 20 or 12)
                group.Margin = new Thickness(0, shortWindow ? 12 : 20, 0, 0);
            else if (child is CheckBox or Button && ((FrameworkElement)child).Margin.Top is 16 or 10)
                ((FrameworkElement)child).Margin = new Thickness(0, shortWindow ? 10 : 16, 0, 0);
        }
    }

    // Figma 01: the login form hangs from the top third of the paper card (eyebrow ~90 px below its top
    // at 1440×900) instead of being centred. Cadastro and short windows stay centred so all fields fit.
    private void PlaceForm()
    {
        var h = Root.ActualHeight;
        if (h <= 0) return;
        var hang = !_registerMode && h >= 800;
        Form.VerticalAlignment = hang ? VerticalAlignment.Top : VerticalAlignment.Center;
        Form.Margin = hang ? new Thickness(0, Math.Round(Math.Max(0, h - TopRow.Height.Value - BottomRow.Height.Value) * 0.11), 0, 0) : new Thickness(0);
    }

    private void SwitchMode_Click(object sender, RoutedEventArgs e) => SetMode(!_registerMode);

    private void SetMode(bool register)
    {
        _registerMode = register;
        PlaceForm();
        ViewModel.StatusMessage = null;
        var show = register ? Visibility.Visible : Visibility.Collapsed;
        NameGroup.Visibility = show;
        ConfirmGroup.Visibility = show;
        TermsCheck.Visibility = show;
        TrustCheck.Visibility = register ? Visibility.Collapsed : Visibility.Visible;

        SwitchPrompt.Text = register ? "Já tem uma conta?" : "Ainda não tem conta?";
        SwitchButton.Content = register ? "Entrar" : "Criar conta";
        ArtEyebrow.Text = register ? "02 / SEU PRÓXIMO CAPÍTULO" : "01 / FINANÇAS, EM PERSPECTIVA";
        ArtLineOne.Text = register ? "Mais clareza." : "Seu dinheiro.";
        ArtLineTwo.Text = register ? "Mais possibilidades." : "Um novo olhar.";
        FormEyebrow.Text = register ? "COMECE POR VOCÊ" : "BEM-VINDO DE VOLTA";
        FormTitle.Text = register ? "Crie sua conta." : "Seu espaço espera.";
        PasswordInput.PlaceholderText = register ? "Crie uma senha segura" : "Sua senha";
        SubmitButton.Content = register ? "Criar minha conta" : "Entrar";
        // Cadastro has two extra fields; tighter rhythm keeps it inside the card height (Figma 02).
        foreach (var group in new FrameworkElement[] { NameGroup, (FrameworkElement)EmailInput.Parent, (FrameworkElement)PasswordInput.Parent, ConfirmGroup })
        {
            group.Margin = new Thickness(0, register ? 14 : 20, 0, 0);
        }
        UpdateSubmitState();

        PlayEditorial(firstLoad: false);
        (register ? (Control)NameInput : EmailInput).Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// Editorial Type Wipe on the paper headline (one mask per line, second line .13 · d later), Glyph Decode on the
    /// form title, Path Reveal of the ribbon strands and the form fields staggered in. Fields are usable at once:
    /// the stagger only moves them, it never delays focus or typing.
    /// </summary>
    private void PlayEditorial(bool firstLoad)
    {
        const int wipe = 1300;
        MotionFx.TypeWipe(ArtLineOne, firstLoad ? 140 : 0, wipe);
        MotionFx.TypeWipe(ArtLineTwo, (firstLoad ? 140 : 0) + (int)(wipe * .13), wipe);
        MotionFx.GlyphDecode(FormTitle, durationMs: 1000);
        if (firstLoad) ArtWaves.Reveal(1100, 40);
        var fields = new List<UIElement>();
        foreach (var child in Form.Children)
            if (child.Visibility == Visibility.Visible && child != FormTitle) fields.Add(child);
        Motion.Stagger(fields, 35, 12);
    }

    // ───────────── Success Morph on the submit button ─────────────

    private SuccessMark? _mark;

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LoginViewModel.IsBusy)) return;
        if (ViewModel.IsBusy)
        {
            _mark = new SuccessMark { Width = 28, Height = 28 };
            SubmitButton.Content = _mark;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SubmitButton, "Processando");
            _mark.Busy();
        }
        else if (_mark is not null && !_succeeded)
        {
            ResetSuccess();
        }
    }

    private bool _succeeded;

    /// <summary>Called by the shell only after the API confirmed the sign-in.</summary>
    public void ShowSuccess()
    {
        _succeeded = true;
        if (_mark is null)
        {
            _mark = new SuccessMark { Width = 28, Height = 28 };
            SubmitButton.Content = _mark;
        }
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SubmitButton, "Entrada confirmada");
        _mark.Done();
    }

    public void ResetSuccess()
    {
        _succeeded = false;
        _mark = null;
        SubmitButton.Content = _registerMode ? "Criar minha conta" : "Entrar";
        SubmitButton.ClearValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty);
    }

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        ViewModel.Password = PasswordInput.Password;
        UpdateSubmitState();
    }

    private void Confirm_PasswordChanged(object sender, RoutedEventArgs e) => UpdateSubmitState();

    private void Terms_Changed(object sender, RoutedEventArgs e) => UpdateSubmitState();

    private void UpdateSubmitState()
    {
        // The Figma keeps the primary action enabled; missing consent is reported on submit.
        StatusText.Visibility = Visibility.Visible;
    }

    private void Field_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        Submit();
    }

    private void Submit_Click(object sender, RoutedEventArgs e) => Submit();

    private void Submit()
    {
        if (ViewModel.IsBusy) return;
        if (!_registerMode)
        {
            if (ViewModel.LoginCommand.CanExecute(null)) ViewModel.LoginCommand.Execute(null);
            return;
        }

        // Client-side checks only; the API remains the authority on password rules.
        if (string.IsNullOrWhiteSpace(ViewModel.Email)) { ViewModel.StatusMessage = "Informe seu e-mail."; return; }
        if (string.IsNullOrEmpty(PasswordInput.Password)) { ViewModel.StatusMessage = "Crie uma senha."; return; }
        if (PasswordInput.Password != ConfirmInput.Password) { ViewModel.StatusMessage = "As senhas não coincidem."; return; }
        if (TermsCheck.IsChecked != true) { ViewModel.StatusMessage = "Aceite os termos para continuar."; return; }

        SaveDisplayName(NameInput.Text);
        if (ViewModel.RegisterCommand.CanExecute(null)) ViewModel.RegisterCommand.Execute(null);
    }

    // The register contract has no name field, so the display name stays on this device only.
    private static void SaveDisplayName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FinanceApp");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "profile.json"), JsonSerializer.Serialize(new { displayName = name.Trim() }));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async System.Threading.Tasks.Task AskMfaAsync(string challengeToken)
    {
        var codeBox = new TextBox
        {
            MaxLength = 6,
            PlaceholderText = "000000",
            FontSize = 24,
            TextAlignment = TextAlignment.Center,
            InputScope = new InputScope { Names = { new InputScopeName(InputScopeNameValue.NumericPin) } }
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(codeBox, "Código de verificação");
        var body = new StackPanel { Spacing = 16 };
        body.Children.Add(new TextBlock
        {
            Text = "Digite o código de 6 dígitos gerado no seu aplicativo autenticador.",
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["FaMutedText"],
            FontSize = 16
        });
        body.Children.Add(codeBox);

        var (dialog, frame) = DesignedDialog.Create(XamlRoot, "AUTENTICAÇÃO EM DOIS FATORES", "Confirme que é você.", "Verificar", body, 520);
        frame.PrimaryRequested += (_, args) =>
        {
            if (codeBox.Text.Trim().Length != 6) { args.Cancel = true; args.Error = "O código tem 6 dígitos."; }
        };
        dialog.Opened += (_, _) => codeBox.Focus(FocusState.Programmatic);

        if (await dialog.ShowSafelyAsync(this) == ContentDialogResult.Primary)
        {
            await ViewModel.VerifyMfaCodeAsync(new MfaVerifyRequest { ChallengeToken = challengeToken, Code = codeBox.Text.Trim() });
        }
    }
}
