using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Encrypts what the app keeps on disk with Windows DPAPI, tied to the signed-in Windows user:
/// another Windows account, another machine or a copy of the folder cannot read it.
/// No WinUI dependencies: the unit tests compile this file directly.
/// </summary>
[SupportedOSPlatform("windows")]
public static class LocalProtection
{
    public static byte[] Protect(byte[] data, string purpose) =>
        ProtectedData.Protect(data, Entropy(purpose), DataProtectionScope.CurrentUser);

    /// <summary>Null when the bytes were not written by <see cref="Protect"/> for this purpose and user.</summary>
    public static byte[]? Unprotect(byte[] data, string purpose)
    {
        try
        {
            return ProtectedData.Unprotect(data, Entropy(purpose), DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static byte[] Entropy(string purpose) => Encoding.UTF8.GetBytes("FinanceApp.Desktop:" + purpose);
}
