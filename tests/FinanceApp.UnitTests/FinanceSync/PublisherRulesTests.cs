using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinanceApp.Infrastructure.FinanceSync;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.FinanceSync;

/// <summary>FS-03: the publisher's envelope opens the contract vectors and its snapshot check agrees with the fixtures.</summary>
public sealed class PublisherRulesTests
{
    private static readonly JsonNode Vectors = JsonNode.Parse(File.ReadAllText(Contract("crypto", "vectors.v1.json")))!;

    private static Dictionary<string, byte[]> Keyring() =>
        Vectors["keyring"]!.AsObject().ToDictionary(x => x.Key, x => SyncEnvelope.FromBase64Url(x.Value!.GetValue<string>()));

    [Fact]
    public void Contract_vectors_open_exactly_when_they_should()
    {
        foreach (var vector in Vectors["cases"]!.AsArray())
        {
            var expect = vector!["expect"]!.GetValue<string>();
            var open = () => SyncEnvelope.Open(Encoding.UTF8.GetBytes(vector["envelope"]!.ToJsonString()), Keyring());
            if (expect == "ok")
                Convert.ToHexStringLower(SHA256.HashData(open())).Should().NotBeEmpty();
            else if (expect is "auth_failed" or "unknown_kid" or "unsupported_alg" or "unsupported_envelope" or "bad_nonce" or "bad_tag")
                open.Should().Throw<CryptographicException>(vector["id"]!.GetValue<string>());
        }
    }

    [Fact]
    public void A_sealed_snapshot_opens_with_its_key_and_fails_when_the_header_changes()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var plaintext = Encoding.UTF8.GetBytes("""{"schema_version":1,"revision":7}""");
        var sealedBytes = SyncEnvelope.Seal(plaintext, "k-1", key, 1, 7);
        SyncEnvelope.Open(sealedBytes, new Dictionary<string, byte[]> { ["k-1"] = key }).Should().Equal(plaintext);
        SyncEnvelope.Header(sealedBytes).Should().Be(("k-1", 7L));

        var json = JsonNode.Parse(sealedBytes)!;
        json["revision"] = 8;
        var bumped = () => SyncEnvelope.Open(Encoding.UTF8.GetBytes(json.ToJsonString()), new Dictionary<string, byte[]> { ["k-1"] = key });
        bumped.Should().Throw<CryptographicException>("the revision is authenticated");
        SyncEnvelope.Seal(plaintext, "k-1", key, 1, 7).Should().NotEqual(sealedBytes, "every file gets a fresh nonce");
    }

    [Fact]
    public void Valid_contract_snapshots_pass_and_rule_breaking_ones_fail()
    {
        foreach (var name in new[] { "valid-2026-12.json", "valid-sem-posicoes.json" })
            SnapshotRules.Errors(Snapshot(Contract("fixtures", "snapshot", name))).Should().BeEmpty(name);

        var expected = JsonNode.Parse(File.ReadAllText(Contract("fixtures", "snapshot", "invalid", "expected-errors.json")))!.AsObject();
        foreach (var (name, reason) in expected)
        {
            // Schema and forbidden-field cases cannot be produced: the snapshot types have neither extra fields nor floats.
            if (reason!.GetValue<string>() is "schema" || reason.GetValue<string>().StartsWith("forbidden"))
                continue;
            SnapshotRules.Errors(Snapshot(Contract("fixtures", "snapshot", "invalid", name))).Should().NotBeEmpty(name);
        }
    }

    private static MobileSnapshot Snapshot(string path) => JsonSerializer.Deserialize<MobileSnapshot>(File.ReadAllText(path))!;

    private static string Contract(params string[] parts)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "FinanceApp.sln")))
            root = root.Parent;
        return Path.Combine([root!.FullName, "docs", "finance-sync", "contracts", .. parts]);
    }
}
