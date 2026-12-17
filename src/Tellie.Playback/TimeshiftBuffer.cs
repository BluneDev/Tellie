namespace Tellie.Playback;

/// <summary>
/// The last stretch of a live stream, held in memory so that it can be wound back. Positions count bytes from the start
/// of the stream; the oldest are dropped once it holds <c>capacity</c> bytes. Safe to fill and read at the same time.
/// </summary>
public sealed class TimeshiftBuffer(int capacity)
{
    private const int Packet = 188; // MPEG-TS: a player picks a stream up cleanly only at the start of one

    private readonly record struct Chunk(long Start, byte[] Data, TimeSpan At);

    private readonly List<Chunk> _chunks = new();
    private readonly object _gate = new();
    private long _held, _end;

    public long Start { get { lock (_gate) return _chunks.Count > 0 ? _chunks[0].Start : _end; } }
    public long End { get { lock (_gate) return _end; } }

    public void Add(ReadOnlySpan<byte> data, TimeSpan at)
    {
        lock (_gate)
        {
            _chunks.Add(new Chunk(_end, data.ToArray(), at));
            _end += data.Length;
            _held += data.Length;
            var drop = 0;
            while (_held > capacity && drop < _chunks.Count - 1) _held -= _chunks[drop++].Data.Length;
            _chunks.RemoveRange(0, drop);
        }
    }

    /// <summary>Copies from a position, up to the end of the piece it arrived in. Nothing if that has not arrived yet.</summary>
    public int Read(long position, Span<byte> into)
    {
        lock (_gate)
        {
            if (position >= _end || _chunks.Count == 0 || position < _chunks[0].Start) return 0;
            var chunk = _chunks[IndexOf(position)];
            var from = (int)(position - chunk.Start);
            var count = Math.Min(into.Length, chunk.Data.Length - from);
            chunk.Data.AsSpan(from, count).CopyTo(into);
            return count;
        }
    }

    /// <summary>When the byte at a position arrived.</summary>
    public TimeSpan TimeAt(long position)
    {
        lock (_gate) return _chunks.Count == 0 ? TimeSpan.Zero : _chunks[IndexOf(position)].At;
    }

    /// <summary>Where to start to replay from a time: no earlier than what is still held.</summary>
    public long PositionAt(TimeSpan time)
    {
        lock (_gate)
        {
            if (_chunks.Count == 0) return _end;
            var i = _chunks.Count - 1;
            while (i > 0 && _chunks[i].At > time) i--;
            var at = _chunks[i].Start / Packet * Packet;
            return at >= _chunks[0].Start ? at : (_chunks[0].Start + Packet - 1) / Packet * Packet;
        }
    }

    private int IndexOf(long position)
    {
        int low = 0, high = _chunks.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_chunks[middle].Start <= position) low = middle;
            else high = middle - 1;
        }
        return low;
    }
}
