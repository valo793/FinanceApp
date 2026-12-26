using System.Text.Json;
using System.Text.Json.Nodes;
using FinanceApp.Contracts.FinanceSync;
using FinanceApp.Infrastructure.FinanceSync;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.FinanceSync;

/// <summary>The server re-derives every identity and status of a batch (FS-02) and agrees with the contract fixtures.</summary>
public sealed class BatchRulesTests
{
    public static TheoryData<string> ValidBatches() => [.. Directory.GetFiles(Fixtures("batches"), "*.json").Select(Path.GetFileName)!];

    [Theory]
    [MemberData(nameof(ValidBatches))]
    public void Every_contract_batch_is_valid(string name) =>
        BatchRules.Errors(Load(Path.Combine(Fixtures("batches"), name))).Should().BeEmpty();

    [Fact]
    public void Every_invalid_contract_batch_is_rejected_for_its_reason()
    {
        var folder = Path.Combine(Fixtures("batches"), "invalid");
        var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "expected-errors.json")))!.AsObject();
        foreach (var (name, reason) in expected)
            BatchRules.Errors(Load(Path.Combine(folder, name))).Should().Contain(x => x.Contains(reason!.GetValue<string>()), name);
    }

    [Fact]
    public void A_changed_amount_breaks_the_fingerprint_and_the_reconciliation()
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(Fixtures("batches"), "nubank-conta-a-2026-12.json")))!;
        json["entries"]![1]!["amount_minor"] = -4591;
        var errors = BatchRules.Errors(json.Deserialize<ImportBatchDocument>()!);
        errors.Should().Contain(x => x.EndsWith(": fingerprint")).And.Contain(x => x.StartsWith("reconciliation"));
    }

    [Theory]
    [InlineData("Compra no débito - CAFÉ  EXEMPLO", "compra no debito - cafe exemplo")]
    [InlineData("  Transferência\tRecebida ", "transferencia recebida")]
    public void Normalization_matches_the_contract(string raw, string normalized) =>
        BatchRules.Normalize(raw).Should().Be(normalized);

    [Theory]
    [InlineData("income", 500000, "income", 5000)]
    [InlineData("investment_income", 100, "income", 1)]
    [InlineData("expense", -4590, "expense", 45.90)]
    [InlineData("refund", 15000, "adjustment", 150)]
    [InlineData("card_payment", -80000, "adjustment", -800)]
    [InlineData("investment_contribution", -50000, "adjustment", -500)]
    [InlineData("investment_withdrawal", 10000, "adjustment", 100)]
    public void Kinds_without_a_domain_type_become_signed_adjustments(string kind, long minor, string type, double amount)
    {
        var account = Guid.NewGuid();
        var mapped = DomainMapping.Map(account, kind, minor, null);
        mapped.Type.Should().Be(type);
        mapped.Amount.Should().Be((decimal)amount);
        mapped.Source.Should().Be(account);
    }

    [Fact]
    public void A_transfer_leg_points_the_domain_transfer_from_the_negative_side()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        DomainMapping.Map(a, "transfer_internal", -120000, b).Should().Be(("transfer", 1200m, a, (Guid?)b));
        DomainMapping.Map(b, "transfer_internal", 120000, a).Should().Be(("transfer", 1200m, a, (Guid?)b));
    }

    private static ImportBatchDocument Load(string path) => JsonSerializer.Deserialize<ImportBatchDocument>(File.ReadAllText(path))!;

    private static string Fixtures(string folder)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "FinanceApp.sln")))
            root = root.Parent;
        return Path.Combine(root!.FullName, "docs", "finance-sync", "contracts", "fixtures", folder);
    }
}
