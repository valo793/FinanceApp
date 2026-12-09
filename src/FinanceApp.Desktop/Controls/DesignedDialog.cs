using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// Builds a ContentDialog in the designed chrome (DialogFrame) from code, for small prompts such as
/// confirmations and the MFA code — so no dialog in the app falls back to the native look.
/// </summary>
public static class DesignedDialog
{
    public static (ContentDialog Dialog, DialogFrame Frame) Create(
        XamlRoot root, string eyebrow, string heading, string primaryText, UIElement body, double width = 520, bool requiredNote = false)
    {
        var frame = new DialogFrame
        {
            Eyebrow = eyebrow,
            Heading = heading,
            PrimaryText = primaryText,
            ShowRequiredNote = requiredNote,
            Width = width,
            Body = body
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Style = (Style)Application.Current.Resources["FaDesignedDialogStyle"],
            Content = frame,
            RequestedTheme = ElementTheme.Dark
        };
        frame.Owner = dialog;
        return (dialog, frame);
    }

    /// <summary>Confirmation with a short message; returns true when the primary action was chosen.</summary>
    public static async System.Threading.Tasks.Task<bool> ConfirmAsync(
        XamlRoot root, string eyebrow, string heading, string message, string primaryText)
    {
        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["FaMutedText"],
            FontSize = 16
        };
        var (dialog, _) = Create(root, eyebrow, heading, primaryText, text, 520);
        return await FinanceApp.Desktop.Services.ContentDialogExtensions.ShowSafelyAsync(dialog, root) == ContentDialogResult.Primary;
    }
}
