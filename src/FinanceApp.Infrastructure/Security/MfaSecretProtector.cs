using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace FinanceApp.Infrastructure.Security;

/// <summary>
/// Encrypts MFA secrets before they reach the database (AES-256-GCM), with a key that lives outside it:
/// <c>Security:MfaEncryptionKey</c> when set, otherwise one derived from <c>Jwt:SigningKey</c> (HKDF, own label).
/// Reading also tries the key derived from <c>Jwt:SigningKey</c>, so a dedicated key can be added later.
/// Losing every key that encrypted a secret makes it unreadable: that person signs in with a recovery code.
/// </summary>
public sealed class MfaSecretProtector
{
    private const string Prefix = "v1:";
    private readonly byte[][] _keys;

    public MfaSecretProtector(IConfiguration configuration)
    {
        var sources = new[] { configuration["Security:MfaEncryptionKey"], configuration["Jwt:SigningKey"] }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct()
            .ToList();
        if (sources.Count == 0 || Encoding.UTF8.GetByteCount(sources[0]!) < 32)
            throw new InvalidOperationException("Security:MfaEncryptionKey (or Jwt:SigningKey) must contain at least 32 UTF-8 bytes.");
        _keys = [.. sources.Select(source => HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(source!), 32,
            info: Encoding.UTF8.GetBytes("financeapp-mfa-secret-v1")))];
    }

    public string Protect(string secret)
    {
        var plain = Encoding.UTF8.GetBytes(secret);
        var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];
        using (var aes = new AesGcm(_keys[0], tag.Length))
            aes.Encrypt(nonce, plain, cipher, tag);
        return Prefix + Convert.ToBase64String([.. nonce, .. cipher, .. tag]);
    }

    /// <summary>The secret, or null when no key reads it. A plain secret from before encryption is returned as is.</summary>
    public string? Unprotect(string stored) => Read(stored, out _);

    /// <summary>True when the stored value should be encrypted again: plain text, or encrypted with a key other than the first.</summary>
    public bool NeedsUpgrade(string stored) => Read(stored, out var keyIndex) is not null && keyIndex != 0;

    private string? Read(string stored, out int keyIndex)
    {
        keyIndex = -1;
        if (!IsProtected(stored))
            return stored;
        try
        {
            var data = Convert.FromBase64String(stored[Prefix.Length..]);
            var nonce = data[..12];
            var tag = data[^16..];
            var cipher = data[12..^16];
            var plain = new byte[cipher.Length];
            for (var i = 0; i < _keys.Length; i++)
            {
                try
                {
                    using var aes = new AesGcm(_keys[i], tag.Length);
                    aes.Decrypt(nonce, cipher, tag, plain);
                    keyIndex = i;
                    return Encoding.UTF8.GetString(plain);
                }
                catch (AuthenticationTagMismatchException)
                {
                    // Encrypted with another of the keys.
                }
            }
            return null;
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    public static bool IsProtected(string stored) => stored.StartsWith(Prefix, StringComparison.Ordinal);
}
