#if DEBUG
using System.Net;
using System.Text;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Answers the API calls from JSON files, to validate layouts without a server. Off unless FINANCEAPP_FIXTURE names
/// a folder made by tools/desktop/make-fixture.py. The session and the cache then live in that folder too, so the
/// saved login of this device is never read or cleared. Writes succeed and change nothing.
/// </summary>
internal sealed class FixtureHandler(string folder) : HttpMessageHandler
{
    public static string? Folder { get; } =
        Environment.GetEnvironmentVariable("FINANCEAPP_FIXTURE") is { Length: > 0 } path ? Path.GetFullPath(path) : null;

    private static readonly int DelayMs =
        int.TryParse(Environment.GetEnvironmentVariable("FINANCEAPP_FIXTURE_DELAY"), out var delay) ? delay : 0;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath.Trim('/').Replace("api/v1/", "");
        if (DelayMs > 0 && path.StartsWith("analytics/", StringComparison.Ordinal))
            await Task.Delay(DelayMs, cancellationToken);
        if (request.Method != HttpMethod.Get && !path.StartsWith("auth/", StringComparison.Ordinal))
            return new HttpResponseMessage(HttpStatusCode.NoContent) { RequestMessage = request };

        var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        var names = new[] { query["investmentId"], query["isWatchlist"] == "true" ? "watchlist" : null, query["months"], query["page"] is "1" or null ? null : query["page"] }
            .OfType<string>().Select(x => $"{path}-{x}.json").Append($"{path}.json");
        var file = names.Select(x => Path.Combine(folder, x)).FirstOrDefault(File.Exists);
        return file is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request }
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(await File.ReadAllTextAsync(file, cancellationToken), Encoding.UTF8, "application/json")
            };
    }
}
#endif
