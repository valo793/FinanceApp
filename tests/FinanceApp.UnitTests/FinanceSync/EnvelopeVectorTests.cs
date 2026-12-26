using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests.FinanceSync;

/// <summary>
/// The Finance Sync envelope vectors (generated in Python) open and are reproduced by .NET's AesGcm,
/// so a .NET publisher (FS-03) and the JavaScript widget (FS-04) agree on the same bytes.
/// </summary>
public sealed class EnvelopeVectorTests
{
    private static readonly JsonElement Vectors = Load();

    [Fact]
    public void Valid_vectors_open_and_tampered_ones_fail_authentication()
    {
        foreach (var vector in Vectors.GetProperty("cases").EnumerateArray())
        {
            var expect = vector.GetProperty("expect").GetString();
            if (expect is not ("ok" or "auth_failed")) continue; // structural rejections run before any decryption
            var opened = TryOpen(vector.GetProperty("envelope"), out _);
            opened.Should().Be(expect == "ok", vector.GetProperty("id").GetString());
        }
    }

    [Fact]
    public void Encryption_with_the_vector_nonce_reproduces_the_server_bytes()
    {
        var check = Vectors.GetProperty("encrypt_check");
        var kid = check.GetProperty("kid").GetString()!;
        var plaintext = FromBase64Url(check.GetProperty("plaintext_b64u").GetString()!);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];

        using var aes = new AesGcm(Key(kid), 16);
        aes.Encrypt(FromBase64Url(check.GetProperty("nonce").GetString()!), plaintext, ciphertext, tag,
            Aad(kid, check.GetProperty("schema_version").GetInt32(), check.GetProperty("revision").GetInt64()));

        ToBase64Url(ciphertext).Should().Be(check.GetProperty("ciphertext").GetString());
        ToBase64Url(tag).Should().Be(check.GetProperty("tag").GetString());
    }

    private static bool TryOpen(JsonElement envelope, out byte[] plaintext)
    {
        var kid = envelope.GetProperty("kid").GetString()!;
        var ciphertext = FromBase64Url(envelope.GetProperty("ciphertext").GetString()!);
        plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(Key(kid), 16);
            aes.Decrypt(FromBase64Url(envelope.GetProperty("nonce").GetString()!), ciphertext,
                FromBase64Url(envelope.GetProperty("tag").GetString()!), plaintext,
                Aad(kid, envelope.GetProperty("schema_version").GetInt32(), envelope.GetProperty("revision").GetInt64()));
            return true;
        }
        catch (AuthenticationTagMismatchException)
        {
            return false;
        }
    }

    private static byte[] Aad(string kid, int schemaVersion, long revision) =>
        Encoding.UTF8.GetBytes($"financeapp.sync-envelope|v1|A256GCM|{kid}|{schemaVersion}|{revision}");

    private static byte[] Key(string kid) => FromBase64Url(Vectors.GetProperty("keyring").GetProperty(kid).GetString()!);

    private static byte[] FromBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded + new string('=', (4 - padded.Length % 4) % 4));
    }

    private static string ToBase64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static JsonElement Load()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "FinanceApp.sln")))
            root = root.Parent;
        var path = Path.Combine(root!.FullName, "docs", "finance-sync", "contracts", "crypto", "vectors.v1.json");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    }
}
