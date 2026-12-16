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
            PlayEditorial(firstLoad: true);
            EmailInput.Focus(FocusState.Programmatic);
            ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        };
        Unloaded += (_, _) => { ViewModel.PropertyChanged -= ViewModel_PropertyChanged; ApplyCaption(false); };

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
        // The caption buttons (min/max/close, ~140 px) sit over the top-right corner: keep the top bar clear of them.
        TopBar.Padding = new Thickness(side, h < 800 ? 26 : 33, side, 0);
        TopRow.Height = new GridLength(Math.Clamp(h * 0.12, 84, 140));
        BottomRow.Height = new GridLength(Math.Clamp(h * 0.133, 32, 170));
        _half = w / 2;

        var compact = h < 800 || w < 1360;
        foreach (var line in new[] { ArtLineOne, ArtLineTwo })
        {
            line.FontSize = compact ? 48 : 64;
            line.LineHeight = compact ? 54 : 70;
        }
        var artSide = compact ? 48 : 64;
        ArtCard.Padding = compact ? new Thickness(artSide, 40, artSide, 36) : new Thickness(artSide, 56, artSide, 48);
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

    private double _half;
    private bool _swapping;

    private void SwitchMode_Click(object sender, RoutedEventArgs e) => SwapMode(!_registerMode);

    /// <summary>
    /// Spatial swap (leo, 11/12): the paper slides across to the other half as one surface while the form
    /// fades out where it is and fades back in on the half the paper left. Completo = 680 ms slide; Reduzido =
    /// 140 ms fades; Desativado = instant. Layout changes twice (paper column at the start, form column at the
    /// midpoint), never per frame: the slide is a Composition translation from the old position (FLIP).
    /// </summary>
    private void SwapMode(bool register)
    {
        if (_swapping || register == _registerMode) return;
        var level = Motion.Level;
        if (level == MotionPreference.Off || _half <= 0)
        {
            PlaceHalves(register);
            SetMode(register);
            return;
        }

        _swapping = true;
        var c = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(ArtCard).Compositor;
        var art = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(ArtCard);
        var form = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(FormHalf);
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(ArtCard, true);
        Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetIsTranslationEnabled(FormHalf, true);
        var full = level == MotionPreference.Full;
        var outMs = full ? 170 : 140;
        var dir = register ? 1f : -1f;   // paper travels right for Cadastro, left for Login

        Fade(form, 1, 0, outMs, 0);
        if (full)
        {
            // FLIP: move the paper to its new column now, then slide it from where it was.
            Grid.SetColumn(ArtCard, register ? 1 : 0);
            Root.UpdateLayout();
            var slide = c.CreateScalarKeyFrameAnimation();
            slide.InsertKeyFrame(0f, -dir * (float)_half);
            slide.InsertKeyFrame(1f, 0f, Motion.Ease(c));
            slide.Duration = TimeSpan.FromMilliseconds(680);
            art.StartAnimation("Translation.X", slide);
        }
        else
        {
            Fade(art, 1, 0, outMs, 0);
        }

        After(full ? 200 : outMs, () =>
        {
            if (!full) Grid.SetColumn(ArtCard, register ? 1 : 0);
            Grid.SetColumn(FormHalf, register ? 0 : 1);
            ApplyCaption(register);
            SetMode(register);
            if (full)
            {
                var drift = c.CreateScalarKeyFrameAnimation();
                drift.InsertKeyFrame(0f, dir * 48f);
                drift.InsertKeyFrame(1f, 0f, Motion.Ease(c));
                drift.Duration = TimeSpan.FromMilliseconds(520);
                form.StartAnimation("Translation.X", drift);
                Fade(form, 0, 1, 420, 60);
            }
            else
            {
                Fade(form, 0, 1, 140, 0);
                Fade(art, 0, 1, 140, 0);
            }
            After(full ? 560 : 160, () => _swapping = false);
        });
    }

    private void PlaceHalves(bool register)
    {
        Grid.SetColumn(ArtCard, register ? 1 : 0);
        Grid.SetColumn(FormHalf, register ? 0 : 1);
        ApplyCaption(register);
    }

    private static void Fade(Microsoft.UI.Composition.Visual v, float from, float to, int ms, int delayMs)
    {
        var a = v.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0f, from);
        a.InsertKeyFrame(1f, to, Motion.Ease(v.Compositor));
        a.Duration = TimeSpan.FromMilliseconds(ms);
        a.DelayTime = TimeSpan.FromMilliseconds(delayMs);
        a.DelayBehavior = Microsoft.UI.Composition.AnimationDelayBehavior.SetInitialValueBeforeDelay;
        v.StartAnimation("Opacity", a);
    }

    private void After(int ms, Action action)
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(ms);
        timer.IsRepeating = false;
        timer.Tick += (s, _) => { s.Stop(); action(); };
        timer.Start();
    }

    // With the paper on the right, the window's caption buttons sit on paper: darken them there.
    private static void ApplyCaption(bool paperRight)
    {
        if (App.MainWindow?.AppWindow.TitleBar is not { } bar) return;
        bar.ButtonForegroundColor = paperRight ? Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x4A, 0x46, 0x50) : Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xB1, 0xAB, 0xB8);
        bar.ButtonHoverBackgroundColor = paperRight ? Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xE2, 0xDC, 0xD2) : Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x25, 0x26, 0x30);
        bar.ButtonHoverForegroundColor = paperRight ? Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x16, 0x17, 0x1D) : Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xF4, 0xEF, 0xE7);
        bar.ButtonPressedBackgroundColor = paperRight ? Microsoft.UI.ColorHelper.FromArgb(0xFF, 0xD6, 0xCF, 0xC4) : Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x31, 0x26, 0x33);
        bar.ButtonInactiveForegroundColor = paperRight ? Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x8A, 0x85, 0x8E) : Microsoft.UI.ColorHelper.FromArgb(0xFF, 0x6E, 0x69, 0x76);
    }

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
    /// Glyph Decode on the paper headline (second line a beat later, no rise from below) and on the
    /// form title, Path Reveal of the ribbon strands and the form fields staggered in. Fields are usable at once:
    /// the stagger only moves them, it never delays focus or typing.
    /// </summary>
    private void PlayEditorial(bool firstLoad)
    {
        MotionFx.GlyphDecode(ArtLineOne, durationMs: 900);
        MotionFx.GlyphDecode(ArtLineTwo, durationMs: 1050);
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
        // 6 digits from the authenticator app, or a recovery code (XXXXX-XXXXX; 8 digits from older versions).
        var codeBox = new TextBox
        {
            MaxLength = 11,
            PlaceholderText = "000000",
            FontSize = 24,
            TextAlignment = TextAlignment.Center,
            CharacterCasing = CharacterCasing.Upper
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(codeBox, "Código de verificação");
        var body = new StackPanel { Spacing = 16 };
        body.Children.Add(new TextBlock
        {
            Text = "Digite o código de 6 dígitos gerado no seu aplicativo autenticador, ou um dos seus códigos de recuperação.",
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["FaMutedText"],
            FontSize = 16
        });
        body.Children.Add(codeBox);

        var (dialog, frame) = DesignedDialog.Create(XamlRoot, "AUTENTICAÇÃO EM DOIS FATORES", "Confirme que é você.", "Verificar", body, 520);
        frame.PrimaryRequested += (_, args) =>
        {
            var length = codeBox.Text.Trim().Length;
            if (length is not (6 or 8 or 10 or 11)) { args.Cancel = true; args.Error = "Digite os 6 dígitos do aplicativo ou um código de recuperação."; }
        };
        dialog.Opened += (_, _) => codeBox.Focus(FocusState.Programmatic);

        if (await dialog.ShowSafelyAsync(this) == ContentDialogResult.Primary)
        {
            await ViewModel.VerifyMfaCodeAsync(new MfaVerifyRequest { ChallengeToken = challengeToken, Code = codeBox.Text.Trim() });
        }
    }
}
