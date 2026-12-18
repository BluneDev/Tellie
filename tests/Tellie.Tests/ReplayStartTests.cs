using Tellie.Playback;
using Xunit;

namespace Tellie.Tests;

/// <summary>
/// Winding back must start on a full picture. Started between two, the graphics card's decoder fails and the picture
/// stutters and freezes.
/// </summary>
public class ReplayStartTests
{
    private const int Packet = 188;
    private static TimeSpan At(int seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>A transport packet. Payload beyond what is given is filled with 0xFF.</summary>
    private static byte[] Make(int pid, bool start = false, bool randomAccess = false, params byte[] payload)
    {
        var p = Enumerable.Repeat((byte)0xFF, Packet).ToArray();
        p[0] = 0x47;
        p[1] = (byte)((start ? 0x40 : 0) | pid >> 8);
        p[2] = (byte)pid;
        var at = 4;
        if (randomAccess) { p[3] = 0x30; p[4] = 1; p[5] = 0x40; at = 6; }
        else p[3] = 0x10;
        payload.CopyTo(p, at);
        return p;
    }

    private static byte[] Tables => Make(0, start: true);
    private static byte[] Keyframe => Make(256, start: true, randomAccess: true, 0, 0, 1, 0xE0, 0, 0);
    private static byte[] Between => Make(256, start: true, payload: new byte[] { 0, 0, 1, 0xE0, 0, 0 });
    private static byte[] Sound => Make(257, start: true, randomAccess: true, 0, 0, 1, 0xC0, 0, 0); // every audio frame says so

    /// <summary>One piece a second.</summary>
    private static TimeshiftBuffer Seconds(params byte[][][] pieces)
    {
        var b = new TimeshiftBuffer(1 << 20);
        for (var n = 0; n < pieces.Length; n++) b.Add(pieces[n].SelectMany(x => x).ToArray(), At(n));
        return b;
    }

    [Fact]
    public void Starts_at_the_tables_before_the_last_full_picture()
    {
        var b = Seconds(
            new[] { Tables, Keyframe },
            new[] { Between, Tables, Keyframe }, // packets 2, 3, 4
            new[] { Between, Sound },
            new[] { Between, Between });

        Assert.Equal(3 * Packet, b.PositionAt(At(3)));
    }

    [Fact]
    public void Finds_a_full_picture_that_is_not_marked_as_one()
    {
        var unmarked = Make(256, start: true, payload: new byte[] { 0, 0, 1, 0xE0, 0, 0, 0x80, 0, 0, 0, 0, 1, 9, 0xF0, 0, 0, 0, 1, 0x67 });
        var b = Seconds(new[] { Tables, Between }, new[] { Between, Tables, unmarked }, new[] { Between, Between });

        Assert.Equal(3 * Packet, b.PositionAt(At(2)));
    }

    [Fact]
    public void Packets_need_not_line_up_with_the_start_of_the_stream()
    {
        var b = new TimeshiftBuffer(1 << 20); // as after reconnecting part way through a packet
        b.Add(new byte[100].Concat(Tables).Concat(Keyframe).Concat(Between).ToArray(), At(0));
        b.Add(Between.Concat(Between).Concat(Between).ToArray(), At(1));

        Assert.Equal(100, b.PositionAt(At(1)));
    }

    [Fact]
    public void Without_any_full_picture_it_starts_where_it_was_asked()
    {
        var b = Seconds(new[] { Between, Between }, new[] { Between, Between });

        Assert.Equal(2 * Packet, b.PositionAt(At(1)));
    }

    [Fact]
    public async Task Going_to_live_counts_as_live_however_far_back_the_last_full_picture_was()
    {
        var now = At(0);
        var stream = new[] { Tables, Keyframe, Between, Between, Between }.SelectMany(x => x).ToArray();
        var source = new Trickle(stream, () => now += At(10));
        using var relay = new LoopbackRelay(source, clock: () => now);
        using var http = new HttpClient();
        await http.GetByteArrayAsync(relay.Url);

        Assert.Equal(TimeSpan.Zero, relay.Jump(At(86_400), playerDelay: At(1)));
    }

    /// <summary>Hands over a packet per read, noting the time each arrives.</summary>
    private sealed class Trickle(byte[] data, Action arrived) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var next = buffer[..Math.Min(Packet, buffer.Length)];
            if (Position < Length) arrived();
            return new ValueTask<int>(Read(next.Span));
        }
    }
}
