using Tellie.Core.Video;
using Xunit;

namespace Tellie.Tests;

public sealed class SoftRampTests
{
    [Fact]
    public void Runs_from_one_strength_to_the_other_between_the_two_places()
    {
        var stops = SoftRamp.Stops(0.6, 1, 0, 1);
        Assert.Equal((0.6, 0), (stops[0].At, stops[0].Alpha));
        Assert.Equal((1, 1), (stops[^1].At, stops[^1].Alpha));
        var middle = stops[stops.Length / 2];
        Assert.Equal(0.8, middle.At, 6);
        Assert.Equal(0.5, middle.Alpha, 6);
    }

    /// <summary>A ramp that starts or stops abruptly shows as a line there: at each end it barely changes at all.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void Starts_and_stops_gently(double from, double to)
    {
        var stops = SoftRamp.Stops(0, 0.45, from, to);
        var even = 1.0 / (stops.Length - 1); // what each step of a straight ramp would be
        Assert.True(Math.Abs(stops[1].Alpha - from) < even / 10);
        Assert.True(Math.Abs(stops[^2].Alpha - to) < even / 10);
        for (var i = 1; i < stops.Length; i++) Assert.True((stops[i].Alpha - stops[i - 1].Alpha) * (to - from) > 0, "never turns back");
    }
}
