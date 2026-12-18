using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Tellie.Playback;

/// <summary>
/// Serves one stream over HTTP to this computer only. LibVLC gives a stream it is handed in memory almost no buffer
/// (every network hiccup shows as a freeze), but buffers one it fetches from an address like any other.
/// The last few minutes are kept, so that live TV can be paused and wound back without a second connection to the
/// provider. The relay owns the stream and disposes it.
/// </summary>
public sealed class LoopbackRelay : IDisposable
{
    /// <summary>Some two minutes of an HD channel.</summary>
    private const int DefaultCapacity = 96 * 1024 * 1024;

    private readonly Stream _source;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _oneReader = new(1, 1);
    private readonly string _path = "/" + Guid.NewGuid().ToString("N") + ".ts";
    private readonly TimeshiftBuffer _kept;
    private readonly Func<TimeSpan> _clock;
    private readonly object _gate = new();
    private Task? _filling;
    private bool _ended;
    private TaskCompletionSource _more = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _reader;
    private long _position;

    public Uri Url { get; }

    public LoopbackRelay(Stream source, int capacity = DefaultCapacity, Func<TimeSpan>? clock = null)
    {
        _source = source;
        _kept = new TimeshiftBuffer(capacity);
        var watch = Stopwatch.StartNew();
        _clock = clock ?? (() => watch.Elapsed);
        _listener.Start();
        Url = new Uri($"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{_path}");
        _ = AcceptAsync();
    }

    /// <summary>
    /// Winds back (negative) or forward. The player has to ask for the address again to see it. Returns how far behind
    /// live that will be.
    /// </summary>
    /// <param name="playerDelay">How far the picture runs behind what the player has been sent.</param>
    public TimeSpan Jump(TimeSpan by, TimeSpan playerDelay)
    {
        lock (_gate)
        {
            var now = _clock();
            var target = _kept.TimeAt(_position) - playerDelay + by;
            var toLive = by > TimeSpan.Zero && target >= now - playerDelay;
            if (target > now - playerDelay) target = now - playerDelay; // live is as far forward as there is
            _position = _kept.PositionAt(target);
            _reader?.Cancel(); // whoever is reading is at the old place
            _reader = null;
            var behind = now - playerDelay - _kept.TimeAt(_position);
            // Live starts at the last full picture, which may be a few seconds old: that is still live.
            return !toLive && behind > TimeSpan.Zero ? behind : TimeSpan.Zero;
        }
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

    /// <summary>Reads the source all the time, whether or not the player is keeping up, so that pausing loses nothing.</summary>
    private async Task FillAsync()
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var read = await _source.ReadAsync(buffer, _cts.Token).ConfigureAwait(false);
                if (read <= 0) break;
                _kept.Add(buffer.AsSpan(0, read), _clock());
                Wake();
            }
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or SocketException or OperationCanceledException or ObjectDisposedException) { }
        finally { lock (_gate) _ended = true; Wake(); }
    }

    private void Wake()
    {
        TaskCompletionSource waiting;
        lock (_gate) { waiting = _more; _more = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        waiting.TrySetResult();
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var socket = client.GetStream();
            using var reader = new StreamReader(socket, Encoding.ASCII, false, 1024, leaveOpen: true);
            var request = (await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false))?.Split(' ');
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false))) { }
            if (request is not [_, var path, ..] || path != _path) { await ReplyAsync(socket, "404 Not Found", _cts.Token).ConfigureAwait(false); return; }

            // One reader at a time; a jump dismisses the current one.
            using var mine = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            var ct = mine.Token;
            await _oneReader.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                lock (_gate) { _reader = mine; _filling ??= Task.Run(FillAsync); }
                var buffer = new byte[64 * 1024];
                var started = false;
                while (true)
                {
                    Task more;
                    int read;
                    lock (_gate)
                    {
                        ct.ThrowIfCancellationRequested();
                        more = _more.Task;
                        if (_position < _kept.Start) _position = _kept.Start; // paused for longer than is kept
                        read = _kept.Read(_position, buffer);
                        if (read == 0 && _ended) break;
                    }
                    if (read == 0) { await more.WaitAsync(ct).ConfigureAwait(false); continue; }
                    if (!started) await socket.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n"u8.ToArray(), ct).ConfigureAwait(false);
                    started = true;
                    await socket.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    lock (_gate) if (!ct.IsCancellationRequested) _position += read;
                }
                if (!started) await ReplyAsync(socket, "502 Bad Gateway", ct).ConfigureAwait(false);
            }
            finally
            {
                lock (_gate) if (_reader == mine) _reader = null;
                _oneReader.Release();
            }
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
