using System.IO;
using System.Text.Json;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Keeps the session (tokens) of a person who chose "Confiar neste dispositivo", encrypted for the Windows user,
/// so they stay signed in across restarts. Without that choice nothing is written and the next start asks to sign in.
/// No WinUI dependencies: the unit tests compile this file directly.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class SessionStorage(string folder)
{
    /// <summary>The app's folder on this device (other per-user files live under it).</summary>
    public string Folder => folder;

    private const string Purpose = "session";

    private string FilePath => Path.Combine(folder, "session.dat");

    /// <summary>Plain JSON written by versions before the encryption.</summary>
    private string LegacyPath => Path.Combine(folder, "session.json");

    public record SessionData(string AccessToken, string RefreshToken, int ExpiresIn);

    public async Task SaveAsync(string accessToken, string refreshToken, int expiresIn)
    {
        Directory.CreateDirectory(folder);
        var json = JsonSerializer.SerializeToUtf8Bytes(new SessionData(accessToken, refreshToken, expiresIn));
        await File.WriteAllBytesAsync(FilePath, LocalProtection.Protect(json, Purpose));
        DeleteQuietly(LegacyPath);
    }

    public async Task<SessionData?> LoadAsync()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = LocalProtection.Unprotect(await File.ReadAllBytesAsync(FilePath), Purpose);
                return json is null ? null : JsonSerializer.Deserialize<SessionData>(json);
            }

            // A session kept in plain text by an older version is encrypted once and the plain file removed.
            if (File.Exists(LegacyPath)
                && JsonSerializer.Deserialize<SessionData>(await File.ReadAllTextAsync(LegacyPath)) is { RefreshToken.Length: > 0 } legacy)
            {
                await SaveAsync(legacy.AccessToken, legacy.RefreshToken, legacy.ExpiresIn);
                return legacy;
            }
        }
        catch (Exception)
        {
        }
        return null;
    }

    public void Clear()
    {
        DeleteQuietly(FilePath);
        DeleteQuietly(LegacyPath);
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string WindowStatePath => Path.Combine(folder, "windowstate.txt");

    public async Task SaveWindowStateAsync(string mode)
    {
        try
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(WindowStatePath, mode);
        }
        catch { }
    }

    public async Task<string> LoadWindowStateAsync()
    {
        try
        {
            if (File.Exists(WindowStatePath))
            {
                var text = (await File.ReadAllTextAsync(WindowStatePath)).Trim();
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
        }
        catch { }
        return "windowed"; // default
    }
}
