using System.Security.Cryptography;
using FinanceApp.Application.Abstractions;

namespace FinanceApp.Infrastructure.Security;

/// <summary>
/// One-time MFA recovery codes: 10 characters from 31 letters and digits (no 0/O, 1/I/L), shown as XXXXX-XXXXX,
/// stored only as salted PBKDF2 hashes, like passwords. Codes of older versions (8 digits, SHA-256) still work once.
/// </summary>
public static class BackupCodes
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int Count = 8;
    private const int Length = 10;

    public static (IReadOnlyList<string> Codes, string Stored) Generate(IPasswordHasher hasher)
    {
        var codes = Enumerable.Range(0, Count)
            .Select(_ => RandomNumberGenerator.GetString(Alphabet, Length))
            .Select(code => $"{code[..5]}-{code[5..]}")
            .ToList();
        // '|' never occurs in an Identity hash (base64) nor in a legacy SHA-256 one.
        return (codes, string.Join('|', codes.Select(code => hasher.Hash(Normalize(code)))));
    }

    /// <summary>Checks the code and returns what to store without it, or null when it matches none.</summary>
    public static string? Redeem(IPasswordHasher hasher, string stored, string code)
    {
        var hashes = Split(stored);
        var normalized = Normalize(code);
        for (var i = 0; i < hashes.Count; i++)
        {
            if (!Matches(hasher, hashes[i], normalized, code.Trim()))
                continue;
            hashes.RemoveAt(i);
            return string.Join('|', hashes);
        }
        return null;
    }

    private static bool Matches(IPasswordHasher hasher, string hash, string normalized, string typed)
    {
        // Older versions: Base64 of an unsalted SHA-256 of the 8 digits (44 characters).
        if (hash.Length == 44)
        {
            var legacy = Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(typed)));
            return CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(legacy), System.Text.Encoding.ASCII.GetBytes(hash));
        }
        return hasher.Verify(hash, normalized);
    }

    private static List<string> Split(string stored) =>
        // Older versions joined the hashes with ','; a Base64 hash never contains either separator.
        [.. stored.Split(['|', ','], StringSplitOptions.RemoveEmptyEntries)];

    private static string Normalize(string code) =>
        new([.. code.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
}
