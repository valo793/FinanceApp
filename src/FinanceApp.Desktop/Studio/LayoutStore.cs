using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.Studio.Model;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceApp.Desktop.Studio;

/// <summary>
/// Layouts on this device, one folder per person: %LOCALAPPDATA%\FinanceApp\studio\&lt;person&gt;\&lt;tab&gt;.json.
/// The person is a hash of the user id in the session token, so two people on one computer never see each other's
/// layouts and the folder name says nothing about who they are. Writes go to a temporary file first.
/// </summary>
internal static class LayoutStore
{
    private static string Folder()
    {
        var person = Person();
        return Path.Combine(AppData.Folder, "studio", person);
    }

    /// <summary>The "sub" claim of the access token, hashed; "local" when there is no readable token.</summary>
    private static string Person()
    {
        var token = App.Host.Services.GetService<ApiClient>()?.AccessToken;
        var subject = Subject(token);
        if (subject is null) return "local";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("financeapp-studio:" + subject)))[..24].ToLowerInvariant();
    }

    private static string? Subject(string? token)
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
        catch (Exception) { return null; }
    }

    private static string FileOf(string dashboard) => Path.Combine(Folder(), $"{string.Concat(dashboard.Where(char.IsLetterOrDigit))}.json");

    public static StudioDocument Load(string dashboard, out IReadOnlyList<string> notes)
    {
        notes = [];
        try
        {
            var file = FileOf(dashboard);
            if (!File.Exists(file)) return new StudioDocument(dashboard);
            var read = LayoutJson.Read(File.ReadAllText(file), dashboard);
            notes = read.Notes;
            if (read.Document is { } document) return document;
            File.Move(file, file + ".unreadable", overwrite: true);
        }
        catch (Exception) { }
        return new StudioDocument(dashboard);
    }

    public static bool Save(StudioDocument document)
    {
        try
        {
            var file = FileOf(document.Dashboard);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".tmp";
            File.WriteAllText(temp, LayoutJson.Write(document));
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch (Exception) { return false; }
    }
}
