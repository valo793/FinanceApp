using System;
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
        CloseButton.GotFocus += CloseButton_GotFocus;
        // Any focus inside the dialog other than the close button means initial focus is settled.
        Root.GotFocus += (_, e) => { if (!ReferenceEquals(e.OriginalSource, CloseButton)) _initialFocusSettled = true; };
        Loaded += (_, _) =>
        {
            _openedAt = DateTime.UtcNow;
            ApplyDensity();
            // Modal open: the composed groups arrive one after another (value panel, form columns, footer).
            var parts = new List<UIElement>();
            if (BodyPresenter.Content is Microsoft.UI.Xaml.Controls.Panel body && body.Children.Count is > 1 and <= 4)
                parts.AddRange(body.Children.Where(c => c.Visibility == Visibility.Visible));
            else
                parts.Add(BodyPresenter);
            parts.Add(Footer);
            // Opened from a button: the button grows into the dialog (container transform) instead of the sheet lift.
            if (FindDialog() is { } owner && DialogMorph.TryOpen(owner, this)) return;
            // Sheet Lift (page lab "sheet"): the sheet rises from translateY(106 %) scale(.96) while its groups stagger in.
            MotionFx.SheetLift(this);
            Motion.Stagger(parts, 60, 12);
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

    internal Border MorphSurfacePart => MorphSurface;
    internal Border MorphOverlayPart => MorphOverlay;
    internal FrameworkElement MorphContentPart => Root;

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

    public string CancelText { set => CancelButton.Content = value; }

    public bool IsPrimaryEnabled
    {
        get => PrimaryButton.IsEnabled;
        set => PrimaryButton.IsEnabled = value;
    }

    public void ShowError(string? message)
    {
        ErrorText.Text = message ?? string.Empty;
        var wasHidden = ErrorText.Visibility == Visibility.Collapsed;
        ErrorText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
        // Inline validation message rises into place next to the actions.
        if (wasHidden && ErrorText.Visibility == Visibility.Visible) Motion.EnterFromBelow(ErrorText, 6, MotionTokens.Fast);
        // Discreet Shake on a blocked submit: the actions row says "not yet" without moving the fields.
        if (ErrorText.Visibility == Visibility.Visible) MotionFx.Shake(Footer);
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
    private DateTime _openedAt;
    private bool _initialFocusSettled;

    private void CloseButton_GotFocus(object sender, RoutedEventArgs e)
    {
        // ContentDialog may assign its initial focus after Opened; skip past the close button to the
        // next tab stop (the first field, or "Cancelar") when that happens.
        // Only the dialog's initial (non-pointer) focus is moved off the close button, however long opening took.
        if (CloseButton.FocusState == FocusState.Pointer || _initialFocusSettled) return;
        _initialFocusSettled = true;
        // Moving focus inside GotFocus is re-entrant and crashes WinUI: defer it.
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                if (XamlRoot is null || CloseButton.FocusState == FocusState.Unfocused) return;
                Control target = FirstField(BodyPresenter) ?? (CancelButton.Visibility == Visibility.Visible ? CancelButton : PrimaryButton);
                target.Focus(FocusState.Programmatic);
            }
            catch (Exception)
            {
                // Focus is cosmetic here; never let it take the dialog down.
            }
        });
    }

    private static Control? FirstField(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { Visibility: Visibility.Collapsed }) continue;
            if (child is TextBox or PasswordBox or ComboBox or NumberBox or CalendarDatePicker
                && child is Control { IsEnabled: true, IsTabStop: true } field
                && !(child is TextBox { IsReadOnly: true }))
                return field;
            if (child is NumberBox or CalendarDatePicker or ComboBox) continue;
            var found = FirstField(child);
            if (found is not null) return found;
        }
        return null;
    }
private void Owner_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (XamlRoot is null) return;
            var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot);
            if (focused is null || ReferenceEquals(focused, CloseButton))
                ((Control?)FirstField(BodyPresenter) ?? (CancelButton.Visibility == Visibility.Visible ? CancelButton : PrimaryButton)).Focus(FocusState.Programmatic);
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
