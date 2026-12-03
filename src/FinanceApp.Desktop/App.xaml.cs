using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;

namespace FinanceApp.Desktop;

public partial class App : Application
{
    public static IHost Host { get; } = Microsoft.Extensions.Hosting.Host
        .CreateDefaultBuilder()
        .ConfigureServices((_, services) =>
        {
            services.AddSingleton<Services.ApiClient>();
            services.AddSingleton<Services.CacheService>();
            services.AddSingleton<Services.InfoBarService>();
            services.AddSingleton<ViewModels.LoginViewModel>();
            services.AddSingleton<ViewModels.DashboardViewModel>();
            services.AddSingleton<ViewModels.TransactionsViewModel>();
            services.AddSingleton<ViewModels.AccountsViewModel>();
            services.AddSingleton<ViewModels.RecurringViewModel>();
            services.AddSingleton<ViewModels.InvestmentsViewModel>();
            services.AddSingleton<ViewModels.SettingsViewModel>();
        })
        .Build();

    public static Window? MainWindow { get; private set; }

    public App()
    {
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        await Host.StartAsync();
        MainWindow = new MainWindow();
        MainWindow.Activate();
    }
}
