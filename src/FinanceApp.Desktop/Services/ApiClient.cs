using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Contracts.Analytics;
using FinanceApp.Contracts.Auth;
using FinanceApp.Contracts.Categories;
using FinanceApp.Contracts.Common;
using FinanceApp.Contracts.Dashboards;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Contracts.Wallets;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Contracts.Investments;
using FinanceApp.Contracts.UserPreferences;
using FinanceApp.Desktop.Exceptions;
using Microsoft.Extensions.Configuration;
using System.Text.Json.Serialization;

namespace FinanceApp.Desktop.Services;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class ApiClient
{
    private const string DefaultStagingBaseUrl = "http://127.0.0.1:5000/";

    private readonly HttpClient _httpClient;

    private readonly SessionStorage _sessionStorage;
    private string? _refreshToken;

    /// <summary>"Confiar neste dispositivo": only then is the session kept on disk for the next start.</summary>
    private bool _keepSession;

    /// <summary>One refresh at a time: the server rotates refresh tokens, so a second refresh with the old one would fail.</summary>
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    /// <summary>Raised when the server no longer accepts the session; the window goes back to the login.</summary>
    public event Action? SessionExpired;

    public string? AccessToken { get; private set; }
    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(AccessToken);
    public bool MfaEnabled { get; private set; }

    public ApiClient(IConfiguration configuration, SessionStorage sessionStorage)
    {
        _sessionStorage = sessionStorage;
        var configuredBaseUrl = configuration["Api:BaseUrl"];
        if (string.IsNullOrWhiteSpace(configuredBaseUrl))
        {
            configuredBaseUrl = DefaultStagingBaseUrl;
        }

        if (!Uri.TryCreate(configuredBaseUrl, UriKind.Absolute, out var baseUri))
        {
            throw new InvalidOperationException("Api:BaseUrl must be configured as an absolute URI.");
        }

        if (baseUri.Scheme != Uri.UriSchemeHttps && !baseUri.IsLoopback)
        {
            throw new InvalidOperationException("Api:BaseUrl must use HTTPS unless it targets loopback.");
        }

#if DEBUG
        if (FixtureHandler.Folder is { } fixture)
        {
            _httpClient = new HttpClient(new FixtureHandler(fixture)) { BaseAddress = baseUri };
            return;
        }
#endif
        _httpClient = new HttpClient { BaseAddress = baseUri };
    }

    /// <summary>For tests: every request goes to <paramref name="handler"/> instead of the network.</summary>
    internal ApiClient(Uri baseUri, HttpMessageHandler handler, SessionStorage sessionStorage)
    {
        _sessionStorage = sessionStorage;
        _httpClient = new HttpClient(handler) { BaseAddress = baseUri };
    }

    // ── Freshness ────────────────────────────────────────────────
    /// <summary>When an answer was asked for.</summary>
    public readonly record struct Stamp(int Changes, long At);

    private static readonly long FreshFor = (long)TimeSpan.FromMinutes(1).TotalMilliseconds;
    private int _changes;

    public Stamp Now => new(_changes, Environment.TickCount64);

