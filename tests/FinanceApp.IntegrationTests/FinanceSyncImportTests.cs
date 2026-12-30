using System.Text.Json;
using System.Text.Json.Nodes;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Contracts.FinanceSync;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.FinanceSync;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace FinanceApp.IntegrationTests;

/// <summary>
/// FS-02 gate on PostgreSQL: every contract import case (fixtures/cases/import-cases.json) through the real service,
/// plus isolation, rollback, replay, dry run, correction/deletion and the outbox revision.
/// </summary>
public sealed class FinanceSyncImportTests
{
    internal static readonly Guid Owner = Guid.Parse("00000000-0000-4000-8000-0000000000a1");
    private static readonly Guid Intruder = Guid.Parse("00000000-0000-4000-8000-0000000000b2");
    internal static readonly Guid A = Guid.Parse("11111111-1111-4111-8111-111111111111");
    internal static readonly Guid B = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid C = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid D = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid IntruderAccount = Guid.Parse("55555555-5555-4555-8555-555555555555");

    public static TheoryData<string> Cases() => [.. CaseList().Select(x => x["id"]!.GetValue<string>())];

    [PostgresTheory]
    [MemberData(nameof(Cases))]
    public async Task Contract_case_gives_the_expected_steps_and_totals(string id)
    {
        var testCase = CaseList().Single(x => x["id"]!.GetValue<string>() == id);
        await using var database = await SeededAsync();
        var files = new HashSet<string>();
        var steps = new List<object>();
        foreach (var step in testCase["steps"]!.AsArray())
        {
            var batch = StepBatch(step!);
            if (batch is null)
            {
                steps.Add(new { status = "quarantined", inserted = 0, skipped = 0, linked = 0 }); // FS-01 stops it (tested there)
                continue;
            }
            var duplicateFile = step!["csv"] is not null && !files.Add(batch.Source!.FileSha256!);
            await using var db = database.CreateContext();
            var result = await new ImportBatchService(db).SubmitAsync(Owner, batch, "import", default);
            if (duplicateFile)
            {
                // Bronze stops a known file (FS-01); even if it reached the server it would only be a replay.
                result.Replayed.Should().BeTrue();
                steps.Add(new { status = "duplicate_file", inserted = 0, skipped = 0, linked = 0 });
                continue;
            }
            steps.Add(new { status = result.Status, inserted = result.Inserted, skipped = result.Skipped, linked = result.Linked });
        }

        JsonSerializer.SerializeToNode(steps)!.ToJsonString().Should().Be(testCase["expect"]!["steps"]!.ToJsonString());
        var totals = await TotalsAsync(database);
        foreach (var (field, expected) in testCase["expect"]!["totals"]!.AsObject())
        {
            if (field == "balance_delta_minor")
                foreach (var account in new[] { A, B, C, D })
                    totals.Balances[account].Should().Be(expected![account.ToString()]?.GetValue<long>() ?? 0, $"{id} balance of {account}");
            else
                totals.Flows[field].Should().Be(expected!.GetValue<long>(), $"{id} {field}");
        }
    }

    [PostgresFact]
    public async Task Imported_kinds_keep_desktop_flows_free_of_refunds_transfers_and_card_payments()
    {
        await using var database = await SeededAsync();
        await using (var db = database.CreateContext())
            await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("extrato-conta-2026-12", "nubank-conta-a"), "import", default);

