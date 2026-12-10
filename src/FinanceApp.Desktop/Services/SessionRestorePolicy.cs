using System.Net;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Decides whether a failed session restore must forget the stored "Confiar neste dispositivo" session.
/// Only a real rejection by the server (the refresh endpoint answers 401 for an invalid or expired token;
/// 400/403 are treated the same) invalidates it. Network errors, timeouts, refused connections (tunnel down)
/// and server errors (5xx) keep it, so the next launch can restore the session once the API is reachable.
/// No WinUI dependencies: the unit tests compile this file directly.
/// </summary>
public static class SessionRestorePolicy
{
    /// <param name="status">HTTP status of the refresh response, or null when no response arrived.</param>
    public static bool ShouldForgetSession(HttpStatusCode? status) =>
        status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest;
}
