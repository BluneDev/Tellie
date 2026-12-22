using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Tellie.Core.Sync;

public sealed class SyncException : Exception
{
    public SyncException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>The follower's side of the three requests.</summary>
public sealed class SyncClient
{
    private readonly HttpClient _http;
    public SyncClient(HttpClient http) { _http = http; }

    private static HttpRequestMessage Req(HttpMethod m, Uri b, string path, string? name = null)
    {
        var r = new HttpRequestMessage(m, new Uri(b, path));
        if (name != null) r.Headers.TryAddWithoutValidation("X-Name", Uri.EscapeDataString(SyncProtocol.CleanName(name)));
        return r;
    }

    /// <summary>Asks the master to show a code.</summary>
    public async Task HelloAsync(Uri master, string myName, CancellationToken ct = default)
    {
        using var res = await Send(Req(HttpMethod.Post, master, SyncProtocol.HelloPath, myName), ct);
        if (res.StatusCode != HttpStatusCode.OK) throw new SyncException("The other box did not answer the request to pair.");
    }

    /// <summary>The code on the master's screen turns into this box's id and its key.</summary>
    public async Task<(string Id, byte[] Key)> PairAsync(Uri master, string code, string myName, CancellationToken ct = default)
    {
        var r = Req(HttpMethod.Post, master, SyncProtocol.PairPath, myName);
        r.Headers.TryAddWithoutValidation("X-Code", code.Trim());
        using var res = await Send(r, ct);
        if (res.StatusCode == HttpStatusCode.Forbidden) throw new SyncException("That code is wrong, or it has run out. Start again on the other box.");
        if (res.StatusCode != HttpStatusCode.OK) throw new SyncException("The other box did not accept the pairing.");
        var parts = (await res.Content.ReadAsStringAsync(ct)).Trim().Split(' ');
        if (parts.Length != 2 || parts[1].Length != 64) throw new SyncException("The other box sent something that is not a pairing.");
        try { return (parts[0], SyncProtocol.FromHex(parts[1])); }
        catch (FormatException ex) { throw new SyncException("The other box sent something that is not a pairing.", ex); }
    }

    /// <summary>The master's snapshot, or null when it is the one with <paramref name="knownHash"/>.</summary>
    public async Task<(WSnapshot? Snapshot, string? Hash)> PullAsync(Uri master, string followerId, byte[] key, string? knownHash, CancellationToken ct = default)
    {
        var r = Req(HttpMethod.Get, master, SyncProtocol.SnapshotPath);
        r.Headers.TryAddWithoutValidation("X-Follower", followerId);
        if (!string.IsNullOrEmpty(knownHash)) r.Headers.TryAddWithoutValidation("X-Hash", knownHash);
        using var res = await Send(r, ct);
        if (res.StatusCode == HttpStatusCode.NotModified) return (null, knownHash);
        if (res.StatusCode == HttpStatusCode.Forbidden) throw new SyncException("The other box no longer knows this one. Pair again.");
        if (res.StatusCode != HttpStatusCode.OK) throw new SyncException("The other box could not send its lists.");
        var body = await res.Content.ReadAsByteArrayAsync(ct);
        byte[] plain;
        try { plain = SyncProtocol.Open(key, body); }
        catch (CryptographicException ex) { throw new SyncException("What the other box sent could not be read. Pair again.", ex); }
        var hash = res.Headers.TryGetValues("X-Hash", out var h) ? h.FirstOrDefault() : null;
        if (hash != null && !string.Equals(hash, SyncProtocol.Sha256Hex(plain), StringComparison.OrdinalIgnoreCase)) throw new SyncException("What the other box sent was changed on the way.");
        try { return (WSnapshot.Decode(Encoding.UTF8.GetString(plain)), hash); }
        catch (System.Text.Json.JsonException ex) { throw new SyncException("The other box sent lists this version cannot read.", ex); }
    }

    /// <summary>Gives the master what has been watched here and takes back what has been watched there. Null from a master too old to know how.</summary>
    public async Task<WHistory?> HistoryAsync(Uri master, string followerId, byte[] key, WHistory mine, CancellationToken ct = default)
    {
        var r = Req(HttpMethod.Post, master, SyncProtocol.HistoryPath);
        r.Headers.TryAddWithoutValidation("X-Follower", followerId);
        r.Content = new ByteArrayContent(SyncProtocol.Seal(key, Encoding.UTF8.GetBytes(mine.Encode())));
        using var res = await Send(r, ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        if (res.StatusCode != HttpStatusCode.OK) throw new SyncException("The other box could not take what was watched here.");
        try { return WHistory.Decode(Encoding.UTF8.GetString(SyncProtocol.Open(key, await res.Content.ReadAsByteArrayAsync(ct)))); }
        catch (Exception ex) when (ex is CryptographicException or System.Text.Json.JsonException) { throw new SyncException("What the other box sent could not be read.", ex); }
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage r, CancellationToken ct)
    {
        try { return await _http.SendAsync(r, ct); }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException) && !ct.IsCancellationRequested)
        { throw new SyncException("Could not reach the other box. Check that it is on, on the same network, and not blocked by a firewall.", ex); }
    }
}
