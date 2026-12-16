using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Who an access token belongs to, without validating it (the API does that).
/// No WinUI dependencies: the unit tests compile this file directly.
/// </summary>
public static class TokenSubject
{
    /// <summary>The "sub" claim of a JWT, or null when there is no readable token.</summary>
    public static string? Of(string? token)
    {
        var parts = token?.Split('.');
        if (parts is not { Length: 3 }) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var json = JsonDocument.Parse(Convert.FromBase64String(payload));
            return json.RootElement.TryGetProperty("sub", out var sub) ? sub.ToString() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>A folder name for the token's user that does not reveal the user id; null without a user.</summary>
    public static string? FolderKey(string? token, string purpose) =>
        Of(token) is { } subject
            ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"financeapp-{purpose}:{subject}")))[..24].ToLowerInvariant()
            : null;
}
