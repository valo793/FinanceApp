using FinanceApp.Desktop.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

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

        _dismissTimer?.Stop();
        if (severity is InfoBarSeverity.Success or InfoBarSeverity.Informational && _dismissTimer is not null)
        {
            _dismissTimer.Interval = TimeSpan.FromSeconds(4.5);
            _dismissTimer.Start();
        }
    }

    public void Success(string message) => Show("Sucesso", message, InfoBarSeverity.Success);
    public void Error(string message) => Show("Erro", message, InfoBarSeverity.Error);
    public void Warning(string message) => Show("Aviso", message, InfoBarSeverity.Warning);
    public void Info(string message) => Show("Info", message, InfoBarSeverity.Informational);
}
