using System.Text;
using Tellie.Playback;
using Xunit;

namespace Tellie.Tests;

/// <summary>The last stretch of a live stream is kept, so it can be wound back.</summary>
public class TimeshiftTests
{
    private const int Packet = 188;
    private static TimeSpan At(int seconds) => TimeSpan.FromSeconds(seconds);
    private static byte[] Second(int n) => Enumerable.Repeat((byte)n, Packet * 2).ToArray();

    private static TimeshiftBuffer Seconds(int count, int capacity = 1 << 20)
    {
        var b = new TimeshiftBuffer(capacity);
        for (var n = 0; n < count; n++) b.Add(Second(n), At(n));
        return b;
    }

    private static byte ByteAt(TimeshiftBuffer b, long position)
    {
        var one = new byte[1];
        Assert.Equal(1, b.Read(position, one));
        return one[0];
    }

    [Fact]
    public void Gives_back_what_arrived_at_a_time()
    {
        var b = Seconds(10);
        var from = b.PositionAt(At(4));
        Assert.Equal(4, ByteAt(b, from));
        Assert.Equal(At(4), b.TimeAt(from));
        Assert.Equal(0, from % Packet); // the player needs to start on a packet
    }

    [Fact]
    public void Lets_go_of_the_oldest_when_full()
    {
        var b = Seconds(10, capacity: Packet * 2 * 3);
        Assert.Equal(b.End - Packet * 2 * 3, b.Start);
        Assert.Equal(7, ByteAt(b, b.PositionAt(At(0)))); // further back than it goes: the oldest kept
        Assert.Equal(0, b.Read(b.End, new byte[10]));
    }

    [Fact]
    public async Task Winding_back_replays_and_says_how_far_behind_live_it_is()
    {
        var now = At(0);
        var text = string.Concat(Enumerable.Range(0, 5).Select(n => new string((char)('a' + n), Packet)));
        var source = new Trickle(text, Packet, () => now += At(10)); // a packet every ten seconds
        using var relay = new LoopbackRelay(source, clock: () => now);
        using var http = new HttpClient();
        Assert.Equal(text, await http.GetStringAsync(relay.Url));

        var behind = relay.Jump(At(-20), playerDelay: At(0));

        Assert.Equal(At(20), behind);
        Assert.Equal(text[(2 * Packet)..], await http.GetStringAsync(relay.Url));
    }

    /// <summary>Hands over one piece per read, noting the time each arrives.</summary>
    private sealed class Trickle(string text, int piece, Action arrived) : MemoryStream(Encoding.ASCII.GetBytes(text))
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var next = buffer[..Math.Min(piece, buffer.Length)];
            if (Position < Length) arrived();
            return new ValueTask<int>(Read(next.Span));
        }
    }
}
