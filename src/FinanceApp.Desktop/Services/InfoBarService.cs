using FinanceApp.Desktop.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Operational feedback toast (top right). Arrival: drops in from above on the Pop curve; a new message while one
/// is open settles in again. Success and information leave by themselves after a few seconds (fade + rise);
/// errors and warnings stay until the user closes them.
/// </summary>
public sealed class InfoBarService
{
    private InfoBar? _infoBar;
    private DispatcherQueueTimer? _dismissTimer;

    public void Register(InfoBar infoBar)
    {
        _infoBar = infoBar;
        _dismissTimer = infoBar.DispatcherQueue.CreateTimer();
        _dismissTimer.IsRepeating = false;
        _dismissTimer.Tick += (_, _) =>
        {
            if (_infoBar is { IsOpen: true } bar) Motion.ExitThen(bar, () => bar.IsOpen = false);
        };
    }

    public void Show(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        if (_infoBar == null) return;
        var wasOpen = _infoBar.IsOpen;
        _infoBar.Title = title;
        _infoBar.Message = message;
        _infoBar.Severity = severity;
        _infoBar.IsOpen = true;
        if (wasOpen) Motion.PopIn(_infoBar, MotionTokens.Short, 0.97f, 0.5f);
        else Motion.EnterFromBelow(_infoBar, -12, MotionTokens.Short);

        PlaceSuccessMark(severity == InfoBarSeverity.Success);

        _dismissTimer?.Stop();
        if (severity is InfoBarSeverity.Success or InfoBarSeverity.Informational && _dismissTimer is not null)
        {
            _dismissTimer.Interval = TimeSpan.FromSeconds(4.5);
            _dismissTimer.Start();
        }
    }

private SuccessMark? _mark;

    // Success Morph inside the toast's own icon slot (template part StandardIconArea): the disc pops and the tick
    // draws. The toast only appears after the API answered, so the morph never claims success early.
    private void PlaceSuccessMark(bool success, int attempt = 0)
    {
        if (_infoBar is null) return;
        _infoBar.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            // The template is applied on a layout pass after IsOpen; retry a few times until the part exists.
            if (FindByName(_infoBar, "StandardIconArea") is not Grid area)
            {
                if (attempt < 10)
                {
                    var retry = _infoBar.DispatcherQueue.CreateTimer();
                    retry.Interval = TimeSpan.FromMilliseconds(30);
                    retry.IsRepeating = false;
                    retry.Tick += (_, _) => { retry.Stop(); Motion.LiveTimers.Remove(retry); PlaceSuccessMark(success, attempt + 1); };
                    Motion.LiveTimers.Add(retry);
                    retry.Start();
                }
                return;
            }
            if (_mark is not null) { area.Children.Remove(_mark); _mark = null; }
            foreach (var part in area.Children) if (part is TextBlock tb) tb.Opacity = success ? 0 : 1;
            if (!success) return;
            var icon = FindByName(area, "StandardIcon") as FrameworkElement;
            _mark = new SuccessMark { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = icon?.Margin ?? new Thickness(0, 16, 14, 0) };
            area.Children.Add(_mark);
            _mark.Done();
        });
    }

    private static DependencyObject? FindByName(DependencyObject root, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement { Name: var n } && n == name) return child;
            if (FindByName(child, name) is { } hit) return hit;
        }
        return null;
    }

    public void Success(string message) => Show("Sucesso", message, InfoBarSeverity.Success);
    public void Error(string message) => Show("Erro", message, InfoBarSeverity.Error);
    public void Warning(string message) => Show("Aviso", message, InfoBarSeverity.Warning);
    public void Info(string message) => Show("Info", message, InfoBarSeverity.Informational);
}
