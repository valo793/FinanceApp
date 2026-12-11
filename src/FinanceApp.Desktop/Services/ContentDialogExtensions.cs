using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Services;

public static class ContentDialogExtensions
{
    private const int InvalidAsyncOperation = unchecked((int)0x80000019);
    private static readonly SemaphoreSlim DialogGate = new(1, 1);

    public static Task<ContentDialogResult> ShowSafelyAsync(
        this ContentDialog dialog,
        FrameworkElement owner,
        CancellationToken cancellationToken = default) =>
        ShowCoreAsync(dialog, () => owner.IsLoaded ? owner.XamlRoot : null, cancellationToken);

    public static Task<ContentDialogResult> ShowSafelyAsync(
        this ContentDialog dialog,
        XamlRoot? xamlRoot,
        CancellationToken cancellationToken = default) =>
        ShowCoreAsync(dialog, () => xamlRoot, cancellationToken);

    public static bool IsConcurrentDialogException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is COMException && current.HResult == InvalidAsyncOperation)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<ContentDialogResult> ShowCoreAsync(
        ContentDialog dialog,
        Func<XamlRoot?> getXamlRoot,
        CancellationToken cancellationToken)
    {
        await DialogGate.WaitAsync(cancellationToken);
        try
        {
            var xamlRoot = getXamlRoot();
            if (xamlRoot is null)
            {
                return ContentDialogResult.None;
            }

            dialog.XamlRoot = xamlRoot;
            // The button that was just clicked (it holds focus) becomes the dialog: see DialogMorph.
            FinanceApp.Desktop.Controls.DialogMorph.Capture(dialog, xamlRoot);
            var result = await dialog.ShowAsync();
            return FinanceApp.Desktop.Controls.DialogOutcome.Take(dialog, result);
        }
        catch (COMException)
        {
            return ContentDialogResult.None;
        }
        finally
        {
            DialogGate.Release();
        }
    }
}

