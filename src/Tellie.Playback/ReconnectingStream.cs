using Microsoft.Extensions.Logging;

namespace Tellie.Playback;

public sealed class ReconnectOptions
{
    /// <summary>No bytes for this long counts as a stalled connection.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(12);
    /// <summary>Reconnects in a row that bring nothing new before giving up (the stream then ends).</summary>
    public int MaxIdleReconnects { get; init; } = 8;
    /// <summary>How much of a new connection is searched for the bytes already passed on.</summary>
    public int OverlapWindowBytes { get; init; } = 4 * 1024 * 1024;
    public TimeSpan OverlapTimeout { get; init; } = TimeSpan.FromSeconds(4);
    /// <summary>How many of the last bytes passed on are used to find where a new connection catches up (10 TS packets).</summary>
    public int NeedleBytes { get; init; } = 1880;
    public TimeSpan Backoff { get; init; } = TimeSpan.FromMilliseconds(250);
}

/// <summary>
/// A live MPEG-TS stream that keeps going when the provider ends or stalls the connection. Some providers serve live TV
/// as segments over one connection and close it after a while; a player sees that as the end of the stream.
/// Here a closed or stalled connection is reopened at once, and the new connection's start, which repeats video already
/// passed on, is skipped by finding the last bytes passed on. If they are not found the new data is passed on as it
/// comes: better a repeat than a gap. Blocking reads, for LibVLC's stream callbacks and the recorder.
/// </summary>
public sealed class ReconnectingStream : Stream
{
    public delegate Task<Stream> Opener(CancellationToken ct);

    private readonly Opener _open;
    private readonly ReconnectOptions _o;
    private readonly ILogger? _log;
    private readonly CancellationTokenSource _cts = new();
    private Stream? _cur;
    private byte[] _tail = Array.Empty<byte>();
    private byte[]? _pending;
    private int _pendingPos;
    private int _idle;
    private bool _everDelivered;
    public int Reconnects { get; private set; }
    public long BytesDelivered { get; private set; }

    public ReconnectingStream(Opener opener, ReconnectOptions? options = null, ILogger? log = null)
    { _open = opener; _o = options ?? new ReconnectOptions(); _log = log; }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => BytesDelivered; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (buffer.Length == 0) return 0;
        using var link = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        while (!link.IsCancellationRequested)
        {
            if (_pending != null)
            {
                var n = Math.Min(buffer.Length, _pending.Length - _pendingPos);
                _pending.AsSpan(_pendingPos, n).CopyTo(buffer.Span);
                _pendingPos += n;
                if (_pendingPos >= _pending.Length) _pending = null;
                return Delivered(buffer.Span[..n]);
            }
            try
            {
                if (_cur == null)
                {
                    _cur = await _open(link.Token).ConfigureAwait(false);
                    // We may have been disposed while the provider was answering: close it, or it stays open.
                    if (_cts.IsCancellationRequested) { _cur.Dispose(); _cur = null; break; }
                    if (_everDelivered) await SkipOverlapAsync(link.Token).ConfigureAwait(false);
                    if (_pending != null) continue;
                }
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(link.Token);
                stall.CancelAfter(_o.StallTimeout);
                var read = await _cur.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                if (read > 0) return Delivered(buffer.Span[..read]);
                _log?.LogDebug("Live stream ended by the provider; reconnecting");
            }
            catch (OperationCanceledException) when (!link.IsCancellationRequested)
            {
                _log?.LogDebug("Live stream stalled; reconnecting");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break; // disposed while waiting: the stream simply ends
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or ObjectDisposedException)
            {
                if (link.IsCancellationRequested) break;
                _log?.LogDebug(ex, "Live stream read failed; reconnecting");
            }
            // The connection ended, stalled or failed.
            _cur?.Dispose(); _cur = null;
            Reconnects++;
            if (++_idle > _o.MaxIdleReconnects) return 0;
            try { await Task.Delay(TimeSpan.FromMilliseconds(_o.Backoff.TotalMilliseconds * Math.Min(_idle, 8)), link.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        return 0;
    }

    private int Delivered(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return 0;
        // Only bytes that came from a connection count as progress; once data flows again the idle counter resets.
        _idle = 0; _everDelivered = true;
        BytesDelivered += data.Length;
        var keep = _o.NeedleBytes;
        if (data.Length >= keep) _tail = data[^keep..].ToArray();
        else
        {
            var combined = new byte[Math.Min(keep, _tail.Length + data.Length)];
            var fromTail = combined.Length - data.Length;
            if (fromTail > 0) _tail.AsSpan(_tail.Length - fromTail).CopyTo(combined);
            data.CopyTo(combined.AsSpan(Math.Max(0, fromTail)));
            _tail = combined;
        }
        return data.Length;
    }

    /// <summary>Reads the new connection until the last bytes already passed on are found; what follows them becomes pending.</summary>
    private async Task SkipOverlapAsync(CancellationToken ct)
    {
        if (_tail.Length < 188) return;
        var buf = new List<byte>(256 * 1024);
        var chunk = new byte[64 * 1024];
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_o.OverlapTimeout);
        try
        {
            while (buf.Count < _o.OverlapWindowBytes)
            {
                var n = await _cur!.ReadAsync(chunk, limit.Token).ConfigureAwait(false);
                if (n <= 0) break;
                buf.AddRange(chunk.AsSpan(0, n).ToArray());
                var idx = buf.Count >= _tail.Length ? Find(buf, _tail) : -1;
                if (idx >= 0)
                {
                    var from = idx + _tail.Length;
                    if (from < buf.Count) { _pending = buf.GetRange(from, buf.Count - from).ToArray(); _pendingPos = 0; }
                    // else: caught up exactly; the next read brings the new data
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        // Not found: pass on everything read (a repeat is better than a gap).
        if (buf.Count > 0) { _pending = buf.ToArray(); _pendingPos = 0; }
    }

    private static int Find(List<byte> haystack, byte[] needle)
    {
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(haystack);
        return span.IndexOf(needle);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _cts.Cancel(); _cur?.Dispose(); _cur = null; _cts.Dispose(); }
        base.Dispose(disposing);
    }
}
