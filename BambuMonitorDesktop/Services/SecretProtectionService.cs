using System.Security.Cryptography;
using System.Text;

namespace BambuMonitor.Services;

public sealed class SecretProtectionService
{
    private const string Prefix = "DPAPI_V1:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("BambuMonitor.Desktop.A1.SecretScope");

    public string Protect(string? plainText)
    {
        if (string.IsNullOrWhiteSpace(plainText))
            return string.Empty;

        if (plainText.StartsWith(Prefix, StringComparison.Ordinal))
            return plainText;

        var raw = Encoding.UTF8.GetBytes(plainText.Trim());
        var protectedBytes = ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser);
        return Prefix + Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string? cipherText)
    {
        if (string.IsNullOrWhiteSpace(cipherText))
            return string.Empty;

        if (!cipherText.StartsWith(Prefix, StringComparison.Ordinal))
            return string.Empty; // Never trust unencrypted legacy strings blindly without explicit re-entry or migration

        try
        {
            var payload = Convert.FromBase64String(cipherText[Prefix.Length..]);
            var plainBytes = ProtectedData.Unprotect(payload, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            return string.Empty;
        }
    }

    public string MaskForDisplay(string? cipherText)
    {
        if (string.IsNullOrWhiteSpace(cipherText)) return string.Empty;
        return "••••••••";
    }
}
