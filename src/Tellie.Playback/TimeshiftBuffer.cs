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

    /// <summary>How far back to look for a full picture: more than the longest gap between two on any channel.</summary>
    private const int Look = 16 * 1024 * 1024;

    /// <summary>
    /// Where to start to replay from a time: no earlier than what is still held, and on a full picture. A decoder
    /// started between two fails, and the picture stutters and freezes.
    /// </summary>
    public long PositionAt(TimeSpan time)
    {
        lock (_gate)
        {
            if (_chunks.Count == 0) return _end;
            var i = _chunks.Count - 1;
            while (i > 0 && _chunks[i].At > time) i--;
            var wanted = Math.Max(_chunks[i].Start, _chunks[0].Start);
            var until = _chunks[i].Start + _chunks[i].Data.Length;
            var entry = EntryBefore(Math.Max(_chunks[0].Start, wanted - Look), until, wanted);
            if (entry >= 0) return entry;

            var at = _chunks[i].Start / Packet * Packet; // nothing to recognise: a packet's start will have to do
            return at >= _chunks[0].Start ? at : (_chunks[0].Start + Packet - 1) / Packet * Packet;
        }
    }

    /// <summary>
    /// The last place at or before <paramref name="wanted"/> a player can start cleanly: a full picture, or the tables
    /// that say what is in the stream when they come just ahead of it. Failing that, the first one after, up to
    /// <paramref name="until"/>. Negative when there is none.
    /// </summary>
    private long EntryBefore(long from, long until, long wanted)
    {
        var window = new byte[until - from];
        for (var i = IndexOf(from); i < _chunks.Count && _chunks[i].Start < until; i++)
        {
            var chunk = _chunks[i];
            var skip = (int)Math.Max(0, from - chunk.Start);
            var count = (int)Math.Min(chunk.Data.Length - skip, until - (chunk.Start + skip));
            chunk.Data.AsSpan(skip, count).CopyTo(window.AsSpan((int)(chunk.Start + skip - from)));
        }

        long best = -1;
        var tables = -1;
        var at = 0;
        while (at + Packet <= window.Length)
        {
            // Lost the packets' step (the first look, or a reconnection): find two starts a packet apart.
            if (window[at] != 0x47 || at + Packet < window.Length && window[at + Packet] != 0x47) { at++; continue; }

            var packet = window.AsSpan(at, Packet);
            var pid = (packet[1] & 0x1F) << 8 | packet[2];
            if (pid == 0) tables = at;
            else if (IsFullPicture(packet))
            {
                var entry = from + (tables >= 0 ? tables : at);
                tables = -1; // used: the next picture needs its own
                if (entry > wanted) return best >= 0 ? best : entry;
                best = entry;
            }
            at += Packet;
        }
        return best;
    }

    /// <summary>Whether a packet begins a picture that stands on its own.</summary>
    private static bool IsFullPicture(ReadOnlySpan<byte> packet)
    {
        if ((packet[1] & 0x40) == 0 || (packet[3] & 0x10) == 0) return false; // nothing starts here
        var adaptation = (packet[3] & 0x20) != 0;
        var start = adaptation ? 5 + packet[4] : 4;
        if (start + 4 > packet.Length) return false;
        var payload = packet[start..];
        // Video only: every frame of sound stands on its own, and says so.
        if (payload is not [0, 0, 1, >= 0xE0 and <= 0xEF, ..]) return false;
        if (adaptation && packet[4] > 0 && (packet[5] & 0x40) != 0) return true;

        // Not every provider marks them, so look for what H.264 and HEVC send ahead of a full picture.
        for (var i = 4; i + 3 < payload.Length; i++)
            if (payload[i] == 0 && payload[i + 1] == 0 && payload[i + 2] == 1)
            {
                var unit = payload[i + 3];
                if (unit is 0x67 or 0x27 or 0x40) return true;
            }
        return false;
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
