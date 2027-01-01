using FinanceApp.Desktop.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;

namespace FinanceApp.Desktop;

public partial class App : Application
{
    private static readonly string StartupLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FinanceApp",
        "Logs",
        "desktop-startup.log");

    public static IHost Host { get; } = Microsoft.Extensions.Hosting.Host
        .CreateDefaultBuilder()
        .ConfigureServices((_, services) =>
        {
            services.AddSingleton(_ => new Services.SessionStorage(Services.AppData.Folder));
            services.AddSingleton<Services.ApiClient>();
            services.AddSingleton(sp => new Services.CacheService(
                Path.Combine(Services.AppData.Folder, "Cache"), () => sp.GetRequiredService<Services.ApiClient>().AccessToken));
            services.AddSingleton<Services.InfoBarService>();
            services.AddSingleton<Services.SessionScope>();
            services.AddSingleton<ViewModels.LoginViewModel>();
            // Signing out drops these (MainWindow.ShowSignedOut), so nothing of one person is shown to the next.
            services.AddPerSession<ViewModels.DashboardViewModel>();
            services.AddPerSession<ViewModels.TransactionsViewModel>();
            services.AddPerSession<ViewModels.AccountsViewModel>();
            services.AddPerSession<ViewModels.RecurringViewModel>();
            services.AddPerSession<ViewModels.InvestmentsViewModel>();
            services.AddPerSession<ViewModels.SettingsViewModel>();
        })
        .Build();

    public static Window? MainWindow { get; private set; }

    public App()
    {
        LogStartup("App constructor started.");
        UnhandledException += (_, eventArgs) =>
        {
            LogStartup($"Unhandled XAML exception:{Environment.NewLine}{eventArgs.Exception}");
            if (Services.ContentDialogExtensions.IsConcurrentDialogException(eventArgs.Exception))
            {
                eventArgs.Handled = true;
            }
        };

        try
        {
            InitializeComponent();
            LogStartup("App resources initialized.");
        }
        catch (Exception exception)
        {
            LogStartup($"App resource initialization failed:{Environment.NewLine}{exception}");
            throw;
        }
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            LogStartup("Host startup started.");
            await Host.StartAsync();
            LogStartup("Host started; creating main window.");
            MainWindow = new MainWindow();
            // Nothing is left to do once the window is gone, and tearing XAML down crashed the process: pages unloading and
            // animations still running call back into a window that no longer exists.
            MainWindow.Closed += (_, _) => Environment.Exit(0);
            LogStartup("Main window created; activating.");
            MainWindow.Activate();
            LogStartup("Main window activated.");
        }
        catch (Exception exception)
        {
            LogStartup($"Desktop launch failed:{Environment.NewLine}{exception}");
            throw;
        }
    }

    private static void LogStartup(string message)
    {
        try
        {
            var directory = Path.GetDirectoryName(StartupLogPath)!;
            Directory.CreateDirectory(directory);

            if (File.Exists(StartupLogPath) && new FileInfo(StartupLogPath).Length > 1_048_576)
            {
                File.Move(StartupLogPath, $"{StartupLogPath}.previous", true);
            }

            File.AppendAllText(StartupLogPath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch
        {
            // Startup diagnostics must never cause an application failure.
        }
    }
}
