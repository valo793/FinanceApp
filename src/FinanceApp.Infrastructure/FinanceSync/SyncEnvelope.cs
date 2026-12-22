using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FinanceApp.Infrastructure.FinanceSync;

/// <summary>Envelope v1 (CONVENTIONS.md 6): AES-256-GCM, random 12-byte nonce per file, header bound as AAD, base64url.</summary>
public static class SyncEnvelope
{
    public const int MaxCiphertextBytes = 1024 * 1024;

    public sealed record Envelope(
        [property: JsonPropertyName("format")] string Format,
        [property: JsonPropertyName("envelope_version")] int EnvelopeVersion,
        [property: JsonPropertyName("alg")] string Alg,
        [property: JsonPropertyName("kid")] string Kid,
        [property: JsonPropertyName("schema_version")] int SchemaVersion,
        [property: JsonPropertyName("revision")] long Revision,
        [property: JsonPropertyName("nonce")] string Nonce,
        [property: JsonPropertyName("ciphertext")] string Ciphertext,
        [property: JsonPropertyName("tag")] string Tag);

    public static byte[] Seal(byte[] plaintext, string kid, byte[] key, int schemaVersion, long revision)
    {
        if (key.Length != 32)
            throw new ArgumentException("The sync key must be 32 bytes.");
        if (plaintext.Length > MaxCiphertextBytes)
            throw new InvalidOperationException("The snapshot is larger than the 1 MiB the envelope allows.");
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plaintext, ciphertext, tag, Aad(kid, schemaVersion, revision));
        var envelope = new Envelope("financeapp.sync-envelope", 1, "A256GCM", kid, schemaVersion, revision,
            ToBase64Url(nonce), ToBase64Url(ciphertext), ToBase64Url(tag));
        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }

    /// <summary>Opens and authenticates; throws on anything but a valid v1 envelope under a known kid.</summary>
    public static byte[] Open(byte[] json, IReadOnlyDictionary<string, byte[]> keyring)
    {
        var e = JsonSerializer.Deserialize<Envelope>(json) ?? throw new CryptographicException("empty envelope");
        if (e is not { Format: "financeapp.sync-envelope", EnvelopeVersion: 1, Alg: "A256GCM" } || !keyring.TryGetValue(e.Kid, out var key))
            throw new CryptographicException("unsupported envelope or unknown kid");
        var (nonce, ciphertext, tag) = (FromBase64Url(e.Nonce), FromBase64Url(e.Ciphertext), FromBase64Url(e.Tag));
        if (nonce.Length != 12 || tag.Length != 16 || ciphertext.Length > MaxCiphertextBytes)
            throw new CryptographicException("bad envelope sizes");
        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, Aad(e.Kid, e.SchemaVersion, e.Revision));
        return plaintext;
    }

    /// <summary>kid and revision of a published envelope, read without decrypting (the publisher has no need to).</summary>
    public static (string Kid, long Revision)? Header(byte[] json)
    {
        try
        {
            var e = JsonSerializer.Deserialize<Envelope>(json);
            return e is null ? null : (e.Kid, e.Revision);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static byte[] LoadKey(string path)
    {
        var key = FromBase64Url(File.ReadAllText(path).Trim());
        return key.Length == 32 ? key : throw new InvalidOperationException($"The key in {Path.GetFileName(path)} is not 32 bytes.");
    }

    private static byte[] Aad(string kid, int schemaVersion, long revision) =>
        Encoding.UTF8.GetBytes($"financeapp.sync-envelope|v1|A256GCM|{kid}|{schemaVersion}|{revision}");

    public static string ToBase64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded + new string('=', (4 - padded.Length % 4) % 4));
    }
}
