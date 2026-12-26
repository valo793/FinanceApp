using System.Text.Json;
using FinanceApp.Application.Abstractions;
using FinanceApp.Contracts.FinanceSync;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace FinanceApp.UnitTests.FinanceSync;

public sealed class SyncImportWorkerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly StubImport _import = new();
    private readonly TestTime _clock = new();
    private readonly ServiceProvider _services;
    private readonly SyncImportOptions _options;
    private Guid User => _options.UserId;
    private Guid Account => Assert.Single(_options.AllowedAccountIds);

    public SyncImportWorkerTests()
    {
        _options = new()
        {
            Enabled = true, UserId = Guid.NewGuid(), AllowedAccountIds = [Guid.NewGuid()],
            GoldDirectory = Path.Combine(_root, "gold"), StateDirectory = Path.Combine(_root, "state"),
            MaxAttempts = 3, InitialBackoffSeconds = 2, MaxBackoffSeconds = 3
        };
        Directory.CreateDirectory(_options.GoldDirectory);
        _services = new ServiceCollection()
            .AddSingleton<IImportBatchService>(_import)
            .AddDbContext<FinanceDbContext>(options => options.UseInMemoryDatabase(_root))
            .BuildServiceProvider();
    }

    [Fact]
    public async Task Refuses_other_owner_and_non_allowlisted_account_before_any_service_call()
    {
        WriteGold('a', owner: Guid.NewGuid());
        WriteGold('b', account: Guid.NewGuid());
        await Cycle();
        Assert.Empty(_import.Calls);
        Assert.Equal("owner_mismatch", State('a').GetProperty("LastReason").GetString());
        Assert.Equal("account_not_allowed", State('b').GetProperty("LastReason").GetString());
    }

    [Fact]
    public async Task Orders_by_mtime_and_skips_reports_temporary_files_and_symlinks()
    {
        var newer = WriteGold('a');
        var older = WriteGold('b');
        File.SetLastWriteTimeUtc(newer, _clock.GetUtcNow().UtcDateTime);
        File.SetLastWriteTimeUtc(older, _clock.GetUtcNow().AddMinutes(-1).UtcDateTime);
        File.WriteAllText(Path.Combine(_options.GoldDirectory, Key('c') + ".report.json"), "{}");
        File.WriteAllText(Path.Combine(_options.GoldDirectory, Key('d') + ".tmp"), "{}");
        var link = Path.Combine(_options.GoldDirectory, Key('e') + ".json");
        try
        {
            File.CreateSymbolicLink(link, older);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException)
        {
            // Windows without Developer Mode or SeCreateSymbolicLinkPrivilege cannot create the fixture.
        }

        await Cycle();
        Assert.Equal(new[] { "b:status", "b:dry_run", "a:status", "a:dry_run" }, _import.Calls);
        Assert.Equal(2, Directory.GetFiles(StateDirectory).Length);
        Assert.True(File.Exists(newer));
        Assert.True(File.Exists(older));
        Assert.Equal("pending_review", State('a').GetProperty("Status").GetString());
        await Cycle();
        Assert.Equal(4, _import.Calls.Count);
    }

    [Fact]
    public async Task Rejects_a_file_over_the_read_limit()
    {
        using (var file = File.OpenWrite(WriteGold('a')))
            file.SetLength(16 * 1024 * 1024 + 1);

        await Cycle();
        Assert.Empty(_import.Calls);
        Assert.Equal("file_too_large", State('a').GetProperty("LastReason").GetString());
    }

    [Fact]
    public async Task Persists_backoff_and_stops_after_maximum_attempts_even_after_restart()
    {
        WriteGold('a');
        _import.Unavailable = true;
        await Cycle();
        Assert.Equal("retry", State('a').GetProperty("Status").GetString());
        Assert.Equal(_clock.GetUtcNow().AddSeconds(2), State('a').GetProperty("NextAttemptAt").GetDateTimeOffset());
        await Cycle();
        Assert.Single(_import.Calls);
        _clock.Advance(2);
        await Cycle();
        Assert.Equal(_clock.GetUtcNow().AddSeconds(3), State('a').GetProperty("NextAttemptAt").GetDateTimeOffset());
        _clock.Advance(3);
        await Cycle();
        Assert.Equal("failed", State('a').GetProperty("Status").GetString());
        Assert.Equal(3, State('a').GetProperty("Attempts").GetInt32());
        Assert.DoesNotContain("sensitive", File.ReadAllText(StatePath('a')));
        _clock.Advance(100);
        await Cycle();
        Assert.Equal(3, _import.Calls.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Records_import_or_recovers_a_commit_without_local_state(bool committedBeforeCycle)
    {
        WriteGold('a');
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var state = (SyncState)Activator.CreateInstance(typeof(SyncState), nonPublic: true)!;
        db.Entry(state).Property(x => x.UserId).CurrentValue = User;
        db.Entry(state).Property(x => x.Revision).CurrentValue = 7L;
        db.SyncStates.Add(state);
        await db.SaveChangesAsync();

        _import.Committed = committedBeforeCycle;
        _import.Plan = "validated";
        await Cycle();
        Assert.Equal(committedBeforeCycle ? new[] { "a:status" } : new[] { "a:status", "a:dry_run", "a:import" }, _import.Calls);
        Assert.Equal(committedBeforeCycle ? "replayed" : "imported", State('a').GetProperty("Status").GetString());
        Assert.Equal(7L, State('a').GetProperty("Revision").GetInt64());
        await Cycle();
        Assert.Equal(committedBeforeCycle ? 1 : 3, _import.Calls.Count);
    }

    private async Task Cycle()
    {
        using var worker = new SyncImportWorker(_services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(_options), NullLogger<SyncImportWorker>.Instance, _clock);
        await worker.RunCycleAsync(default);
    }

    private string WriteGold(char key, Guid? owner = null, Guid? account = null)
    {
        var path = Path.Combine(_options.GoldDirectory, Key(key) + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(new ImportBatchDocument
        {
            IdempotencyKey = Key(key), OwnerUserId = owner ?? User, AccountId = account ?? Account
        }));
        return path;
    }

    private static string Key(char value) => new(value, 64);
    private string StateDirectory => Path.Combine(_options.StateDirectory, User.ToString("N"));
    private string StatePath(char key) => Path.Combine(StateDirectory, Key(key) + ".json");

    private JsonElement State(char key)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(StatePath(key)));
        return document.RootElement.Clone();
    }

    public void Dispose()
    {
        _services.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private sealed class TestTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(int seconds) => _now = _now.AddSeconds(seconds);
    }

    private sealed class StubImport : IImportBatchService
    {
        public List<string> Calls { get; } = [];
        public bool Unavailable { get; set; }
        public bool Committed { get; set; }
        public string Plan { get; set; } = "pending_review";

        public Task<ImportResultDto> StatusAsync(Guid userId, string key, CancellationToken ct)
        {
            Calls.Add(key[0] + ":status");
            if (Unavailable)
                throw new InvalidOperationException("sensitive details", new TimeoutException());
            if (!Committed)
                throw new KeyNotFoundException();
            return Task.FromResult(new ImportResultDto { Status = "imported", Replayed = true });
        }

        public Task<ImportResultDto> SubmitAsync(Guid userId, ImportBatchDocument batch, string mode, CancellationToken ct)
        {
            Calls.Add(batch.IdempotencyKey![0] + ":" + mode);
            Assert.True(mode == "dry_run" || Plan == "validated");
            Committed = mode == "import";
            return Task.FromResult(new ImportResultDto { Status = Committed ? "imported" : Plan });
        }
    }
}
