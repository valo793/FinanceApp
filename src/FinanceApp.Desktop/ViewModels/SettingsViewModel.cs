using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FinanceApp.Contracts.UserPreferences;
using FinanceApp.Contracts.Auth;
using FinanceApp.Desktop.Exceptions;
using FinanceApp.Desktop.Services;

namespace FinanceApp.Desktop.ViewModels;

public partial class SettingsViewModel(
    ApiClient apiClient,
    InfoBarService infoBarService,
    SessionStorage sessionStorage) : ObservableObject
{
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? errorMessage;

    [ObservableProperty] private string theme = "dark";
    [ObservableProperty] private string? accentColor;
    [ObservableProperty] private string density = "comfortable";
    [ObservableProperty] private bool showValuesOnStart = true;
    [ObservableProperty] private string defaultDashboardPeriod = "current_month";
    [ObservableProperty] private bool mfaEnabled;

    [ObservableProperty] private string windowMode = "windowed";

    public string MfaButtonText => MfaEnabled ? "Desativar 2FA" : "Ativar 2FA";

    /// <summary>
    /// False until the saved preferences arrive. Saving before that would overwrite them with this screen's defaults,
    /// so <see cref="SaveAsync"/> refuses.
    /// </summary>
    public bool PreferencesLoaded { get; private set; }

    partial void OnMfaEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(MfaButtonText));
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            var prefs = await apiClient.GetPreferencesAsync();
            if (prefs != null)
            {
                Theme = prefs.Theme;
                AccentColor = prefs.AccentColor;
                Density = prefs.Density;
                ShowValuesOnStart = prefs.ShowValuesOnStart;
                DefaultDashboardPeriod = prefs.DefaultDashboardPeriod;
            }
            PreferencesLoaded = true;
            
            WindowMode = await sessionStorage.LoadWindowStateAsync();

            MfaEnabled = apiClient.MfaEnabled;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Error($"Erro ao carregar preferências: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <returns>Whether the server saved the preferences.</returns>
    [RelayCommand]
    public async Task<bool> SaveAsync()
    {
        if (!PreferencesLoaded)
        {
            ErrorMessage = "Suas configurações não carregaram, então nada foi salvo. Abra esta tela de novo e tente outra vez.";
            infoBarService.Error(ErrorMessage);
            return false;
        }

        try
        {
            IsBusy = true;
            ErrorMessage = null;

            var request = new UpdatePreferenceRequest
            {
                Theme = Theme,
                AccentColor = AccentColor,
                Density = Density,
                ShowValuesOnStart = ShowValuesOnStart,
                DefaultDashboardPeriod = DefaultDashboardPeriod
            };

            await apiClient.UpdatePreferencesAsync(request);

            await sessionStorage.SaveWindowStateAsync(WindowMode);

            if (App.MainWindow is MainWindow mainWindow)
            {
                mainWindow.ApplyWindowMode(WindowMode);
            }

            infoBarService.Success("Configurações salvas com sucesso!");
            return true;
        }
        catch (ConcurrencyConflictException ex)
        {
            infoBarService.Warning(ex.Message);
            await LoadAsync();
            return false;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Error($"Erro ao salvar configurações: {ex.Message}");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task<MfaSetupResponse?> GetMfaSetupAsync()
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            return await apiClient.SetupMfaAsync();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Error($"Erro ao iniciar setup MFA: {ex.Message}");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <returns>The recovery codes to show, or null when MFA was not enabled.</returns>
    [RelayCommand]
    public async Task<IReadOnlyList<string>?> EnableMfaAsync(MfaEnableRequest request)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            var codes = await apiClient.EnableMfaAsync(request);
            MfaEnabled = true;
            infoBarService.Success("Autenticação de Dois Fatores (MFA) ativada com sucesso!");
            return codes;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Error($"Erro ao ativar MFA: {ex.Message}");
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task<bool> DisableMfaAsync(string code)
    {
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            var request = new MfaEnableRequest { SecretKey = string.Empty, Code = code };
            await apiClient.DisableMfaAsync(request);
            MfaEnabled = false;
            infoBarService.Success("Autenticação de Dois Fatores (MFA) desativada com sucesso.");
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            infoBarService.Error($"Erro ao desativar MFA: {ex.Message}");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
