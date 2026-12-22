using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Tellie.Core.Sync;

/// <summary>
/// The master: answers a follower's three requests over plain HTTP on a port of its own. The snapshot leaves sealed with the key made
/// at pairing; nothing else of value crosses. Nothing is answered about a follower that has not paired.
/// </summary>
public sealed class SyncServer : IDisposable
{
    private readonly Func<string, byte[]?> _keyOf;
    private readonly Action<string, byte[], string> _addFollower;
    private readonly Func<CancellationToken, Task<string>> _snapshotJson;
    private readonly Func<long>? _now;
    private readonly Func<WHistory, CancellationToken, Task<WHistory>>? _history;
    private TcpListener? _listener;
    private CancellationTokenSource? _stop;

    public SyncServer(Func<string, byte[]?> keyOf, Action<string, byte[], string> addFollower, Func<CancellationToken, Task<string>> snapshotJson, Func<long>? now = null,
                      Func<WHistory, CancellationToken, Task<WHistory>>? history = null)
    { _keyOf = keyOf; _addFollower = addFollower; _snapshotJson = snapshotJson; _now = now; _history = history; }

    public int Port { get; private set; }
    /// <summary>The pairing now open, if any: its code is what the owner reads out on the master's screen.</summary>
    public Pairing? Pairing { get; private set; }
    public event Action<Pairing>? PairingStarted;
    public event Action<string>? FollowerPaired;

    public void Start(int preferred = 0)
    {
        // The same port every time where possible: a box paired by typing the address has nothing else to find us by.
        try { _listener = new TcpListener(IPAddress.Any, preferred); _listener.Start(); }
        catch (SocketException) when (preferred != 0) { _listener = new TcpListener(IPAddress.Any, 0); _listener.Start(); }
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _stop = new CancellationTokenSource();
        _ = Task.Run(() => Accept(_listener, _stop.Token));
    }

    private async Task Accept(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            _ = Task.Run(async () => { using (client) { try { await Handle(client, ct); } catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { } } }, ct);
        }
    }

    private async Task Handle(TcpClient client, CancellationToken ct)
    {
        client.ReceiveTimeout = client.SendTimeout = 15_000;
        var stream = client.GetStream();
        var (head, extra) = await ReadHead(stream, ct);
        var req = head == null ? null : SyncProtocol.ParseRequest(head);
        if (req == null) { await Write(stream, 404, null, null, ct); return; }
        string H(string k) => req.Headers.TryGetValue(k, out var v) ? v : "";
        switch (req.Path)
        {
            case SyncPath.Hello:
            {
                var p = new Pairing(SyncProtocol.CleanName(Unescape(H("x-name"))), now: _now);
                Pairing = p; PairingStarted?.Invoke(p);
                await Write(stream, 200, null, null, ct);
                break;
            }
            case SyncPath.Pair:
            {
                var p = Pairing;
                if (p == null || !p.TryCode(H("x-code"))) { await Write(stream, 403, null, null, ct); break; }
                var id = SyncProtocol.NewFollowerId(); var key = SyncProtocol.NewKey();
                var name = SyncProtocol.CleanName(Unescape(H("x-name")), p.FollowerName);
                _addFollower(id, key, name);
                FollowerPaired?.Invoke(name);
                await Write(stream, 200, Encoding.ASCII.GetBytes(id + " " + SyncProtocol.ToHex(key)), null, ct);
                break;
            }
            case SyncPath.Snapshot:
            {
                var key = _keyOf(H("x-follower"));
                if (key == null) { await Write(stream, 403, null, null, ct); break; }
                var plain = Encoding.UTF8.GetBytes(await _snapshotJson(ct));
                var hash = SyncProtocol.Sha256Hex(plain);
                if (string.Equals(H("x-hash"), hash, StringComparison.OrdinalIgnoreCase)) { await Write(stream, 304, null, hash, ct); break; }
                await Write(stream, 200, SyncProtocol.Seal(key, plain), hash, ct);
                break;
            }
            case SyncPath.History:
            {
                var key = _keyOf(H("x-follower"));
                if (key == null) { await Write(stream, 403, null, null, ct); break; }
                if (_history == null || !int.TryParse(H("content-length"), out var length) || length <= 0 || length > WHistory.MaxBytes) { await Write(stream, 404, null, null, ct); break; }
                WHistory theirs;
                // Only the follower that holds the key can have sealed it.
                try { theirs = WHistory.Decode(Encoding.UTF8.GetString(SyncProtocol.Open(key, await ReadBody(stream, extra, length, ct)))); }
                catch (Exception ex) when (ex is CryptographicException or JsonException) { await Write(stream, 403, null, null, ct); break; }
                var mine = await _history(theirs, ct);
                await Write(stream, 200, SyncProtocol.Seal(key, Encoding.UTF8.GetBytes(mine.Encode())), null, ct);
                break;
            }
        }
    }

    private static string Unescape(string s) { try { return Uri.UnescapeDataString(s); } catch (UriFormatException) { return s; } }

    /// <summary>The request head, and whatever of the body came with it.</summary>
    private static async Task<(string? Head, byte[] Extra)> ReadHead(NetworkStream stream, CancellationToken ct)
    {
        var buf = new byte[8192]; var n = 0;
        while (n < buf.Length)
        {
            var r = await stream.ReadAsync(buf.AsMemory(n), ct);
            if (r == 0) break;
            n += r;
            var end = buf.AsSpan(0, n).IndexOf("\r\n\r\n"u8);
            if (end >= 0) return (Encoding.ASCII.GetString(buf, 0, end), buf[(end + 4)..n]);
        }
        return (null, []);
    }

    private static async Task<byte[]> ReadBody(NetworkStream stream, byte[] already, int length, CancellationToken ct)
    {
        var body = new byte[length];
        var have = Math.Min(already.Length, length);
        already.AsSpan(0, have).CopyTo(body);
        await stream.ReadExactlyAsync(body.AsMemory(have), ct);
        return body;
    }

    private static async Task Write(NetworkStream stream, int code, byte[]? body, string? hash, CancellationToken ct)
    {
        var reason = code switch { 200 => "OK", 304 => "Not Modified", 403 => "Forbidden", _ => "Not Found" };
        var head = $"HTTP/1.1 {code} {reason}\r\nContent-Length: {(code == 304 ? 0 : body?.Length ?? 0)}\r\n" + (hash != null ? $"X-Hash: {hash}\r\n" : "") + "Connection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), ct);
        if (body != null && code != 304) await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }

    public void Dispose()
    {
        try { _stop?.Cancel(); } catch (ObjectDisposedException) { }
        try { _listener?.Stop(); } catch (SocketException) { }
        _stop?.Dispose();
    }
}
