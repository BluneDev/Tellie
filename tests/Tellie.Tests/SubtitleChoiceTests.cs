using Tellie.App.Services;
using Tellie.Playback;
using Xunit;

namespace Tellie.Tests;

public class SubtitleChoiceTests
{
    private static readonly TrackInfo[] Tracks = { new(-1, "Disable"), new(2, "Closed captions 1"), new(3, "Track 2 - [English]") };

    [Theory]
    [InlineData(null, true, "English", -1, 3)]      // switched on in Settings: the preferred language
    [InlineData(null, true, null, -1, 2)]           // or the first there is
    [InlineData(null, false, "English", -1, null)]  // switched off: left alone
    [InlineData("Closed captions 1", false, null, -1, 2)] // chosen in the player: comes back even though Settings has them off
    [InlineData("", true, "English", -1, null)]     // turned Off in the player: stays off
    [InlineData(null, true, null, 3, null)]         // one is showing: nothing to do
    public void Subtitles_that_went_from_the_stream_are_switched_on_again(string? chosen, bool on, string? language, int current, int? select) =>
        Assert.Equal(select, SubtitleChoice.ToSelect(chosen, on, language, Tracks, current));

    [Fact]
    public void Nothing_is_selected_while_the_stream_sends_none() =>
        Assert.Null(SubtitleChoice.ToSelect(null, true, "English", Array.Empty<TrackInfo>(), -1));
}
