using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Tellie.Playback;

/// <summary>
/// Serves one file that needs request headers LibVLC cannot send, to this computer only. Range requests are passed on, so
/// the file can be seeked. Give it a client that does not follow redirects: the headers hold a key.
/// </summary>
public sealed class HeaderRelay : IDisposable
{
    private readonly HttpClient _http;
    private readonly Uri _source;
    private readonly IReadOnlyDictionary<string, string> _headers;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    private readonly string _path = "/" + Guid.NewGuid().ToString("N");

    public Uri Url { get; }

    public HeaderRelay(HttpClient http, Uri source, IReadOnlyDictionary<string, string> headers)
    {
        _http = http; _source = source; _headers = headers;
        _listener.Start();
        Url = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{_path}");
        _ = AcceptAsync();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested) _ = ServeAsync(await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var socket = client.GetStream();
            using var reader = new StreamReader(socket, Encoding.ASCII, false, 1024, leaveOpen: true);
            var request = (await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false))?.Split(' ');
            string? range = null;
            while (await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false) is { Length: > 0 } line)
                if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) range = line[6..].Trim();
            if (request is not [_, var path, ..] || path != _path) { await HeadAsync(socket, "404 Not Found\r\nContent-Length: 0").ConfigureAwait(false); return; }

            using var req = new HttpRequestMessage(HttpMethod.Get, _source);
            foreach (var (name, value) in _headers) req.Headers.TryAddWithoutValidation(name, value);
            if (range != null) req.Headers.TryAddWithoutValidation("Range", range);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, _cts.Token).ConfigureAwait(false);
            var head = new StringBuilder($"{(int)resp.StatusCode} {resp.ReasonPhrase}");
            if (resp.Content.Headers.ContentType is { } type) head.Append("\r\nContent-Type: ").Append(type);
            if (resp.Content.Headers.ContentLength is { } length) head.Append("\r\nContent-Length: ").Append(length);
            if (resp.Content.Headers.ContentRange is { } part) head.Append("\r\nContent-Range: ").Append(part);
            head.Append("\r\nAccept-Ranges: bytes");
            await HeadAsync(socket, head.ToString()).ConfigureAwait(false);
            await resp.Content.CopyToAsync(socket, _cts.Token).ConfigureAwait(false);
        }
        // The player went away (it does at every seek), the server did, or we are closing.
        catch (Exception ex) when (ex is IOException or SocketException or HttpRequestException or OperationCanceledException or ObjectDisposedException) { }
    }

    private ValueTask HeadAsync(NetworkStream socket, string head) =>
        socket.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {head}\r\nConnection: close\r\n\r\n"), _cts.Token);

    public void Dispose()
    {
        if (_cts.IsCancellationRequested) return;
        _cts.Cancel();
        _listener.Stop();
    }
}
