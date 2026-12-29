using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Tellie.Core.Net;

/// <summary>
/// IPTV panels often serve HTTPS with a certificate nobody signed. A playlist can be told to accept it; this holds those
/// playlists' hosts. Every other server is checked as usual.
/// </summary>
public static class CertificateTrust
{
    // Kept per source (a database), so that one does not undo another's. The app has one.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<object, HashSet<string>> Sources = new();

    /// <summary>Replaces what this source allows with the hosts of these addresses; anything that is not an address is left out.</summary>
    public static void Set(object source, IEnumerable<string> addresses) =>
        Sources[source] = addresses.Select(a => Uri.TryCreate(a.Trim(), UriKind.Absolute, out var u) ? u.Host : "")
            .Where(h => h.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool Allows(string? host) => host != null && Sources.Values.Any(hosts => hosts.Contains(host));

    public static bool Validate(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors) =>
        errors == SslPolicyErrors.None || (certificate != null && sender is SslStream tls && Allows(tls.TargetHostName));

    public static SocketsHttpHandler Apply(SocketsHttpHandler handler)
    {
        handler.SslOptions.RemoteCertificateValidationCallback = Validate;
        return handler;
    }
}
