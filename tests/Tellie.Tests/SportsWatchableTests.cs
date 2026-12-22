using Tellie.Core.Sports;
using Xunit;

namespace Tellie.Tests;

public class SportsWatchableTests
{
    [Theory]
    [InlineData("Sky Sports Main Event", "UK | Sport", true)]
    [InlineData("talkSPORT Radio", null, false)]
    [InlineData("BBC 5 Live", "UK | RADIO", false)]
    [InlineData("ENDED | Arsenal v Chelsea", "PPV", false)]
    [InlineData("Extended Highlights", null, true)]
    public void Radio_and_ended_channels_are_left_out(string channel, string? category, bool expected) =>
        Assert.Equal(expected, SportsChannelMatcher.Watchable(channel, category));
}