        await using var check = database.CreateContext();
        var byType = await check.Transactions.GroupBy(x => x.TransactionType).Select(g => new { g.Key, Total = g.Sum(x => x.AmountActual) }).ToDictionaryAsync(x => x.Key, x => x.Total);
        byType["income"].Should().Be(5000m, "the refund and the RDB redemption are not income");
        byType["expense"].Should().Be(45.90m + 45.90m + 150m + 89.90m, "bill payment, transfer and RDB are not expenses");
        byType["transfer"].Should().Be(1200m);
        byType["adjustment"].Should().Be(150m - 800m - 500m + 100m);
        (await check.Transactions.AllAsync(x => x.OriginType == "import" && x.Status == "confirmed")).Should().BeTrue();
    }

    [PostgresFact]
    public async Task A_card_invoice_is_imported_without_review_and_its_purchases_are_expenses()
    {
        await using var database = await SeededAsync();
        var batch = CsvBatch("fatura-sintetica", "nubank-cartao-sintetico");
        await using (var db = database.CreateContext())
        {
            // The same PDF read by adapter 1.0.0, whose purchases had no rule, is already stored and held.
            var older = WithJson(batch, json =>
            {
                json["source"]!["adapter_version"] = "1.0.0";
                json["idempotency_key"] = BatchRules.IdempotencyKey(batch.Source!.FileSha256!, batch.Source.Adapter!, "1.0.0", D);
                foreach (var entry in json["entries"]!.AsArray().Where(x => x!["kind"]!.GetValue<string>() == "expense"))
                    entry!["classification"] = new JsonObject { ["method"] = "default", ["rule_id"] = null };
                json["proposed_status"] = "needs_review";
                json["review_reasons"] = new JsonArray("unclassified_entry");
            });
            (await new ImportBatchService(db).SubmitAsync(Owner, older, "import", default)).Status.Should().Be("pending_review");
        }

        await using (var db = database.CreateContext())
        {
            var result = await new ImportBatchService(db).SubmitAsync(Owner, batch, "import", default);
            result.Status.Should().Be("imported", string.Join(",", result.Reasons));
            result.Inserted.Should().Be(batch.Entries!.Count);
        }

        await using var check = database.CreateContext();
        var purchases = batch.Entries!.Where(x => x.Kind == "expense").Sum(x => -x.AmountMinor!.Value) / 100m;
        (await check.Transactions.Where(x => x.TransactionType == "expense").SumAsync(x => x.AmountActual)).Should().Be(purchases);
        (await check.Transactions.AnyAsync(x => x.TransactionType == "income")).Should().BeFalse("a payment or refund is not income");
        (await TotalsAsync(database)).Balances[D].Should().Be(batch.Entries!.Sum(x => x.AmountMinor!.Value));
    }

    [PostgresFact]
    public async Task Another_user_can_neither_import_for_the_owner_nor_read_the_owners_batches()
    {
        await using var database = await SeededAsync();
        var batch = CsvBatch("extrato-conta-2026-12", "nubank-conta-a");
        await using (var db = database.CreateContext())
        {
            var asIntruder = () => new ImportBatchService(db).SubmitAsync(Intruder, batch, "import", default);
            await asIntruder.Should().ThrowAsync<UnauthorizedAccessException>("the batch names another owner");
        }

        await using (var db = database.CreateContext())
        {
            // Owner field rewritten to the intruder, account still the owner's.
            var forged = WithJson(batch, json => json["owner_user_id"] = Intruder.ToString());
            var action = () => new ImportBatchService(db).SubmitAsync(Intruder, forged, "import", default);
            await action.Should().ThrowAsync<UnauthorizedAccessException>("the account belongs to someone else");
        }

        await using (var db = database.CreateContext())
            (await new ImportBatchService(db).SubmitAsync(Owner, batch, "import", default)).Status.Should().Be("imported");

        await using (var db = database.CreateContext())
        {
            var peek = () => new ImportBatchService(db).StatusAsync(Intruder, batch.IdempotencyKey!, default);
            await peek.Should().ThrowAsync<KeyNotFoundException>();
            var replay = () => new ImportBatchService(db).SubmitAsync(Intruder, batch, "replay", default);
            await replay.Should().ThrowAsync<UnauthorizedAccessException>();
        }

        await using (var db = database.CreateContext())
        {
            // The intruder's own batch may not move money into the owner's account.
            var own = Retarget(batch, Intruder, IntruderAccount, counterparty: B);
            var result = await new ImportBatchService(db).SubmitAsync(Intruder, own, "import", default);
            result.Status.Should().Be("rejected");
            result.Reasons.Should().Contain(x => x.Contains("is not an account of the owner"));
        }

        await using var check = database.CreateContext();
        (await check.Transactions.CountAsync(x => x.UserId == Intruder)).Should().Be(0);
        (await check.Accounts.SingleAsync(x => x.Id == B)).CurrentBalanceCached.Should().Be(1200m);
    }

    [PostgresFact]
    public async Task A_failure_in_the_middle_of_an_import_leaves_nothing_behind()
    {
        await using var database = await SeededAsync();
        var revisionBefore = await RevisionAsync(database);
        await using (var db = Failing(database, failOnSave: 2))
        {
            var action = () => new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("extrato-conta-2026-12", "nubank-conta-a"), "import", default);
            await action.Should().ThrowAsync<TimeoutException>();
        }

        await using (var check = database.CreateContext())
        {
            (await check.Transactions.CountAsync()).Should().Be(0);
            (await check.ImportBatches.CountAsync()).Should().Be(0);
            (await check.ImportEntries.CountAsync()).Should().Be(0);
            (await check.SyncOutbox.CountAsync()).Should().Be(0);
            (await check.AuditLogs.CountAsync(x => x.ActionCode == "sync.import")).Should().Be(0, "the audit entry rolls back with the batch");
            (await RevisionAsync(database)).Should().Be(revisionBefore, "a rolled-back import leaves no revision");
        }

        // The result was unknown to the caller: sending again imports exactly once.
        await using (var db = database.CreateContext())
            (await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("extrato-conta-2026-12", "nubank-conta-a"), "import", default)).Inserted.Should().Be(10);
        await using (var db = database.CreateContext())
        {
            var again = await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("extrato-conta-2026-12", "nubank-conta-a"), "import", default);
            again.Replayed.Should().BeTrue();
            again.Inserted.Should().Be(10);
            // The batch carries its audit entry from the same transaction, without the controller; a replay adds none.
            var audit = await db.AuditLogs.Where(x => x.ActionCode == "sync.import").ToListAsync();
            audit.Select(x => (x.ResourceId, x.Result)).Should().Equal((again.BatchId, "imported"));
        }
        (await TotalsAsync(database)).Balances[A].Should().Be(241830);
    }

    [PostgresFact]
    public async Task Dry_run_plans_without_writing_and_status_reads_the_stored_result()
    {
        await using var database = await SeededAsync();
        var batch = CsvBatch("extrato-conta-2026-12", "nubank-conta-a");
        await using (var db = database.CreateContext())
        {
            var dry = await new ImportBatchService(db).SubmitAsync(Owner, batch, "dry_run", default);
            (dry.Status, dry.Inserted, dry.Replayed).Should().Be(("validated", 10, false));
        }
        await using (var db = database.CreateContext())
        {
            (await db.Transactions.CountAsync()).Should().Be(0);
            (await db.SyncStates.CountAsync()).Should().Be(0, "a dry run is not a change");
            var unknown = () => new ImportBatchService(db).SubmitAsync(Owner, batch, "replay", default);
            await unknown.Should().ThrowAsync<KeyNotFoundException>("replay only answers a stored batch");
        }

        await using (var db = database.CreateContext())
            await new ImportBatchService(db).SubmitAsync(Owner, batch, "import", default);
        await using (var db = database.CreateContext())
        {
            var status = await new ImportBatchService(db).StatusAsync(Owner, batch.IdempotencyKey!, default);
            (status.Status, status.Inserted, status.Replayed).Should().Be(("imported", 10, true));
            var replay = await new ImportBatchService(db).SubmitAsync(Owner, batch, "replay", default);
            replay.BatchId.Should().Be(status.BatchId!.Value);
            var dryAfter = await new ImportBatchService(db).SubmitAsync(Owner, batch, "dry_run", default);
            dryAfter.Replayed.Should().BeTrue();
        }
    }

    [PostgresFact]
    public async Task A_tampered_batch_is_rejected_and_nothing_is_stored()
    {
        await using var database = await SeededAsync();
        var tampered = WithJson(CsvBatch("extrato-conta-2026-12", "nubank-conta-a"), json => json["entries"]![0]!["amount_minor"] = 600000);
        await using (var db = database.CreateContext())
        {
            var result = await new ImportBatchService(db).SubmitAsync(Owner, tampered, "import", default);
            result.Status.Should().Be("rejected");
            result.Reasons.Should().Contain(x => x.EndsWith(": fingerprint"));
        }
        await using var check = database.CreateContext();
        (await check.ImportBatches.CountAsync()).Should().Be(0);
        (await check.Transactions.CountAsync()).Should().Be(0);
        (await check.AuditLogs.Where(x => x.ActionCode == "sync.import").Select(x => x.Result).ToListAsync()).Should().Equal("rejected");
        (await check.SyncStates.CountAsync()).Should().Be(0, "an audit entry is not a change to publish");
    }

    [PostgresFact]
    public async Task Desktop_correction_and_deletion_survive_a_reimport_and_each_change_advances_the_revision()
    {
        await using var database = await SeededAsync();
        await using (var db = database.CreateContext())
            await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("extrato-conta-2026-12", "nubank-conta-a"), "import", default);
        (await RevisionAsync(database)).Should().Be(1, "one import is one revision, however many saves it took");

        Guid boleto, rdb;
        await using (var db = database.CreateContext())
        {
            boleto = await IdOfAsync(db, "Pagamento de boleto efetuado - CONCESSIONARIA EXEMPLO, CONTA 12/2026");
            rdb = await IdOfAsync(db, "Aplicação RDB");
            await Transactions(db).DeleteAsync(Owner, boleto, default);
        }
        (await RevisionAsync(database)).Should().Be(2);

        await using (var db = database.CreateContext())
        {
            var stored = await db.Transactions.AsNoTracking().SingleAsync(x => x.Id == rdb);
            await Transactions(db).UpdateAsync(Owner, rdb, new UpsertTransactionRequest
            {
                TransactionType = "adjustment", Description = "Aplicação RDB (corrigida)", Status = "confirmed",
                CompetenceDate = stored.CompetenceDate, AmountActual = -450m, AccountId = A, CurrencyCode = "BRL", LockVersion = stored.LockVersion,
            }, default);
        }
        (await RevisionAsync(database)).Should().Be(3);

        // The overlapping statement repeats the deleted boleto and the corrected RDB: both stay as the user left them.
        await using (var db = database.CreateContext())
        {
            var result = await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("sobreposto-2026-12-15_2027-01-05", "nubank-conta-a"), "import", default);
            (result.Inserted, result.Skipped).Should().Be((3, 3));
        }
        await using (var check = database.CreateContext())
        {
            (await check.Transactions.SingleAsync(x => x.Id == boleto)).IsDeleted.Should().BeTrue();
            (await check.Transactions.SingleAsync(x => x.Id == rdb)).AmountActual.Should().Be(-450m);
            (await check.Accounts.SingleAsync(x => x.Id == A)).CurrentBalanceCached.Should().Be(2418.30m + 89.90m + 50m + 2905m);
        }
        (await RevisionAsync(database)).Should().Be(4);
        var outbox = await OutboxAsync(database);
        outbox.Select(x => x.Revision).Should().Equal(1, 2, 3, 4);
        outbox.Should().OnlyContain(x => x.UserId == Owner && x.PublishedAt == null);
    }

    [PostgresFact]
    public async Task An_invoice_claims_the_purchases_already_typed_and_categorises_the_others()
    {
        await using var database = await SeededAsync();
        Guid market, taxes;
        await using (var db = database.CreateContext())
        {
            var categories = new[] { new ExpenseCategory(Owner, "Mercado"), new ExpenseCategory(Owner, "Impostos") };
            db.ExpenseCategories.AddRange(categories);
            await db.SaveChangesAsync();
            (market, taxes) = (categories[0].Id, categories[1].Id);
        }
        async Task<Guid> TypeAsync(string text, DateOnly date, decimal amount, Guid? category)
        {
            await using var db = database.CreateContext();
            return (await Transactions(db).CreateAsync(Owner, new UpsertTransactionRequest
            {
                TransactionType = "expense", Description = text, Status = "confirmed", CompetenceDate = date, AmountActual = amount,
                AccountId = D, ExpenseCategoryId = category, CurrencyCode = "BRL",
            }, default)).Id;
        }

        // The card's invoice (fatura-sintetica): the purchase under another name, the IOF one cent off, one of two equal
        // installments, a purchase dated the day before, and one that is not on the invoice.
        var renamed = await TypeAsync("Feira", new(2026, 12, 4), 189.90m, market);
        var tax = await TypeAsync("IOF de \"Assinatura Teste\"", new(2026, 12, 11), 1.93m, taxes);
        var installment = await TypeAsync("Loja Modelo", new(2027, 1, 2), 250m, null);
        var early = await TypeAsync("Restaurante Imaginario", new(2026, 12, 19), 132.75m, null);
        var other = await TypeAsync("Fora da fatura", new(2026, 12, 20), 10m, null);
        await TypeAsync("Farmacia-0012", new(2026, 11, 1), 5m, market);
        await TypeAsync("Farmacia Outra", new(2026, 11, 2), 5m, market);

        var invoice = CsvBatch("fatura-sintetica", "nubank-cartao-sintetico");
        await using (var db = database.CreateContext())
        {
            var result = await new ImportBatchService(db).SubmitAsync(Owner, invoice, "import", default);
            result.Status.Should().Be("imported");
            (result.Inserted, result.Linked).Should().Be((invoice.Entries!.Count - 4, 4));
        }
        await using (var check = database.CreateContext())
        {
            var expenses = await check.Transactions.AsNoTracking()
                .Where(x => x.AccountId == D && x.TransactionType == "expense" && x.CompetenceDate >= new DateOnly(2026, 12, 1)).ToListAsync();
            expenses.Should().HaveCount(invoice.Entries!.Count(x => x.Kind == "expense") + 1);
            expenses.Sum(x => x.EffectiveAmount).Should().Be(invoice.Entries!.Where(x => x.Kind == "expense").Sum(x => -x.AmountMinor!.Value) / 100m + 10m);
            expenses.Should().Contain(x => x.Id == renamed && x.Description == "Feira" && x.ExpenseCategoryId == market);
            expenses.Should().Contain(x => x.Id == tax && x.AmountActual == 1.92m && x.ExpenseCategoryId == taxes);
            expenses.Select(x => x.Id).Should().Contain([installment, early, other]);
            expenses.Single(x => x.Description == "Farmacia Ficticia").ExpenseCategoryId.Should().Be(market);
            expenses.Single(x => x.Description == "Assinatura Teste").ExpenseCategoryId.Should().BeNull();
            var card = await check.Accounts.SingleAsync(x => x.Id == D);
            card.CurrentBalanceCached.Should().Be(invoice.Entries!.Sum(x => x.AmountMinor!.Value) / 100m - 20m);
        }

        // The same invoice again changes nothing.
        await using (var db = database.CreateContext())
            (await new ImportBatchService(db).SubmitAsync(Owner, invoice, "import", default)).Status.Should().Be("imported");
        await using (var check = database.CreateContext())
            (await check.ImportEntries.CountAsync(x => x.AccountId == D)).Should().Be(invoice.Entries!.Count);
    }

    [PostgresFact]
    public async Task A_paid_invoice_leaves_the_card_at_once_and_the_next_invoice_claims_the_payment()
    {
        await using var database = await SeededAsync();
        async Task<ImportResultDto> Import(ImportBatchDocument batch)
        {
            await using var db = database.CreateContext();
            var result = await new ImportBatchService(db).SubmitAsync(Owner, batch, "import", default);
            result.Status.Should().Be("imported");
            return result;
        }
        async Task<(decimal Account, decimal Card, int Transfers)> State()
        {
            await using var db = database.CreateContext();
            var balances = await db.Accounts.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.CurrentBalanceCached);
            return (balances[A], balances[D], await db.Transactions.CountAsync(x => x.TransactionType == "transfer" && x.DestinationAccountId == D));
        }

        // The statement pays 800 on 12/12. Without any invoice, nothing says that the app follows this card.
        await Import(CsvBatch("extrato-conta-2026-12", "nubank-conta-a"));
        var before = await State();
        (before.Card, before.Transfers).Should().Be((0m, 0));

        // The invoice up to 06/12 arrives: the payment is newer than it, so the card is already paid. The account does not change.
        await Import(CardInvoice('1', ("2026-12-04", "expense", -80000, "Mercado Exemplo"), ("2026-12-06", "expense", -4550, "Farmacia Ficticia")));
        (await State()).Should().Be((before.Account, -45.50m, 1));

        // The next invoice shows the payment one day later: it claims it, and only the purchase is new.
        var next = CardInvoice('2', ("2026-12-13", "card_payment", 80000, "Pagamento em 13 DEZ"), ("2026-12-14", "expense", -5000, "Loja Exemplo"));
        var result = await Import(next);
        (result.Inserted, result.Linked).Should().Be((1, 1));
        (await State()).Should().Be((before.Account, -95.50m, 1));
        await Import(next);
        (await State()).Should().Be((before.Account, -95.50m, 1));
    }

    [PostgresTheory]
    [InlineData(80000, 0)]
    [InlineData(70000, -100)]
    public async Task An_invoice_that_covers_the_payment_day_decides(long paidOnCard, int card)
    {
        await using var database = await SeededAsync();
        await using var db = database.CreateContext();
        // Paid on this card: both sides are already there. Another amount: the account paid something else.
        await new ImportBatchService(db).SubmitAsync(Owner,
            CardInvoice('1', ("2026-12-04", "expense", -80000, "Mercado Exemplo"), ("2026-12-13", "card_payment", paidOnCard, "Pagamento em 13 DEZ")), "import", default);
        await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("extrato-conta-2026-12", "nubank-conta-a"), "import", default);
        await using var check = database.CreateContext();
        (await check.Accounts.SingleAsync(x => x.Id == D)).CurrentBalanceCached.Should().Be(card);
        (await check.Transactions.CountAsync(x => x.TransactionType == "transfer" && x.DestinationAccountId == D)).Should().Be(0);
    }

    /// <summary>A card invoice with these lines, in date order, made from the synthetic one.</summary>
    private static ImportBatchDocument CardInvoice(char file, params (string Date, string Kind, long Amount, string Text)[] lines) =>
        Retarget(WithJson(CsvBatch("fatura-sintetica", "nubank-cartao-sintetico"), json =>
        {
            var template = json["entries"]![0]!;
            var sha = new string(file, 64);
            var sum = lines.Sum(x => x.Amount);
            json["source"]!["file_sha256"] = sha;
            json["statement"]!["period_start"] = lines[0].Date;
            json["statement"]!["period_end"] = lines[^1].Date;
            json["statement"]!["opening_balance_minor"] = 0;
            json["statement"]!["closing_balance_minor"] = sum;
            foreach (var (key, value) in new[] { ("sum_minor", sum), ("computed_closing_minor", sum), ("expected_closing_minor", sum), ("difference_minor", 0L) })
                json["reconciliation"]![key] = value;
            json["quality"]!["rows_read"] = lines.Length;
            json["quality"]!["rows_accepted"] = lines.Length;
            json["entries"] = new JsonArray([.. lines.Select((line, i) =>
            {
                var e = template.DeepClone();
                (e["posted_date"], e["kind"], e["amount_minor"], e["description_raw"]) = (line.Date, line.Kind, line.Amount, line.Text);
                e["description_normalized"] = BatchRules.Normalize(line.Text);
                e["provenance"]!["file_sha256"] = sha;
                e["provenance"]!["row_number"] = i + 1;
                return e;
            })]);
        }), Owner, D, A);

    [PostgresFact]
    public async Task Concurrent_writes_get_consecutive_revisions_and_a_failed_write_gets_none()
    {
        await using var database = await SeededAsync();
        var writes = Enumerable.Range(1, 8).Select(async i =>
        {
            await using var db = database.CreateContext();
            await Transactions(db).CreateAsync(Owner, new UpsertTransactionRequest
            {
                TransactionType = "expense", Description = $"compra {i}", Status = "confirmed", CompetenceDate = new DateOnly(2026, 12, 1),
                AmountActual = i, AccountId = A, CurrencyCode = "BRL",
            }, default);
        });
        await Task.WhenAll(writes);
        (await RevisionAsync(database)).Should().Be(8);
        (await OutboxAsync(database)).Select(x => x.Revision).Should().Equal(Enumerable.Range(1, 8).Select(x => (long)x));

        // An account edit outside InUserTransactionAsync still gets its revision with the change.
        await using (var db = database.CreateContext())
        {
            var account = await db.Accounts.AsNoTracking().SingleAsync(x => x.Id == C);
            await new AccountService(db).UpdateAsync(Owner, C, new UpdateAccountRequest
            {
                Name = "Conta C", AccountType = "checking", CurrencyCode = "BRL", OpeningBalance = 10m, LockVersion = account.LockVersion,
            }, default);
        }
        (await RevisionAsync(database)).Should().Be(9);

        await using (var db = Failing(database, failOnSave: 1))
        {
            var action = () => Transactions(db).CreateAsync(Owner, new UpsertTransactionRequest
            {
                TransactionType = "expense", Description = "falha", Status = "confirmed", CompetenceDate = new DateOnly(2026, 12, 2),
                AmountActual = 1, AccountId = A, CurrencyCode = "BRL",
            }, default);
            await action.Should().ThrowAsync<TimeoutException>();
        }
        (await RevisionAsync(database)).Should().Be(9);
        (await OutboxAsync(database)).Should().HaveCount(9);

        // Writes that do not touch money data (preferences, sessions, audit) leave the revision alone.
        await using (var db = database.CreateContext())
        {
            db.AuditLogs.Add(new AuditLog(Owner, "test", "none", null, "success", "info", "test", "{}"));
            await db.SaveChangesAsync();
        }
        (await RevisionAsync(database)).Should().Be(9);
    }

    [PostgresFact]
    public async Task Existing_data_survives_the_migration_and_its_rollback()
    {
        const string before = "20261217003818_AddReferentialIntegrity";
        await using var database = await TestDatabase.CreateAsync();
        await using (var legacy = database.CreateContext())
        {
            await legacy.GetService<IMigrator>().MigrateAsync(before);
            await legacy.Database.ExecuteSqlRawAsync($"""
                INSERT INTO accounts ("Id","UserId","Name","AccountType","CurrencyCode","OpeningBalance","CurrentBalanceCached","IncludeInNetWorth","IsManual","DisplayOrder","IsActive","CreatedAt","UpdatedAt","LockVersion","IsDeleted")
                VALUES ('{A}','{Owner}','Conta','checking','BRL',100,90,true,true,0,true,now(),now(),1,false);
                INSERT INTO transactions ("Id","UserId","TransactionType","Status","Description","Priority","CompetenceDate","AmountActual","CurrencyCode","IsFixed","OriginType","CreatedAt","UpdatedAt","LockVersion","IsDeleted","AccountId")
                VALUES (gen_random_uuid(),'{Owner}','expense','confirmed','antiga','normal','2026-11-30',10,'BRL',false,'manual',now(),now(),1,false,'{A}');
                """);
        }

        await using (var db = database.CreateContext())
        {
            await db.Database.MigrateAsync();
            (await db.Accounts.SingleAsync()).CurrentBalanceCached.Should().Be(90m);
            (await db.Transactions.SingleAsync()).Description.Should().Be("antiga");
            (await db.SyncStates.CountAsync()).Should().Be(0, "the migration only adds empty tables");
        }

        await using (var db = database.CreateContext())
            (await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("sem-identificador-repeticao", "nubank-conta-a"), "import", default)).Status.Should().Be("imported");

        await using (var db = database.CreateContext())
            await db.GetService<IMigrator>().MigrateAsync(before);

        await using var check = database.CreateContext();
        var rows = await check.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM transactions""").ToListAsync();
        rows.Single().Should().Be(4, "rolling back drops only the new tables; imported entries stay as ordinary entries");
        var tables = await check.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM information_schema.tables WHERE table_name IN ('import_batches','import_entries','sync_state','sync_outbox')""").ToListAsync();
        tables.Single().Should().Be(0);
    }

    [PostgresFact]
    public async Task Rollback_keeps_the_import_history_and_the_revision()
    {
        // The deploy scripts themselves, as LEIA-ME.md tells the user to run them.
        await using var database = await TestDatabase.CreateAsync();
        await using (var legacy = database.CreateContext())
            await legacy.GetService<IMigrator>().MigrateAsync("20261217003818_AddReferentialIntegrity");
        await RunScriptAsync(database, "migration.sql");
        await using (var db = database.CreateContext())
        {
            var account = new Account(Owner, "Conta A", "checking", "BRL", 0m, includeInNetWorth: true, isManual: false);
            db.Accounts.Add(account);
            db.Entry(account).Property(x => x.Id).CurrentValue = A;
            await db.SaveChangesAsync();
        }
        await using (var db = database.CreateContext())
            (await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("sem-identificador-repeticao", "nubank-conta-a"), "import", default)).Inserted.Should().Be(3);
        var revision = await RevisionAsync(database);
        revision.Should().Be(2);

        // Rollback = previous image, no SQL; then the new image again, with its migration (a no-op now).
        File.Exists(Path.Combine(Repo(), "deploy", "finance-sync", "rollback.sql")).Should().BeFalse("no script may drop the history as a rollback");
        await RunScriptAsync(database, "migration.sql");
        await using (var db = database.CreateContext())
        {
            var again = await new ImportBatchService(db).SubmitAsync(Owner, CsvBatch("sem-identificador-repeticao", "nubank-conta-a"), "import", default);
            (again.Replayed, again.Inserted).Should().Be((true, 3));
            (await db.Transactions.CountAsync()).Should().Be(3, "the resend is not inserted twice");
        }
        await using (var db = database.CreateContext())
            await Transactions(db).CreateAsync(Owner, new FinanceApp.Contracts.Transactions.UpsertTransactionRequest
            {
                TransactionType = "expense", Description = "depois", Status = "confirmed", CompetenceDate = new DateOnly(2026, 12, 20),
                AmountActual = 1, AccountId = A, CurrencyCode = "BRL",
            }, default);
        (await RevisionAsync(database)).Should().Be(revision + 1, "the counter continues ahead of what was published");

        // purge.sql refuses without the opt-in and leaves everything; with it, it drops the tables, twice safely.
        var refused = () => RunScriptAsync(database, "purge.sql");
        await refused.Should().ThrowAsync<PostgresException>().Where(x => x.MessageText.Contains("financesync.purge"));
        (await FinanceSyncTablesAsync(database)).Should().Be(4);
        await RunScriptAsync(database, "purge.sql", "SET financesync.purge = 'yes';");
        await RunScriptAsync(database, "purge.sql", "SET financesync.purge = 'yes';");
        (await FinanceSyncTablesAsync(database)).Should().Be(0);
    }

    private static async Task RunScriptAsync(TestDatabase database, string name, string prefix = "")
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(prefix + await File.ReadAllTextAsync(Path.Combine(Repo(), "deploy", "finance-sync", name)), connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> FinanceSyncTablesAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        return (await db.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM information_schema.tables WHERE table_name IN ('import_batches','import_entries','sync_state','sync_outbox')""").ToListAsync()).Single();
    }

    // ---- helpers -------------------------------------------------------------------------------------

    private sealed record Totals(Dictionary<Guid, long> Balances, Dictionary<string, long> Flows);

    private static async Task<Totals> TotalsAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        var balances = await db.Accounts.ToDictionaryAsync(x => x.Id, x => (long)(x.CurrentBalanceCached * 100m));
        var lines = await (from e in db.ImportEntries
                           join t in db.Transactions on e.TransactionId equals t.Id
                           where !t.IsDeleted && !e.Linked
                           select new { e.Kind, e.AmountMinor }).ToListAsync();
        var income = lines.Where(x => x.Kind is "income" or "investment_income").Sum(x => x.AmountMinor);
        var expenses = -lines.Where(x => x.Kind is "expense" or "refund").Sum(x => x.AmountMinor);
        var transfers = await db.Transactions.CountAsync(x => x.TransactionType == "transfer" && !x.IsDeleted);
        return new Totals(balances, new Dictionary<string, long>
        {
            ["income_minor"] = income, ["expenses_minor"] = expenses, ["result_minor"] = income - expenses, ["transfers"] = transfers,
        });
    }

    internal static async Task<TestDatabase> SeededAsync()
    {
        var database = await TestDatabase.CreateAsync();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync();
        foreach (var (id, user, type) in new[] { (A, Owner, "checking"), (B, Owner, "checking"), (C, Owner, "checking"), (D, Owner, "credit_card"), (IntruderAccount, Intruder, "checking") })
        {
            var account = new Account(user, $"Conta {id.ToString()[0]}", type, "BRL", 0m, includeInNetWorth: true, isManual: false);
            db.Accounts.Add(account);
            db.Entry(account).Property(x => x.Id).CurrentValue = id;
        }
        await db.SaveChangesAsync();
        // Seeding is not part of any scenario: start every test from revision 0.
        await db.Database.ExecuteSqlRawAsync("DELETE FROM sync_outbox; DELETE FROM sync_state;");
        return database;
    }

    private static async Task<long> RevisionAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        return await db.SyncStates.Where(x => x.UserId == Owner).Select(x => x.Revision).FirstOrDefaultAsync();
    }

    private static async Task<List<SyncOutboxEntry>> OutboxAsync(TestDatabase database)
    {
        await using var db = database.CreateContext();
        return await db.SyncOutbox.OrderBy(x => x.Revision).ToListAsync();
    }

    private static async Task<Guid> IdOfAsync(FinanceDbContext db, string description) =>
        await db.Transactions.Where(x => x.Description == description).Select(x => x.Id).SingleAsync();

    internal static TransactionService Transactions(FinanceDbContext db) => new(db, new CustodyService(db, AnalyticsServiceTests.Clock));

    private static FinanceDbContext Failing(TestDatabase database, int failOnSave) =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseNpgsql(database.ConnectionString)
            .AddInterceptors(new FailingSave(failOnSave)).Options);

    /// <summary>Throws on the n-th save, after the earlier ones reached the database inside the open transaction.</summary>
    private sealed class FailingSave(int failOn) : SaveChangesInterceptor
    {
        private int _saves;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            ++_saves == failOn ? throw new TimeoutException("connection dropped") : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static List<JsonNode> CaseList() =>
        [.. JsonNode.Parse(File.ReadAllText(Path.Combine(Repo(), "docs", "finance-sync", "contracts", "fixtures", "cases", "import-cases.json")))!["cases"]!.AsArray()!];

    private static ImportBatchDocument? StepBatch(JsonNode step)
    {
        if (step["batch"] is { } batch)
            return Parse(File.ReadAllText(Path.Combine(Repo(), "docs", "finance-sync", "contracts", "fixtures", batch.GetValue<string>())));
        var path = BatchPath(Path.GetFileNameWithoutExtension(step["csv"]!.GetValue<string>()), step["binding"]!.GetValue<string>());
        return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
    }

    internal static ImportBatchDocument CsvBatch(string csv, string binding) => Parse(File.ReadAllText(BatchPath(csv, binding)));

    private static string BatchPath(string csv, string binding) =>
        Path.Combine(Repo(), "tests", "FinanceApp.IntegrationTests", "FinanceSync", "batches", $"{csv}__{binding}.json");

    private static ImportBatchDocument Parse(string json) => JsonSerializer.Deserialize<ImportBatchDocument>(json)!;

    private static ImportBatchDocument WithJson(ImportBatchDocument batch, Action<JsonNode> change)
    {
        var json = JsonSerializer.SerializeToNode(batch)!;
        change(json);
        return json.Deserialize<ImportBatchDocument>()!;
    }

    /// <summary>The same statement re-identified for another owner and account, with valid identity hashes.</summary>
    private static ImportBatchDocument Retarget(ImportBatchDocument batch, Guid owner, Guid account, Guid counterparty) => WithJson(batch, json =>
    {
        json["owner_user_id"] = owner.ToString();
        json["account_id"] = account.ToString();
        var src = json["source"]!;
        json["idempotency_key"] = BatchRules.IdempotencyKey(src["file_sha256"]!.GetValue<string>(), src["adapter"]!.GetValue<string>(), src["adapter_version"]!.GetValue<string>(), account);
        foreach (var entry in json["entries"]!.AsArray())
        {
            var e = entry!;
            if (e["counterparty_account_id"] is not null)
                e["counterparty_account_id"] = counterparty.ToString();
            var fingerprint = BatchRules.Fingerprint(account, DateOnly.Parse(e["posted_date"]!.GetValue<string>()), e["amount_minor"]!.GetValue<long>(), "BRL", e["description_normalized"]!.GetValue<string>());
            e["fingerprint"] = fingerprint;
            var key = e["external_id"] is { } ext ? $"ext:{ext.GetValue<string>()}" : $"fp:{fingerprint}:{e["occurrence"]!.GetValue<int>()}";
            e["dedupe_key"] = key;
            e["entry_id"] = BatchRules.EntryId(account, key);
            e["reverses_entry_id"] = null;
        }
    });

    internal static string Repo()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "FinanceApp.sln")))
            root = root.Parent;
        return root!.FullName;
    }
}

/// <summary>Theory that runs only when FINANCEAPP_TEST_PG points to a disposable local server (tools/devdb).</summary>
public sealed class PostgresTheoryAttribute : TheoryAttribute
{
    public PostgresTheoryAttribute()
    {
        if (TestDatabase.ServerConnection is null)
            Skip = "Set FINANCEAPP_TEST_PG, for example: Host=127.0.0.1;Port=55432;Username=postgres";
    }
}
