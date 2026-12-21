using Tellie.App.Infrastructure;

namespace Tellie.Tests;

public class PlayTimeTextTests
{
    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(5_000, "0:05")]
    [InlineData(725_000, "12:05")]
    [InlineData(5_400_000, "1:30:00")]
    [InlineData(-1, "0:00")]
    public void A_time_shows_minutes_and_seconds_and_hours_only_when_needed(long ms, string expected) =>
        Assert.Equal(expected, PlayTimeText.Format(ms));

    [Theory]
    [InlineData(0.0, 600_000, 0)]
    [InlineData(0.5, 600_000, 300_000)]
    [InlineData(1.0, 600_000, 600_000)]
    [InlineData(1.7, 600_000, 600_000)]
    [InlineData(-0.2, 600_000, 0)]
    public void A_place_on_the_seek_bar_becomes_a_time_within_the_length(double fraction, long length, long expected) =>
        Assert.Equal(expected, PlayTimeText.AtFraction(fraction, length));
}
