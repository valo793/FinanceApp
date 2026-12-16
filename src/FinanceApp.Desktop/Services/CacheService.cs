using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Short-lived copies of API answers, so a page can show something while it loads. Each signed-in person has
/// a folder of their own (a hash of the token's user), the files are encrypted for the Windows user, and
/// signing out deletes them all. Without a signed-in person nothing is read or written.
/// No WinUI dependencies: the unit tests compile this file directly.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class CacheService
{
    private const string Purpose = "cache";
    private readonly string _root;
    private readonly Func<string?> _accessToken;

    public CacheService(string root, Func<string?> accessToken)
    {
        _root = root;
        _accessToken = accessToken;
        DeleteLegacyFiles();
    }

    public async Task<T?> GetAsync<T>(string key, TimeSpan maxAge, CancellationToken cancellationToken = default)
    {
        if (GetFilePath(key) is not { } filePath || !File.Exists(filePath))
        {
            return default;
        }

        try
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(filePath) > maxAge)
            {
                File.Delete(filePath);
                return default;
            }

            var json = LocalProtection.Unprotect(await File.ReadAllBytesAsync(filePath, cancellationToken), Purpose);
            return json is null ? default : JsonSerializer.Deserialize<T>(json);
        }
        catch
        {
            // If corruption occurs or access is locked, fail gracefully
            return default;
        }
    }

    public async Task SetAsync<T>(string key, T data, CancellationToken cancellationToken = default)
    {
        if (data is null || GetFilePath(key) is not { } filePath) return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            await File.WriteAllBytesAsync(filePath, LocalProtection.Protect(JsonSerializer.SerializeToUtf8Bytes(data), Purpose), cancellationToken);
        }
        catch
        {
            // Fail silently to keep application running offline if disk writes are locked
        }
    }

    public Task InvalidateAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            if (GetFilePath(key) is { } filePath && File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
        catch
        {
            // Fail silently
        }
        return Task.CompletedTask;
    }

    /// <summary>Deletes the copies of every person who used this device.</summary>
    public Task InvalidateAllAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
            // Fail silently
        }
        return Task.CompletedTask;
    }

    private string? GetFilePath(string key)
    {
        if (TokenSubject.FolderKey(_accessToken(), Purpose) is not { } person) return null;
        var safeKey = string.Join("_", key.Split(Path.GetInvalidFileNameChars()));
        return Path.Combine(_root, person, $"{safeKey}.bin");
    }

    /// <summary>Older versions kept plain JSON shared by everyone, straight in the cache folder.</summary>
    private void DeleteLegacyFiles()
    {
        try
        {
            if (!Directory.Exists(_root)) return;
            foreach (var file in Directory.GetFiles(_root, "*.json"))
            {
                File.Delete(file);
            }
        }
        catch
        {
            // Fail silently
        }
    }
}
