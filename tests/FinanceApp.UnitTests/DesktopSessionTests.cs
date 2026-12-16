using System.Text;
using FinanceApp.Desktop.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>What the desktop keeps on disk and in memory between people (FI00 findings SEC-16, SEC-17).</summary>
/// <remarks>The desktop encrypts with Windows DPAPI, so the tests that write to disk run only on Windows.</remarks>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class DesktopSessionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "financeapp-session-tests-" + Guid.NewGuid().ToString("N"));

    [WindowsFact]
    public async Task The_kept_session_is_not_readable_on_disk()
    {
        var storage = new SessionStorage(_folder);
        var access = Token("ana");

        await storage.SaveAsync(access, "refresh-secret-123", 900);

        var onDisk = string.Concat(Directory.GetFiles(_folder).Select(File.ReadAllBytes).Select(Encoding.UTF8.GetString));
        onDisk.Should().NotContain("eyJ").And.NotContain("refresh-secret-123");
        (await storage.LoadAsync()).Should().Be(new SessionStorage.SessionData(access, "refresh-secret-123", 900));
    }

    [WindowsFact]
    public async Task A_plain_session_from_an_older_version_is_encrypted_on_first_read()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(Path.Combine(_folder, "session.json"), """{"AccessToken":"eyJold","RefreshToken":"old-refresh","ExpiresIn":900}""");

        var session = await new SessionStorage(_folder).LoadAsync();

        session!.RefreshToken.Should().Be("old-refresh");
        File.Exists(Path.Combine(_folder, "session.json")).Should().BeFalse();
        (await new SessionStorage(_folder).LoadAsync())!.RefreshToken.Should().Be("old-refresh");
    }

    [WindowsFact]
    public async Task Clearing_the_session_removes_it()
    {
        var storage = new SessionStorage(_folder);
        await storage.SaveAsync(Token("ana"), "refresh", 900);

        storage.Clear();

        (await storage.LoadAsync()).Should().BeNull();
    }

    [WindowsFact]
    public async Task One_person_never_reads_what_was_cached_for_another()
    {
        string? token = Token("ana");
        var cache = new CacheService(_folder, () => token);
        await cache.SetAsync("accounts_list", new[] { "Conta da Ana" });

        token = Token("bruno");
        (await cache.GetAsync<string[]>("accounts_list", TimeSpan.FromMinutes(5))).Should().BeNull();

        token = Token("ana");
        (await cache.GetAsync<string[]>("accounts_list", TimeSpan.FromMinutes(5))).Should().Equal("Conta da Ana");
    }

    [Fact]
    public async Task Nothing_is_cached_without_a_signed_in_person()
    {
        var cache = new CacheService(_folder, () => null);

        await cache.SetAsync("accounts_list", new[] { "Conta" });

        (await cache.GetAsync<string[]>("accounts_list", TimeSpan.FromMinutes(5))).Should().BeNull();
        (Directory.Exists(_folder) && Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).Any())
            .Should().BeFalse();
    }

    [WindowsFact]
    public async Task Cached_figures_are_not_readable_on_disk_and_signing_out_deletes_them()
    {
        var cache = new CacheService(_folder, () => Token("ana"));
        await cache.SetAsync("dashboard_overview", new { Balance = "R$ 12.345,67" });

        var files = Directory.GetFiles(_folder, "*", SearchOption.AllDirectories);
        files.Should().ContainSingle();
        Encoding.UTF8.GetString(File.ReadAllBytes(files[0])).Should().NotContain("12.345");

        await cache.InvalidateAllAsync();
        Directory.Exists(_folder).Should().BeFalse();
    }

    [Fact]
    public void The_shared_plain_cache_of_older_versions_is_deleted()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "accounts_list.json"), "[]");

        _ = new CacheService(_folder, () => null);

        File.Exists(Path.Combine(_folder, "accounts_list.json")).Should().BeFalse();
    }

    [Fact]
    public void After_signing_out_the_next_person_gets_new_view_models()
    {
        var services = new ServiceCollection();
        services.AddSingleton<SessionScope>();
        services.AddPerSession<Figures>();
        using var provider = services.BuildServiceProvider();

        var first = provider.GetRequiredService<Figures>();
        provider.GetRequiredService<Figures>().Should().BeSameAs(first, "one session shares its view models");
        first.Balance = 12_345m;

        provider.GetRequiredService<SessionScope>().Reset();

        provider.GetRequiredService<Figures>().Balance.Should().Be(0m);
    }

    public sealed class Figures
    {
        public decimal Balance { get; set; }
    }

    private static string Token(string subject)
    {
        static string Part(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{Part("""{"alg":"HS256"}""")}.{Part($$"""{"sub":"{{subject}}"}""")}.signature";
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }
}
