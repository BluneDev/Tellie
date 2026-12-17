using System.Security.Cryptography;
using System.Text;
using System.Web;

namespace Tellie.Core.Security;

/// <summary>PIN and backup-word hashing for parental controls: PBKDF2-SHA256 with a per-value salt.</summary>
public static class Pin
{
    private const int Iterations = 120_000;

    public static string Hash(string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(Normalise(secret)), salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"v1:{Iterations}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string secret, string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return false;
        var parts = stored.Split(':');
        if (parts.Length != 4 || parts[0] != "v1" || !int.TryParse(parts[1], out var iter)) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(Normalise(secret)), salt, iter, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }

    private static string Normalise(string s) => s.Trim().ToLowerInvariant();
}

/// <summary>Removes and restores the login in a playlist address so backups never hold it.</summary>
public static class UrlLogin
{
    public const string UserToken = "~iptvu~";
    public const string PassToken = "~iptvp~";

    /// <summary>Replaces <c>username=</c>/<c>password=</c> query values with tokens. Returns the original if there is none.</summary>
    public static string Strip(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Query)) return url;
        var q = HttpUtility.ParseQueryString(u.Query);
        var changed = false;
        foreach (var key in q.AllKeys.Where(k => k != null).ToList())
        {
            if (key!.Equals("username", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(q[key])) { q[key] = UserToken; changed = true; }
            else if (key.Equals("password", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(q[key])) { q[key] = PassToken; changed = true; }
        }
        if (!changed) return url;
        var b = new UriBuilder(u) { Query = string.Join("&", q.AllKeys.Select(k => $"{k}={q[k]}")) };
        return b.Uri.ToString().Replace("%7E", "~", StringComparison.OrdinalIgnoreCase);
    }

    public static bool HasTokens(string url) => url.Contains("iptvu", StringComparison.Ordinal) || url.Contains("iptvp", StringComparison.Ordinal);

    public static string Fill(string url, string username, string password) =>
        url.Replace(UserToken, Uri.EscapeDataString(username)).Replace(PassToken, Uri.EscapeDataString(password))
           .Replace("%7Eiptvu%7E", Uri.EscapeDataString(username), StringComparison.OrdinalIgnoreCase)
           .Replace("%7Eiptvp%7E", Uri.EscapeDataString(password), StringComparison.OrdinalIgnoreCase);
}
