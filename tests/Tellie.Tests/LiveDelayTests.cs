using Tellie.Playback;
using Xunit;

namespace Tellie.Tests;

/// <summary>Whether live TV is behind, which is when the button back to live is offered.</summary>
public class LiveDelayTests
{
    private static TimeSpan Seconds(int n) => TimeSpan.FromSeconds(n);

    [Fact]
    public void A_channel_just_switched_to_is_live() => Assert.False(new LiveDelay().Behind);

    [Fact]
    public void Pausing_leaves_it_behind()
    {
        var delay = new LiveDelay();
        delay.Paused();
        Assert.True(delay.Behind);
    }

    [Fact]
    public void Winding_back_leaves_it_behind()
    {
        var delay = new LiveDelay();
        delay.Moved(Seconds(20));
        Assert.True(delay.Behind);
    }

    [Fact]
    public void Coming_back_to_within_a_few_seconds_is_live_again()
    {
        var delay = new LiveDelay();
        delay.Moved(Seconds(20));
        delay.Moved(Seconds(1));
        Assert.False(delay.Behind);
    }

    [Fact]
    public void Another_stream_starts_live()
    {
        var delay = new LiveDelay();
        delay.Paused();
        delay.Reset();
        Assert.False(delay.Behind);
    }
}