    /// <summary>
    /// An answer can be shown again without asking while nothing was saved since, in any screen, and it is less than
    /// a minute old (prices and imports change on the server too).
    /// </summary>
    public bool IsFresh(Stamp? asked) =>
        asked is { } stamp && stamp.Changes == _changes && Environment.TickCount64 - stamp.At < FreshFor;

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await _httpClient.SendAsync(request, cancellationToken);
        }
        finally
        {
            // Also when it failed: the server may have saved before the answer was lost.
            if (request.Method != HttpMethod.Get) Interlocked.Increment(ref _changes);
        }
    }

    // ── Session Restore ──────────────────────────────────────────
    /// <summary>
    /// Attempts to restore a previously saved session (auto-login).
    /// Returns true if session was restored and refresh succeeded.
    /// </summary>
    public async Task<bool> TryRestoreSessionAsync(CancellationToken cancellationToken = default)
    {
        var session = await _sessionStorage.LoadAsync();
        if (session is null)
            return false;

        try
        {
            _refreshToken = session.RefreshToken;
            var response = await _httpClient.PostAsJsonAsync("api/v1/auth/refresh",
                new { RefreshToken = session.RefreshToken }, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                // Forget the stored session only when the server rejected it; 5xx keeps it for the next launch.
                if (SessionRestorePolicy.ShouldForgetSession(response.StatusCode))
                    _sessionStorage.Clear();
                return false;
            }

            var content = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken);
            if (content is null)
            {
                return false;
            }

            // Only a session the person chose to keep is on disk.
            _keepSession = true;
            await ApplyAndKeepAsync(content);
            return true;
        }
        catch
        {
            // Network error, timeout or refused connection (e.g. the staging tunnel is down): keep the session.
            return false;
        }
    }

    // ── Auth ─────────────────────────────────────────────────────
    public async Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.PostAsJsonAsync("api/v1/auth/login", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken, signingIn: true);
        var content = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken);

        _keepSession = request.TrustDevice;
        // With MFA the answer is only a challenge for login/mfa: nothing to use or keep yet.
        if (content is not null && !content.RequiresMfa)
        {
            await ApplyAndKeepAsync(content);
        }

        return content;
    }

    public async Task<LoginResponse?> RegisterAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.PostAsJsonAsync("api/v1/auth/register", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken, signingIn: true);
        var content = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken);

        _keepSession = request.TrustDevice;
        if (content is not null)
        {
            await ApplyAndKeepAsync(content);
        }

        return content;
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _httpClient.PostAsync("api/v1/auth/logout", null, cancellationToken);
        }
        catch { /* best-effort */ }
        finally
        {
            ForgetSession();
        }
    }

    private void ForgetSession()
    {
        AccessToken = null;
        _refreshToken = null;
        _keepSession = false;
        _httpClient.DefaultRequestHeaders.Authorization = null;
        _sessionStorage.Clear();
    }

    // ── Dashboard ────────────────────────────────────────────────
    public async Task<DashboardOverviewDto?> GetDashboardOverviewAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, "api/v1/dashboards/overview"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<DashboardOverviewDto>(cancellationToken: cancellationToken);
    }

    /// <summary>The figures of a period, by the server's rules: income and expenses confirmed in it (FI16).</summary>
    public async Task<DashboardOverviewDto?> GetDashboardOverviewAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var url = $"api/v1/dashboards/overview?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}";
        var response = await SendWithRefreshAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<DashboardOverviewDto>(cancellationToken: cancellationToken);
    }

    // ── Accounts ─────────────────────────────────────────────────
    public async Task<IReadOnlyCollection<AccountDto>> GetAccountsAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, "api/v1/accounts"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyCollection<AccountDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<AccountDto?> CreateAccountAsync(CreateAccountRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "api/v1/accounts");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<AccountDto>(cancellationToken: cancellationToken);
    }

    public async Task<AccountDto?> UpdateAccountAsync(Guid id, UpdateAccountRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Put, $"api/v1/accounts/{id}");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<AccountDto>(cancellationToken: cancellationToken);
    }

    /// <summary>Refused by the server while the account has entries, recurrences or assets: it can be deactivated instead.</summary>
    public async Task DeleteAccountAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() => new HttpRequestMessage(HttpMethod.Delete, $"api/v1/accounts/{id}"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    // ── Transactions ─────────────────────────────────────────────
    /// <summary>Every transaction of the user: the API answers 100 at a time, so all pages are read (FI16, finding F8).</summary>
    public async Task<IReadOnlyCollection<TransactionDto>> GetTransactionsAsync(string? typeFilter = null, CancellationToken cancellationToken = default)
    {
        var items = await GetAllTransactionsAsync(cancellationToken);
        if (!string.IsNullOrEmpty(typeFilter))
            return items.Where(x => x.TransactionType == typeFilter).ToArray();
        return items;
    }

    /// <summary>Every transaction of one asset. The API has no such filter, so all pages are read.</summary>
    public async Task<IReadOnlyList<TransactionDto>> GetInvestmentTransactionsAsync(Guid investmentId, CancellationToken cancellationToken = default) =>
        (await GetAllTransactionsAsync(cancellationToken)).Where(x => x.InvestmentId == investmentId).ToList();

    /// <summary>The API's largest page.</summary>
    public const int TransactionPageSize = 100;

    private async Task<List<TransactionDto>> GetAllTransactionsAsync(CancellationToken cancellationToken)
    {
        var found = new List<TransactionDto>();
        var seen = new HashSet<Guid>();
        for (var page = 1; ; page++)
        {
            var url = $"api/v1/transactions?page={page}&pageSize={TransactionPageSize}";
            var response = await SendWithRefreshAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);
            await EnsureSuccessAsync(response, cancellationToken);
            var result = await response.Content.ReadFromJsonAsync<PagedResult<TransactionDto>>(cancellationToken: cancellationToken);
            if (result is null) return found;
            // A row added while the pages are read moves the others down one place: keep each once.
            found.AddRange(result.Items.Where(x => seen.Add(x.Id)));
            if (result.Items.Count == 0 || page * TransactionPageSize >= result.TotalCount) return found;
        }
    }

    public async Task<TransactionDto?> CreateTransactionAsync(UpsertTransactionRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "api/v1/transactions");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<TransactionDto>(cancellationToken: cancellationToken);
    }

    public async Task<TransactionDto?> UpdateTransactionAsync(Guid id, UpsertTransactionRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Put, $"api/v1/transactions/{id}") { Content = JsonContent.Create(request) }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<TransactionDto>(cancellationToken: cancellationToken);
    }

    public async Task DeleteTransactionAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Delete, $"api/v1/transactions/{id}"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    // ── Categories ───────────────────────────────────────────────
    public async Task<IReadOnlyCollection<CategoryDto>> GetExpenseCategoriesAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, "api/v1/categories/expense"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyCollection<CategoryDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<IReadOnlyCollection<CategoryDto>> GetIncomeCategoriesAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, "api/v1/categories/income"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyCollection<CategoryDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<CategoryDto?> CreateExpenseCategoryAsync(CreateCategoryRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "api/v1/categories/expense");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CategoryDto>(cancellationToken: cancellationToken);
    }

    public async Task<CategoryDto?> CreateIncomeCategoryAsync(CreateCategoryRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "api/v1/categories/income");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CategoryDto>(cancellationToken: cancellationToken);
    }

    public Task<CategoryDto?> UpdateExpenseCategoryAsync(Guid id, UpdateCategoryRequest request, CancellationToken cancellationToken = default) =>
        UpdateCategoryAsync($"api/v1/categories/expense/{id}", request, cancellationToken);

    public Task<CategoryDto?> UpdateIncomeCategoryAsync(Guid id, UpdateCategoryRequest request, CancellationToken cancellationToken = default) =>
        UpdateCategoryAsync($"api/v1/categories/income/{id}", request, cancellationToken);

    private async Task<CategoryDto?> UpdateCategoryAsync(string url, UpdateCategoryRequest request, CancellationToken cancellationToken)
    {
        var response = await SendWithRefreshAsync(() => new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(request) }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CategoryDto>(cancellationToken: cancellationToken);
    }

    public async Task DeleteExpenseCategoryAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Delete, $"api/v1/categories/expense/{id}"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task DeleteIncomeCategoryAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Delete, $"api/v1/categories/income/{id}"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    // ── Wallets ──────────────────────────────────────────────────
    public async Task<IReadOnlyCollection<WalletDto>> GetWalletsAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, "api/v1/wallets"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyCollection<WalletDto>>(cancellationToken: cancellationToken) ?? [];
    }

    // ── Recurring Transactions ─────────────────────────────────────
    public async Task<IReadOnlyCollection<RecurringDto>> GetRecurringTransactionsAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, "api/v1/recurring"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyCollection<RecurringDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<RecurringDto?> CreateRecurringTransactionAsync(CreateRecurringRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "api/v1/recurring");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<RecurringDto>(cancellationToken: cancellationToken);
    }

    public async Task<RecurringDto?> UpdateRecurringTransactionAsync(Guid id, UpdateRecurringRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Put, $"api/v1/recurring/{id}") { Content = JsonContent.Create(request) }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<RecurringDto>(cancellationToken: cancellationToken);
    }

    /// <summary>
    /// The dates the running recurrences will create entries on, by the server's schedule (FI16, finding F11).
    /// Null when the API is older and lacks the route: the caller works them out itself.
    /// </summary>
    public async Task<IReadOnlyList<RecurringOccurrenceDto>?> GetRecurringOccurrencesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var url = $"api/v1/recurring/occurrences?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}";
        var response = await SendWithRefreshAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) return null;
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyList<RecurringOccurrenceDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task PauseRecurringTransactionAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, $"api/v1/recurring/{id}/pause"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task ResumeRecurringTransactionAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, $"api/v1/recurring/{id}/resume"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    // ── Investments ──────────────────────────────────────────────
    public async Task<IReadOnlyCollection<InvestmentDto>> GetInvestmentsAsync(Guid? walletId = null, bool? isWatchlist = null, CancellationToken cancellationToken = default)
    {
        var queryParams = new List<string>();
        if (walletId.HasValue)
            queryParams.Add($"walletId={walletId.Value}");
        if (isWatchlist.HasValue)
            queryParams.Add($"isWatchlist={isWatchlist.Value.ToString().ToLower()}");

        var url = "api/v1/investments";
        if (queryParams.Count > 0)
            url += "?" + string.Join("&", queryParams);

        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyCollection<InvestmentDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<PortfolioSummaryDto?> GetInvestmentSummaryAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, "api/v1/investments/summary"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<PortfolioSummaryDto>(cancellationToken: cancellationToken);
    }

    public async Task<IReadOnlyCollection<InvestmentHistoryPointDto>> GetInvestmentHistoryAsync(string? category = null, Guid? investmentId = null, CancellationToken cancellationToken = default)
    {
        var queryParams = new List<string>();
        if (!string.IsNullOrWhiteSpace(category))
            queryParams.Add($"category={Uri.EscapeDataString(category)}");
        if (investmentId.HasValue)
            queryParams.Add($"investmentId={investmentId.Value}");

        var url = "api/v1/investments/history";
        if (queryParams.Count > 0)
            url += "?" + string.Join("&", queryParams);

        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyCollection<InvestmentHistoryPointDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<IReadOnlyCollection<CandlestickPointDto>> GetInvestmentCandlesticksAsync(Guid id, DateOnly? from = null, DateOnly? to = null, CancellationToken cancellationToken = default)
    {
        var url = $"api/v1/investments/{id}/candlesticks";
        var queryParams = new List<string>();
        if (from.HasValue) queryParams.Add($"from={from.Value:yyyy-MM-dd}");
        if (to.HasValue) queryParams.Add($"to={to.Value:yyyy-MM-dd}");
        if (queryParams.Count > 0) url += "?" + string.Join("&", queryParams);

        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyCollection<CandlestickPointDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<IReadOnlyCollection<CandlestickPointDto>> GetBenchmarkCandlesticksAsync(string ticker, DateOnly? from = null, DateOnly? to = null, CancellationToken cancellationToken = default)
    {
        var url = $"api/v1/investments/benchmark/{Uri.EscapeDataString(ticker)}";
        var queryParams = new List<string>();
        if (from.HasValue) queryParams.Add($"from={from.Value:yyyy-MM-dd}");
        if (to.HasValue) queryParams.Add($"to={to.Value:yyyy-MM-dd}");
        if (queryParams.Count > 0) url += "?" + string.Join("&", queryParams);

        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyCollection<CandlestickPointDto>>(cancellationToken: cancellationToken) ?? [];
    }

    public async Task<InvestmentDto?> CreateInvestmentAsync(CreateInvestmentRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "api/v1/investments");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<InvestmentDto>(cancellationToken: cancellationToken);
    }

    public async Task<InvestmentDto?> UpdateInvestmentAsync(Guid id, UpdateInvestmentRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Put, $"api/v1/investments/{id}");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<InvestmentDto>(cancellationToken: cancellationToken);
    }

    public async Task DeleteInvestmentAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Delete, $"api/v1/investments/{id}"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<InvestmentDto?> TogglePinInvestmentAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Put, $"api/v1/investments/{id}/pin"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<InvestmentDto>(cancellationToken: cancellationToken);
    }

    public async Task<TickerValidationResultDto?> ValidateTickerAsync(string ticker, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, $"api/v1/investments/validate?ticker={Uri.EscapeDataString(ticker)}"), cancellationToken);
        // 404 is "no such ticker"; any other failure means the check could not be made, which the dialog says apart.
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<TickerValidationResultDto>(cancellationToken: cancellationToken);
    }

    public async Task SyncInvestmentsAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Post, "api/v1/investments/sync"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    /// <summary>
    /// Time-weighted net return of the whole portfolio (a fraction: 0.0062 = 0.62%) over the last calendar months,
    /// the current one included; 0 months means the whole history. Null when nothing was invested in the period.
    /// </summary>
    public async Task<double?> GetPortfolioReturnAsync(int months, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, $"api/v1/analytics/performance?months={months}"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var performance = await response.Content.ReadFromJsonAsync<PortfolioPerformanceDto>(cancellationToken: cancellationToken);
        return performance?.Period.Return;
    }

    // ── Analytics ────────────────────────────────────────────────
    public Task<AnalyticsOverviewDto> GetAnalyticsOverviewAsync(int months, CancellationToken cancellationToken = default) =>
        GetAnalyticsAsync<AnalyticsOverviewDto>($"overview?months={months}", cancellationToken);

    public Task<PortfolioPerformanceDto> GetPerformanceAsync(PortfolioQuery query, CancellationToken cancellationToken = default) =>
        GetAnalyticsAsync<PortfolioPerformanceDto>($"performance?{query}", cancellationToken);

    public Task<PortfolioComparisonDto> GetComparisonAsync(PortfolioQuery query, CancellationToken cancellationToken = default) =>
        GetAnalyticsAsync<PortfolioComparisonDto>($"comparison?{query}", cancellationToken);

    public Task<WatchlistAnalyticsDto> GetWatchlistAnalyticsAsync(int months, CancellationToken cancellationToken = default) =>
        GetAnalyticsAsync<WatchlistAnalyticsDto>($"watchlist?months={months}", cancellationToken);

    public Task<GoalProjectionDto> GetGoalProjectionAsync(CancellationToken cancellationToken = default) =>
        GetAnalyticsAsync<GoalProjectionDto>("projections", cancellationToken);

    public async Task SaveProjectionSettingsAsync(ProjectionSettingsDto settings, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() => new HttpRequestMessage(HttpMethod.Put, "api/v1/analytics/projection-settings")
        {
            Content = JsonContent.Create(settings)
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    private async Task<T> GetAnalyticsAsync<T>(string path, CancellationToken cancellationToken)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, $"api/v1/analytics/{path}"), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new ApiProblemException(response.StatusCode, "O servidor ainda não tem as análises. Atualize a API para usar esta tela.");
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
            ?? throw new ApiProblemException(response.StatusCode, "A API respondeu sem dados.");
    }

    // ── User Preferences ──────────────────────────────────────────
    public async Task<UserPreferenceDto?> GetPreferencesAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, "api/v1/preferences"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<UserPreferenceDto>(cancellationToken: cancellationToken);
    }

    public async Task<UserPreferenceDto?> UpdatePreferencesAsync(UpdatePreferenceRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Put, "api/v1/preferences");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<UserPreferenceDto>(cancellationToken: cancellationToken);
    }

    // ── MFA Security ──────────────────────────────────────────────
    public async Task<MfaSetupResponse?> SetupMfaAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
            new HttpRequestMessage(HttpMethod.Get, "api/v1/auth/mfa/setup"), cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<MfaSetupResponse>(cancellationToken: cancellationToken);
    }

    /// <returns>The recovery codes, which the server shows only this once.</returns>
    public async Task<IReadOnlyList<string>> EnableMfaAsync(MfaEnableRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/mfa/enable");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        MfaEnabled = true;
        var answer = await response.Content.ReadFromJsonAsync<MfaEnableResponse>(cancellationToken: cancellationToken);
        return answer?.BackupCodes ?? [];
    }

    public async Task DisableMfaAsync(MfaEnableRequest request, CancellationToken cancellationToken = default)
    {
        var response = await SendWithRefreshAsync(() =>
        {
            var msg = new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/mfa/disable");
            msg.Content = JsonContent.Create(request);
            return msg;
        }, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        MfaEnabled = false;
    }

    public async Task<LoginResponse?> LoginMfaAsync(MfaVerifyRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.PostAsJsonAsync("api/v1/auth/login/mfa", request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var content = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken);

        if (content is not null)
        {
            await ApplyAndKeepAsync(content);
        }

        return content;
    }

    // ── Private helpers ──────────────────────────────────────────

    /// <summary>
    /// Throws <see cref="ApiProblemException"/> with the server's own message (in Portuguese) when the call failed,
    /// instead of HttpClient's English "Response status code does not indicate success".
    /// </summary>
    /// <param name="signingIn">Login and registration, where 401 and 409 mean wrong credentials and a taken e-mail.</param>
    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken, bool signingIn = false)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        ApiProblemDetails? problem = null;
        try
        {
            problem = await response.Content.ReadFromJsonAsync<ApiProblemDetails>(cancellationToken: cancellationToken);
        }
        catch
        {
            // Fall back to a status-specific message when the response is not problem+json.
        }

        var message = problem?.Detail ?? problem?.Title ?? response.StatusCode switch
        {
            HttpStatusCode.Conflict when signingIn => "Este e-mail já está cadastrado.",
            HttpStatusCode.Unauthorized when signingIn => "Credenciais inválidas.",
            HttpStatusCode.Conflict => "Os dados foram alterados por outra operação. Recarregue e tente de novo.",
            HttpStatusCode.Unauthorized => "Sua sessão expirou. Entre de novo.",
            HttpStatusCode.Forbidden => "Acesso negado.",
            HttpStatusCode.BadRequest => "Os dados informados são inválidos.",
            HttpStatusCode.NotFound => "Registro não encontrado. Ele pode ter sido excluído.",
            HttpStatusCode.TooManyRequests => "Muitas tentativas em pouco tempo. Aguarde um minuto e tente de novo.",
            _ => $"A API retornou o status {(int)response.StatusCode} ({response.StatusCode})."
        };

        throw new ApiProblemException(response.StatusCode, message);
    }

    private sealed class ApiProblemDetails
    {
        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("detail")]
        public string? Detail { get; init; }
    }

    private async Task ApplyAndKeepAsync(LoginResponse response)
    {
        ApplyTokens(response);
        if (_keepSession && !string.IsNullOrWhiteSpace(response.RefreshToken))
            await _sessionStorage.SaveAsync(response.AccessToken, response.RefreshToken, response.ExpiresIn);
        else
            _sessionStorage.Clear();
    }

    private void ApplyTokens(LoginResponse response)
    {
        Interlocked.Increment(ref _changes); // what one person saw is never fresh for the next
        AccessToken = response.AccessToken;
        _refreshToken = response.RefreshToken;
        MfaEnabled = response.User?.MfaEnabled ?? false;
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
    }

    /// <summary>
    /// Sends a request. If the server responds with 401 and we have a refresh token,
    /// automatically refreshes and retries the request once.
    /// Handles 409 Conflict status code by throwing a ConcurrencyConflictException.
    /// </summary>
    private async Task<HttpResponseMessage> SendWithRefreshAsync(Func<HttpRequestMessage> requestFactory, CancellationToken cancellationToken)
    {
        var sentWith = AccessToken;
        var request = requestFactory();
        var response = await SendAsync(request, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            await ThrowConflictAsync(request.Method, response, cancellationToken);
        }

        if (response.StatusCode != HttpStatusCode.Unauthorized || string.IsNullOrWhiteSpace(_refreshToken))
            return response;

        if (!await RefreshAsync(sentWith, cancellationToken))
            return response; // the original 401

        // Retry original request with new token
        var retry = requestFactory();
        var retryResponse = await SendAsync(retry, cancellationToken);
        if (retryResponse.StatusCode == HttpStatusCode.Conflict)
        {
            await ThrowConflictAsync(retry.Method, retryResponse, cancellationToken);
        }
        return retryResponse;
    }

    /// <summary>
    /// A 409 on an edit or delete is a concurrent change; on a create it means the record already exists or is
    /// refused, and saying "modificado por outro usuário" there was wrong. The server's own message is used when given.
    /// </summary>
    private static async Task ThrowConflictAsync(HttpMethod method, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string? message = null;
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ApiProblemDetails>(cancellationToken: cancellationToken);
            message = problem?.Detail ?? problem?.Title;
        }
        catch
        {
            // Not problem+json: use the default text below.
        }

        if (method == HttpMethod.Post)
            throw new ApiProblemException(HttpStatusCode.Conflict, message ?? "Já existe um registro com esses dados.");
        throw message is null ? new ConcurrencyConflictException() : new ConcurrencyConflictException(message);
    }

    /// <summary>
    /// Gets a new access token after a 401. Calls that failed at the same time wait for the first refresh and reuse
    /// its token. When the server refuses the session, it is forgotten and <see cref="SessionExpired"/> is raised.
    /// </summary>
    private async Task<bool> RefreshAsync(string? rejectedToken, CancellationToken cancellationToken)
    {
        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            if (AccessToken is not null && AccessToken != rejectedToken)
                return true; // another call already refreshed
            if (string.IsNullOrWhiteSpace(_refreshToken))
                return false;

            HttpResponseMessage refreshResponse;
            try
            {
                refreshResponse = await _httpClient.PostAsJsonAsync("api/v1/auth/refresh",
                    new { RefreshToken = _refreshToken }, cancellationToken);
            }
            catch (HttpRequestException)
            {
                return false; // the API is unreachable: keep the session for when it is back
            }

            var tokens = refreshResponse.IsSuccessStatusCode
                ? await refreshResponse.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
                : null;
            if (tokens is null)
            {
                if (SessionRestorePolicy.ShouldForgetSession(refreshResponse.StatusCode))
                {
                    ForgetSession();
                    SessionExpired?.Invoke();
                }
                return false;
            }

            await ApplyAndKeepAsync(tokens);
            return true;
        }
        finally
        {
            _refreshGate.Release();
        }
    }
}
