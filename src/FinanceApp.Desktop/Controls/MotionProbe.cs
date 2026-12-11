#if DEBUG
using Microsoft.UI.Dispatching;

namespace FinanceApp.Desktop.Controls;

/// <summary>
/// DEBUG-only hook for motion evidence. When FINANCEAPP_MOTION_PROBE names a file, every write to that file is read
/// as one command and run on the UI thread. It feeds simulated pointer positions straight into the effect
/// controllers (no SetCursorPos, no SendInput, nothing reaches other windows) and replays transitions that
/// would otherwise need a real sign-in or a data change. It never calls the API and never writes user data.
/// Commands: sweep:&lt;name&gt; · leave:&lt;name&gt; · scramble:&lt;text&gt; · curtain · login-success · toast-success.
/// Release builds do not contain this class.
/// </summary>
internal static class MotionProbe
{
    private static FileSystemWatcher? _watcher;
    private static string _last = "";
    private static DateTime _lastAt;

    public static void Start(DispatcherQueue queue, Action<string> run)
    {
        var path = Environment.GetEnvironmentVariable("FINANCEAPP_MOTION_PROBE");
        if (string.IsNullOrWhiteSpace(path)) return;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        _watcher = new FileSystemWatcher(dir, Path.GetFileName(path)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
        void OnChange(object? s, FileSystemEventArgs e)
        {
            string cmd = "";
            for (var i = 0; i < 5; i++)
            {
                try { cmd = File.ReadAllText(path).Trim(); break; }
                catch (IOException) { Thread.Sleep(10); }
            }
            if (cmd.Length == 0) return;
            // FileSystemWatcher reports one write as several events.
            if (cmd == _last && DateTime.UtcNow - _lastAt < TimeSpan.FromMilliseconds(400)) return;
            _last = cmd; _lastAt = DateTime.UtcNow;
            queue.TryEnqueue(() => run(cmd));
        }
        _watcher.Changed += OnChange;
        _watcher.Created += OnChange;
        _watcher.EnableRaisingEvents = true;
    }
}
#endif
