using FinanceApp.Desktop.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Operational feedback: a Toast Stack in the top-right corner (reference CONFIRM "toast"): each new message is
/// prepended and slides in (translateY 12 → 0, opacity, .35 s on cubic-bezier(.16,1,.3,1)); at most three stay;
/// the older ones glide down to their new places (FLIP). Success and information leave by themselves after
/// 5.6 s (fade + rise); errors and warnings stay until closed. Success toasts carry the Success Morph in their icon.
/// </summary>
public sealed class InfoBarService
{
    private const int MaxToasts = 3;
    private Panel? _host;
    private InfoBar? _template;

    public void Register(Panel host, InfoBar template)
    {
        _host = host;
        _template = template;
        template.Visibility = Visibility.Collapsed;
    }

    public void Show(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        if (_host is null || _template is null) return;
        var before = MicroFx.CapturePositions(_host);
        var bar = new InfoBar
        {
            Title = title, Message = message, Severity = severity, IsOpen = true, IsIconVisible = true,
            MaxWidth = _template.MaxWidth, Background = _template.Background, Foreground = _template.Foreground,
            CornerRadius = _template.CornerRadius, Tag = new object(),
        };
        bar.Closed += (_, _) => Remove(bar, animate: false);
        _host.Children.Insert(0, bar);
        var toasts = _host.Children.OfType<InfoBar>().Where(b => b != _template).ToList();
        foreach (var extra in toasts.Skip(MaxToasts)) Remove(extra, animate: true);

        if (Motion.AnimationsEnabled) Motion.EnterFromBelow(bar, 12, 350);
        else if (Motion.FadesEnabled) MotionFx.FadeIn(bar);
        MicroFx.Flip(_host, before, 350, enterNew: false);

        if (severity == InfoBarSeverity.Success) PlaceSuccessMark(bar);

        // Every toast fades away on its own after about five seconds.
        {
            var timer = bar.DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(5);
            timer.IsRepeating = false;
            timer.Tick += (_, _) => { timer.Stop(); Motion.LiveTimers.Remove(timer); Remove(bar, animate: true); };
            Motion.LiveTimers.Add(timer);
            timer.Start();
        }
    }

    private void Remove(InfoBar bar, bool animate)
    {
        if (_host is null || !_host.Children.Contains(bar)) return;
        void Drop()
        {
            if (_host is null || !_host.Children.Contains(bar)) return;
            var before = MicroFx.CapturePositions(_host);
            _host.Children.Remove(bar);
            MicroFx.Flip(_host, before, 350, enterNew: false);
        }
        if (animate) Motion.ExitThen(bar, Drop, lift: 4, durationMs: MotionTokens.Medium); else Drop();
    }

    // Success Morph inside the toast's own icon slot (template part StandardIconArea): the disc pops and the tick
    // draws. The toast only appears after the API answered, so the morph never claims success early.
    private static void PlaceSuccessMark(InfoBar bar, int attempt = 0)
    {
        bar.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            // The template is applied on a layout pass after IsOpen; retry a few times until the part exists.
            if (MicroFx.FindByName(bar, "StandardIconArea") is not Grid area)
            {
                if (attempt < 10)
                {
                    var retry = bar.DispatcherQueue.CreateTimer();
                    retry.Interval = TimeSpan.FromMilliseconds(30);
                    retry.IsRepeating = false;
                    retry.Tick += (_, _) => { retry.Stop(); Motion.LiveTimers.Remove(retry); PlaceSuccessMark(bar, attempt + 1); };
                    Motion.LiveTimers.Add(retry);
                    retry.Start();
                }
                return;
            }
            foreach (var part in area.Children) if (part is TextBlock tb) tb.Opacity = 0;
            var icon = MicroFx.FindByName(area, "StandardIcon") as FrameworkElement;
            var mark = new SuccessMark { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = icon?.Margin ?? new Thickness(0, 16, 14, 0) };
            area.Children.Add(mark);
            mark.Done();
        });
    }

    public void Success(string message) => Show("Sucesso", message, InfoBarSeverity.Success);
    public void Error(string message) => Show("Erro", message, InfoBarSeverity.Error);
    public void Warning(string message) => Show("Aviso", message, InfoBarSeverity.Warning);
    public void Info(string message) => Show("Info", message, InfoBarSeverity.Informational);
}
