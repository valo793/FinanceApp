using Microsoft.Extensions.Configuration;

namespace FinanceApp.Infrastructure.Configuration;

public static class FileSecretConfiguration
{
    public static void LoadFileSecret(this IConfiguration configuration, string key)
    {
        var filePath = configuration[$"{key}File"];
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        if (!Path.IsPathRooted(filePath))
        {
            throw new InvalidOperationException($"Secret file for '{key}' must use an absolute path.");
        }

        var value = File.ReadAllText(filePath).TrimEnd('\r', '\n');
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Secret file for '{key}' is empty.");
        }

        configuration[key] = value;
    }
}
