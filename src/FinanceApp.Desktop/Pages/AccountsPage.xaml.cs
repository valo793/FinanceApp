using FinanceApp.Contracts.Accounts;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace FinanceApp.Desktop.Pages;

public sealed partial class AccountsPage : Page
{
    private readonly HashSet<Guid> _pendingAccountToggles = [];

    public AccountsViewModel ViewModel { get; }

    public AccountsPage()
    {
        ViewModel = App.Host.Services.GetRequiredService<AccountsViewModel>();
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.LoadCommand.ExecuteAsync(null);
    }

    private async void AddAccount_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => await OpenCreateAsync();

    public async Task OpenCreateAsync()
    {
        var dialog = new AddAccountDialog();
        var result = await dialog.ShowSafelyAsync(this);
        if (result != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(dialog.AccountName))
        {
            return;
        }

        var request = new CreateAccountRequest
        {
            Name = dialog.AccountName,
            AccountType = dialog.AccountType,
            OpeningBalance = dialog.OpeningBalance,
            CurrencyCode = dialog.CurrencyCode,
            IncludeInNetWorth = dialog.IncludeInNetWorth,
            IsManual = true
        };

        await ViewModel.CreateAccountCommand.ExecuteAsync(request);
        App.Host.Services.GetRequiredService<InfoBarService>().Success("Conta criada com sucesso!");
    }

    private async void AccountActive_Toggled(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch toggle || toggle.Tag is not AccountDto dto)
        {
            return;
        }

        // A binding can raise Toggled while a recycled item is being initialized.
        // Only a focused control represents an explicit user interaction.
        if (!toggle.IsLoaded || toggle.FocusState == Microsoft.UI.Xaml.FocusState.Unfocused || dto.IsActive == toggle.IsOn)
        {
            return;
        }

        if (!_pendingAccountToggles.Add(dto.Id))
        {
            SetToggleWithoutNotification(toggle, dto.IsActive);
            return;
        }

        try
        {
            if (!toggle.IsOn)
            {
                var confirmDialog = new ContentDialog
                {
                    Title = "Desativar Conta",
                    Content = $"Tem certeza que deseja desativar a conta \"{dto.Name}\"? Ela deixará de constar no cálculo do seu saldo.",
                    PrimaryButtonText = "Desativar",
                    CloseButtonText = "Cancelar",
                    DefaultButton = ContentDialogButton.Close,
                    RequestedTheme = Microsoft.UI.Xaml.ElementTheme.Dark
                };

                if (await confirmDialog.ShowSafelyAsync(this) != ContentDialogResult.Primary)
                {
                    SetToggleWithoutNotification(toggle, dto.IsActive);
                    return;
                }
            }

            var request = new UpdateAccountRequest
            {
                Name = dto.Name,
                AccountType = dto.AccountType,
                CurrencyCode = dto.CurrencyCode,
                OpeningBalance = dto.OpeningBalance,
                IncludeInNetWorth = dto.IncludeInNetWorth,
                IsManual = dto.IsManual,
                IsActive = toggle.IsOn,
                LockVersion = dto.LockVersion
            };

            await ViewModel.UpdateAccountCommand.ExecuteAsync((dto.Id, request));
            App.Host.Services.GetRequiredService<InfoBarService>().Success(
                toggle.IsOn ? $"Conta \"{dto.Name}\" reativada!" : $"Conta \"{dto.Name}\" desativada!");
        }
        catch (Exception exception)
        {
            SetToggleWithoutNotification(toggle, dto.IsActive);
            App.Host.Services.GetRequiredService<InfoBarService>()
                .Error($"Não foi possível alterar a conta: {exception.Message}");
        }
        finally
        {
            _pendingAccountToggles.Remove(dto.Id);
        }
    }

    private void SetToggleWithoutNotification(ToggleSwitch toggle, bool isOn)
    {
        toggle.Toggled -= AccountActive_Toggled;
        toggle.IsOn = isOn;
        toggle.Toggled += AccountActive_Toggled;
    }
}
