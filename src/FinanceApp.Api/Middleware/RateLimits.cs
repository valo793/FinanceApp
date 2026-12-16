using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FinanceApp.Api.Middleware;

/// <summary>
/// Request limits for the routes worth abusing: sign-in (guessing passwords and codes, creating accounts) and
/// the ones that call market data providers. The numbers come from RateLimits:AuthPerMinute and
/// RateLimits:ExternalPerMinute.
/// </summary>
public static class RateLimits
{
    public const string Auth = "auth";
    public const string External = "external";

    public static IServiceCollection AddFinanceRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        var authPerMinute = configuration.GetValue("RateLimits:AuthPerMinute", 10);
        var externalPerMinute = configuration.GetValue("RateLimits:ExternalPerMinute", 30);

        return services.AddRateLimiter(options =>
        {
            // Per client address: these routes are called before anyone is signed in.
            options.AddPolicy(Auth, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => Window(authPerMinute)));
            // Per person, then per address.
            options.AddPolicy(External, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirstValue("sub") ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => Window(externalPerMinute)));
            options.OnRejected = async (rejected, cancellationToken) =>
            {
                var response = rejected.HttpContext.Response;
                response.StatusCode = StatusCodes.Status429TooManyRequests;
                response.Headers.RetryAfter = "60";
                await response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Muitas tentativas em pouco tempo. Aguarde um minuto e tente de novo."
                }, cancellationToken);
            };
        });
    }

    private static FixedWindowRateLimiterOptions Window(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0
    };
}
