using FinanceApp.Desktop.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// While a dashboard is unlocked its page shows only the editor: what cannot be edited there (heading, tabs, cards
/// outside the grid) leaves the screen and comes back as it was when the dashboard is locked.
/// </summary>
internal sealed class EditingFocus(Grid root, ScrollViewer scroller, params FrameworkElement[] rest)
{
    private List<(FrameworkElement Element, Visibility Was)>? _hidden;

    public void Set(bool editing)
    {
        if (editing == _hidden is not null) return;
        if (editing)
        {
            _hidden = [.. rest.Select(x => (x, x.Visibility))];
            foreach (var element in rest) element.Visibility = Visibility.Collapsed;
        }
        else
        {
            foreach (var (element, was) in _hidden!) element.Visibility = was;
            _hidden = null;
        }
        ShellLayout.SetIgnoreDock(root, editing);
        ShellLayout.Refresh(root);
        scroller.ChangeView(null, 0, null, disableAnimation: true);
    }
}
