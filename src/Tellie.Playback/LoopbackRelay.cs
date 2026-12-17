using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Tellie.Playback;

/// <summary>
/// Serves one stream over HTTP to this computer only. LibVLC gives a stream it is handed in memory almost no buffer
/// (every network hiccup shows as a freeze), but buffers one it fetches from an address like any other.
/// The relay owns the stream and disposes it.
/// </summary>
public sealed class LoopbackRelay : IDisposable
{
    private readonly Stream _source;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _oneReader = new(1, 1);
    private readonly string _path = "/" + Guid.NewGuid().ToString("N") + ".ts";

    public Uri Url { get; }

    public LoopbackRelay(Stream source)
    {
        _source = source;
        _listener.Start();
        Url = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{_path}");
        _ = AcceptAsync();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                _ = ServeAsync(client);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var ct = _cts.Token;
            var socket = client.GetStream();
            using var reader = new StreamReader(socket, Encoding.ASCII, false, 1024, leaveOpen: true);
            var request = (await reader.ReadLineAsync(ct).ConfigureAwait(false))?.Split(' ');
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(ct).ConfigureAwait(false))) { }
            if (request is not [_, var path, ..] || path != _path) { await ReplyAsync(socket, "404 Not Found", ct).ConfigureAwait(false); return; }

            await _oneReader.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var buffer = new byte[64 * 1024];
                var read = await _source.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read <= 0) { await ReplyAsync(socket, "502 Bad Gateway", ct).ConfigureAwait(false); return; }
                await socket.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n"u8.ToArray(), ct).ConfigureAwait(false);
                while (read > 0)
                {
                    await socket.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    read = await _source.ReadAsync(buffer, ct).ConfigureAwait(false);
                }
            }
            finally { _oneReader.Release(); }
        }
        // The player went away, or we are closing: nothing to do either way.
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
    }

    private static ValueTask ReplyAsync(NetworkStream socket, string status, CancellationToken ct) =>
        socket.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), ct);

    public void Dispose()
    {
        if (_cts.IsCancellationRequested) return;
        _cts.Cancel();
        _listener.Stop();
        _source.Dispose();
    }
}
