using System.Diagnostics;
using System.Text;
using System.Text.Json;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Infrastructure.FinanceSync;
using FinanceApp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Xunit;
using static FinanceApp.IntegrationTests.FinanceSyncImportTests;

namespace FinanceApp.IntegrationTests;

/// <summary>
/// FS-03 gate: the publisher turns committed revisions into latest.enc in a staging git repository (a local bare
/// repository here; no GitHub, no token). Keys are generated per test and never written to the repository.
/// </summary>
public sealed class FinanceSyncPublisherTests : IAsyncLifetime
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 22, 21, 0, 0, TimeSpan.Zero));
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"fs03-{Guid.NewGuid():N}");
    private readonly ListLogger _log = new();
    private TestDatabase _database = null!;
    private PublisherOptions _options = null!;
    private byte[] _key = null!;

    private string Bare => Path.Combine(_root, "staging.git");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        Git(_root, "init", "-q", "--bare", "-b", "main", Bare);
        _key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        await File.WriteAllTextAsync(Path.Combine(_root, "sync.key"), SyncEnvelope.ToBase64Url(_key));
        await File.WriteAllTextAsync(Path.Combine(_root, "pseudonym.key"), SyncPublisher.NewKey());
        _options = new PublisherOptions
        {
            Enabled = true, UserId = Owner, RepositoryUrl = Bare, WorkDirectory = Path.Combine(_root, "work"), Kid = "k-staging-1",
            KeyFile = Path.Combine(_root, "sync.key"), PseudonymKeyFile = Path.Combine(_root, "pseudonym.key"), Attempts = 3, RetryDelaySeconds = 1,
        };
        if (TestDatabase.ServerConnection is not null)
            _database = await SeededAsync();
    }

    public async Task DisposeAsync()
    {
        // FINANCESYNC_STAGING_OUT keeps the staging repository and the test key for the simulated phone
        // (tools/finance-sync/publisher/consume.py). Synthetic data and a throwaway key only.
        if (Environment.GetEnvironmentVariable("FINANCESYNC_STAGING_OUT") is { Length: > 0 } keep && Directory.Exists(Bare))
        {
            var target = Path.Combine(keep, Guid.NewGuid().ToString("N")[..8]);
            Git(_root, "clone", "-q", "--bare", Bare, Path.Combine(target, "staging.git"));
            File.Copy(Path.Combine(_root, "sync.key"), Path.Combine(target, "sync.key"));
        }
        if (_database is not null)
            await _database.DisposeAsync();
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    [PostgresFact]
    public async Task An_import_is_published_once_encrypted_and_the_phone_side_reads_the_contract_figures()
    {
        await ImportAsync("extrato-conta-2026-12");
        (await PublishAsync()).Should().Be(new PublishResult("published", 1, 1));

        var snapshot = OpenPublished();
        SnapshotRules.Errors(snapshot).Should().BeEmpty();
        snapshot.Revision.Should().Be(1);
        (snapshot.DataAsOf, snapshot.Period).Should().Be(("2026-12-22T21:00:00Z", new SnapshotPeriod("2026-12-01", "2026-12-31")));
        var kpis = Kpis(snapshot);
        kpis.Income.Should().Be(500000);
        kpis.Expenses.Should().Be(18170, "the refund reduces expenses; card bill, transfer and RDB are not expenses");
        kpis.Balances.Values.Should().BeEquivalentTo(new long[] { 241830, 120000, 0, 0 });
        snapshot.Transactions.Count(x => x.TransferId is not null).Should().Be(2, "the internal transfer is one row per leg");
        snapshot.Transactions.Select(x => x.Kind).Should().Contain(["refund", "card_payment", "investment_contribution", "investment_withdrawal"]);
        snapshot.Coverage.Complete.Should().BeFalse("a Nubank CSV has no balance to reconcile");
        snapshot.Positions.Should().BeEmpty();
        Commits().Should().Be(1);

        // Nothing new: no commit.
        (await PublishAsync()).Status.Should().Be("no_change");
        Commits().Should().Be(1);
        await using var check = _database.CreateContext();
        var state = await check.SyncStates.SingleAsync();
        (state.Revision, state.PublishedRevision).Should().Be((1, 1));
        (await check.SyncOutbox.AllAsync(x => x.PublishedAt != null)).Should().BeTrue();
    }

    [PostgresFact]
    public async Task Changes_inside_one_window_become_one_publication_of_the_latest_revision()
    {
        await ImportAsync("extrato-conta-2026-12");
        await PublishAsync();
        for (var i = 1; i <= 3; i++)
            await ExpenseAsync($"desktop {i}", i);
        (await PublishAsync()).Should().Be(new PublishResult("published", 4, 1));
        Commits().Should().Be(2);
        OpenPublished().Revision.Should().Be(4);
        Kpis(OpenPublished()).Expenses.Should().Be(18170 + 600);
    }

    [PostgresFact]
    public async Task A_refused_push_is_retried_and_a_revision_that_cannot_be_published_waits_for_the_next_run()
    {
        await ImportAsync("extrato-conta-2026-12");
        InstallHook();
        await File.WriteAllTextAsync(Path.Combine(Bare, "reject-once"), "");
        (await PublishAsync()).Should().Be(new PublishResult("published", 1, 2), "the second attempt fetches again and succeeds");

        await ExpenseAsync("desktop", 10);
        await File.WriteAllTextAsync(Path.Combine(Bare, "reject-always"), "");
        (await PublishAsync()).Should().Be(new PublishResult("failed", 2, 3));
        await using (var check = _database.CreateContext())
        {
            (await check.SyncStates.SingleAsync()).PublishedRevision.Should().Be(1);
            (await check.SyncOutbox.CountAsync(x => x.PublishedAt == null)).Should().Be(1);
        }
        OpenPublished().Revision.Should().Be(1);

        File.Delete(Path.Combine(Bare, "reject-always"));
        (await PublishAsync()).Should().Be(new PublishResult("published", 2, 1));
        Commits().Should().Be(2);
        _log.Messages.Should().Contain(x => x.Contains("refused on attempt 1"));
    }

    [PostgresFact]
    public async Task A_stop_between_push_and_bookkeeping_does_not_publish_the_same_revision_twice()
    {
        await ImportAsync("extrato-conta-2026-12");
        await PublishAsync();
        var bytes = PublishedBytes();
        await using (var db = _database.CreateContext())
            await db.Database.ExecuteSqlRawAsync("""UPDATE sync_state SET "PublishedRevision" = 0""");

        (await PublishAsync()).Status.Should().Be("already_published");
        PublishedBytes().Should().Equal(bytes, "a new nonce for the same revision would be refused by the phone");
        Commits().Should().Be(1);
    }

    [PostgresFact]
    public async Task A_newer_remote_file_is_never_overwritten_with_an_older_revision()
    {
        await ImportAsync("extrato-conta-2026-12");
        var other = Path.Combine(_root, "other");
        Git(_root, "clone", "-q", Bare, other);
        var ahead = SyncEnvelope.Seal("{}"u8.ToArray(), "k-staging-1", _key, 1, 99);
        await File.WriteAllBytesAsync(Path.Combine(other, "latest.enc"), ahead);
        Git(other, "add", "latest.enc");
        Git(other, "-c", "user.name=x", "-c", "user.email=x@localhost", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "ahead");
        Git(other, "push", "-q", "origin", "HEAD:refs/heads/main");

        (await PublishAsync()).Should().Be(new PublishResult("remote_ahead", 99, 1));
        PublishedBytes().Should().Equal(ahead);
        await using var check = _database.CreateContext();
        (await check.SyncStates.SingleAsync()).PublishedRevision.Should().Be(0);
    }

    [PostgresFact]
    public async Task Only_committed_revisions_are_published()
    {
        await ImportAsync("extrato-conta-2026-12");
        await using var writer = _database.CreateContext();
        await using var open = await writer.Database.BeginTransactionAsync();
        writer.Transactions.Add(new FinanceApp.Domain.Entities.Transaction(Owner, "expense", "nao confirmada ainda", "confirmed",
            new DateOnly(2026, 12, 20), null, 777m, "BRL", accountId: A));
        await writer.SaveChangesAsync();

        // The writer holds its revision row until it ends; the publisher waits for it to record its own result.
        var publishing = PublishAsync();
        await Task.Delay(TimeSpan.FromSeconds(1));
        await open.RollbackAsync();
        (await publishing).Should().Be(new PublishResult("published", 1, 1));
        Kpis(OpenPublished()).Expenses.Should().Be(18170);
        await using var check = _database.CreateContext();
        (await check.SyncStates.SingleAsync()).Revision.Should().Be(1);
    }

    [PostgresFact]
    public async Task Neither_the_repository_nor_the_logs_carry_plain_data()
    {
        await ImportAsync("extrato-conta-2026-12");
        await PublishAsync();
        await ExpenseAsync("FARMACIA SECRETA", 12.34m);
        await PublishAsync();

        var objects = Git(_root, "--git-dir", Bare, "cat-file", "--batch-all-objects", "--batch");
        var everything = objects + string.Join("\n", _log.Messages);
        // Quotes and spaces cannot occur in base64url, so these cannot match inside the ciphertext by chance.
        foreach (var needle in new[] { "PADARIA", "FARMACIA", "padaria", A.ToString(), B.ToString(), Owner.ToString(), "\"amount_minor\"", "\"income\"", "\"kind\"", "Compra no" })
            everything.Should().NotContain(needle);
        objects.Should().Contain("financeapp.sync-envelope");
        Git(_root, "--git-dir", Bare, "log", "--format=%s", "main").Should().Be("snapshot revision 2\nsnapshot revision 1\n");
    }

    [Fact]
    public void A_repository_url_with_credentials_is_refused() =>
        FluentActions.Invoking(() => new GitSyncTarget("https://user:token@github.example/owner/repo.git", "main", "latest.enc", _root))
            .Should().Throw<InvalidOperationException>();

    // ---- helpers -------------------------------------------------------------------------------------

    private async Task ImportAsync(string csv)
    {
        await using var db = _database.CreateContext();
        (await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch(csv, "nubank-conta-a"), "import", default)).Status.Should().Be("imported");
    }

    private async Task ExpenseAsync(string description, decimal amount)
    {
        await using var db = _database.CreateContext();
        await Transactions(db).CreateAsync(Owner, Expense(description, amount), default);
    }

    private static UpsertTransactionRequest Expense(string description, decimal amount) => new()
    {
        TransactionType = "expense", Description = description, Status = "confirmed", CompetenceDate = new DateOnly(2026, 12, 20),
        AmountActual = amount, AccountId = A, CurrencyCode = "BRL",
    };

    private async Task<PublishResult> PublishAsync()
    {
        await using var db = _database.CreateContext();
        return await new SyncPublisher(db, Clock, _options, _log, (_, _) => Task.CompletedTask).PublishAsync(default);
    }

    private byte[] PublishedBytes() => Encoding.UTF8.GetBytes(Git(_root, "--git-dir", Bare, "show", "main:latest.enc"));

    private MobileSnapshot OpenPublished() =>
        JsonSerializer.Deserialize<MobileSnapshot>(SyncEnvelope.Open(PublishedBytes(), new Dictionary<string, byte[]> { ["k-staging-1"] = _key }))!;

    private int Commits() => int.Parse(Git(_root, "--git-dir", Bare, "rev-list", "--count", "main").Trim());

    private void InstallHook()
    {
        var hook = Path.Combine(Bare, "hooks", "pre-receive");
        File.WriteAllText(hook, "#!/bin/sh\nif [ -f reject-once ]; then rm reject-once; exit 1; fi\nif [ -f reject-always ]; then exit 1; fi\nexit 0\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static (long Income, long Expenses, Dictionary<string, long> Balances) Kpis(MobileSnapshot s)
    {
        var balances = s.Accounts.ToDictionary(x => x.Id, x => x.OpeningBalanceMinor);
        long income = 0, expenses = 0;
        foreach (var t in s.Transactions)
        {
            balances[t.AccountId] += t.AmountMinor;
            if (string.CompareOrdinal(t.Date, s.Period.Start) < 0 || string.CompareOrdinal(t.Date, s.Period.End) > 0)
                continue;
            if (t.Kind is "income" or "investment_income")
                income += t.AmountMinor;
            else if (t.Kind is "expense" or "refund")
                expenses -= t.AmountMinor;
        }
        return (income, expenses, balances);
    }

    private static string Git(string cwd, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? output : throw new InvalidOperationException($"git {args[0]}: {error}");
    }

    private sealed class ListLogger : ILogger<SyncPublisher>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception) + exception);
    }
}
