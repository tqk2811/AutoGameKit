using System.Security.Cryptography;
using System.Text;

namespace AutoGameKit.Editor.Settings;

/// <summary>Encrypts secrets for the current Windows user (DPAPI), so the settings file never holds them in clear.</summary>
public static class SecretProtector
{
    private static readonly byte[] _entropy = "AutoGameKit.Editor"u8.ToArray();

    public static string? Protect(string? secret)
    {
        if (string.IsNullOrEmpty(secret))
            return null;
        byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), _entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(data);
    }

    /// <summary>Null when empty or when it cannot be decrypted (another user or machine).</summary>
    public static string? Unprotect(string? protectedSecret)
    {
        if (string.IsNullOrEmpty(protectedSecret))
            return null;
        try
        {
            byte[] data = ProtectedData.Unprotect(Convert.FromBase64String(protectedSecret), _entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
