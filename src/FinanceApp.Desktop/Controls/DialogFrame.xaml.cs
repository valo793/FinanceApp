using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Controls;

/// <summary>Arguments for <see cref="DialogFrame.PrimaryRequested"/>; set <see cref="Cancel"/> to keep the dialog open.</summary>
public sealed class DialogPrimaryEventArgs : EventArgs
{
    public bool Cancel { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// Chrome shared by every designed modal. Hosts the body, owns the footer actions and reports the
/// outcome back to <see cref="DialogOutcome"/> so callers keep using ContentDialogResult.Primary.
/// </summary>
[ContentProperty(Name = nameof(Body))]
public sealed partial class DialogFrame : UserControl
{
    public DialogFrame()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            ApplyDensity();
            Motion.Stagger(new UIElement[] { BodyPresenter }, 0, 10);
        };
    }

    /// <summary>Below 800 px of window height the chrome tightens so the body keeps most of the space.</summary>
    private void ApplyDensity()
    {
        var height = XamlRoot?.Size.Height ?? 900;
        if (height >= 800) return;
        Root.Padding = new Thickness(28, 22, 28, 20);
        HeadingText.FontSize = 30;
        BodyScroller.Margin = new Thickness(0, 18, 0, 0);
        Footer.Margin = new Thickness(0, 16, 0, 0);
    }

    public event EventHandler<DialogPrimaryEventArgs>? PrimaryRequested;

    public object? Body
    {
        get => BodyPresenter.Content;
        set => BodyPresenter.Content = value;
    }

    public string Eyebrow
    {
        get => EyebrowText.Text;
        set => EyebrowText.Text = value;
    }

    public string Heading
    {
        get => HeadingText.Text;
        set => HeadingText.Text = value;
    }

    public string PrimaryText
    {
        get => PrimaryButton.Content as string ?? string.Empty;
        set => PrimaryButton.Content = value;
    }

    public bool ShowRequiredNote
    {
        get => RequiredNote.Visibility == Visibility.Visible;
        set => RequiredNote.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Informational dialogs (e.g. shortcuts) keep only the primary "Fechar".</summary>
    public bool ShowCancel
    {
        get => CancelButton.Visibility == Visibility.Visible;
        set => CancelButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    public bool IsPrimaryEnabled
    {
        get => PrimaryButton.IsEnabled;
        set => PrimaryButton.IsEnabled = value;
    }

    public void ShowError(string? message)
    {
        ErrorText.Text = message ?? string.Empty;
        ErrorText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Primary_Click(object sender, RoutedEventArgs e) => Submit();

    private void Submit_Invoked(Microsoft.UI.Xaml.Input.KeyboardAccelerator sender, Microsoft.UI.Xaml.Input.KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Submit();
    }

    private void Submit()
    {
        var args = new DialogPrimaryEventArgs();
        PrimaryRequested?.Invoke(this, args);
        if (args.Cancel)
        {
            ShowError(args.Error);
            return;
        }

        ShowError(null);
        var dialog = FindDialog();
        if (dialog is null) return;
        DialogOutcome.Set(dialog, ContentDialogResult.Primary);
        dialog.Hide();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => FindDialog()?.Hide();

    /// <summary>Owning dialog; set by the dialog constructor. Falls back to a visual-tree walk.</summary>
    private ContentDialog? _owner;

    public ContentDialog? Owner
    {
        get => _owner;
        set
        {
            if (_owner is not null) _owner.Opened -= Owner_Opened;
            _owner = value;
            if (_owner is not null) _owner.Opened += Owner_Opened;
        }
    }

    // ContentDialog gives initial keyboard focus to the first tab stop (the close button), which draws a
    // focus ring and pops its tooltip over the frame. Start on "Cancelar" instead (the safe choice for
    // confirmations such as "Sair"), unless the dialog already moved focus to one of its fields.
    private void Owner_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (XamlRoot is null) return;
            var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot);
            if (focused is null || ReferenceEquals(focused, CloseButton))
                (CancelButton.Visibility == Visibility.Visible ? CancelButton : PrimaryButton).Focus(FocusState.Programmatic);
        });
    }

    private ContentDialog? FindDialog()
    {
        if (Owner is not null) return Owner;
        DependencyObject? current = this;
        while (current is not null)
        {
            if (current is ContentDialog dialog) return dialog;
            current = VisualTreeHelper.GetParent(current) ?? (current as FrameworkElement)?.Parent;
        }
        return null;
    }
}

/// <summary>Outcome registry for designed dialogs that close themselves through custom footer buttons.</summary>
public static class DialogOutcome
{
    private static readonly ConditionalWeakTable<ContentDialog, object> Results = new();

    public static void Set(ContentDialog dialog, ContentDialogResult result) => Results.AddOrUpdate(dialog, result);

    public static ContentDialogResult Take(ContentDialog dialog, ContentDialogResult fallback)
    {
        if (Results.TryGetValue(dialog, out var value))
        {
            Results.Remove(dialog);
            return (ContentDialogResult)value;
        }
        return fallback;
    }
}
