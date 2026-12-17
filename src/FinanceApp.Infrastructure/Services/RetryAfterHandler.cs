using System.Net;
using Microsoft.Extensions.Logging;

namespace FinanceApp.Infrastructure.Services;

/// <summary>
/// Retries a request to a market source that is throttling or briefly down. It waits what the source asks for in
/// Retry-After, or 1, 2 and 4 seconds, and gives up when the source asks for longer than it is worth waiting.
/// </summary>
public sealed class RetryAfterHandler(ILogger<RetryAfterHandler> logger) : DelegatingHandler
{
    public const int MaxRetries = 3;
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    /// <summary>Replaced by tests, so that they do not sleep.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                response = await base.SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException exception) when (attempt < MaxRetries)
            {
                var backoff = Backoff(attempt);
                logger.LogWarning(exception, "{Host} did not answer {Path}; retrying in {Delay}", request.RequestUri?.Host, request.RequestUri?.AbsolutePath, backoff);
                await Delay(backoff, cancellationToken);
                continue;
            }

            if (!IsTransient(response.StatusCode) || attempt >= MaxRetries)
                return response;

            var wait = WaitFor(response, attempt);
            if (wait > MaxWait)
            {
                logger.LogWarning("{Host} answered {Status} for {Path} and asked to wait {Delay}; not retrying",
                    request.RequestUri?.Host, (int)response.StatusCode, request.RequestUri?.AbsolutePath, wait);
                return response;
            }

            logger.LogWarning("{Host} answered {Status} for {Path}; retrying in {Delay}",
                request.RequestUri?.Host, (int)response.StatusCode, request.RequestUri?.AbsolutePath, wait);
            response.Dispose();
            await Delay(wait, cancellationToken);
        }
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    private static TimeSpan WaitFor(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta)
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        if (retryAfter?.Date is { } date)
        {
            var until = date - DateTimeOffset.UtcNow;
            return until < TimeSpan.Zero ? TimeSpan.Zero : until;
        }
        return Backoff(attempt);
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(1 << attempt);
}

/// <summary>The quote source could not be reached, as opposed to answering that a ticker does not exist.</summary>
public sealed class MarketSourceUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
