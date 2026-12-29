using Tellie.Core.Playback;

namespace Tellie.Tests;

/// <summary>The number shown over the picture while back or forward is pressed again and again.</summary>
public class SkipTallyTests
{
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private SkipTally Tally() => new(() => _now, TimeSpan.FromSeconds(2.5));
    private int After(SkipTally tally, double seconds, int step) { _now = _now.AddSeconds(seconds); return tally.Add(step); }

    [Fact]
    public void Quick_presses_add_up()
    {
        var tally = Tally();
        Assert.Equal(10, tally.Add(10));
        Assert.Equal(20, After(tally, 0.3, 10));
        Assert.Equal(30, After(tally, 2, 10)); // each press starts the wait again
    }

    [Fact]
    public void Back_adds_up_too()
    {
        var tally = Tally();
        Assert.Equal(-10, tally.Add(-10));
        Assert.Equal(-20, After(tally, 0.3, -10));
    }

    [Fact]
    public void A_press_after_the_number_has_gone_starts_again()
    {
        var tally = Tally();
        tally.Add(10);
        Assert.Equal(10, After(tally, 3, 10));
    }

    [Fact]
    public void Turning_round_starts_again()
    {
        var tally = Tally();
        tally.Add(10);
        tally.Add(10);
        Assert.Equal(-10, After(tally, 0.3, -10));
        Assert.Equal(10, After(tally, 0.3, 10));
    }
}
