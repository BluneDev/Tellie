using System.Security.Cryptography;
using System.Text;
using Tellie.Core.Security;

namespace Tellie.Data.Services;

/// <summary>Windows DPAPI, scoped to the current Windows user. No plaintext fallback: failure throws.</summary>
public sealed class DpapiProtector : ICredentialProtector
{
    private const string Prefix = "dpapi1:";
    // Never shown to anyone. Changing this value would make every saved login unreadable.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ImdTv.Windows.v1");

    public string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain) || plain.StartsWith(Prefix, StringComparison.Ordinal)) return plain;
        var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
        return Prefix + Convert.ToBase64String(bytes);
    }

    /// <summary>Values without the prefix are returned as they are; a value that cannot be decrypted throws <see cref="CryptographicException"/>.</summary>
    public string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored) || !stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
        var bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored[Prefix.Length..]), Entropy, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }
}
