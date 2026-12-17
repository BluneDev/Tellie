using Tellie.Playback;

namespace Tellie.Tests;

/// <summary>Only an unbroken stream may be read for LibVLC. A manifest lists other files next to it, which LibVLC can only find from the address.</summary>
public class LiveRoutingTests
{
    [Theory]
    [InlineData("http://host/live/user/pass/12.ts", true)]
    [InlineData("http://host/live/user/pass/12", true)]
    [InlineData("https://host/live/channel.mpd", false)]
    [InlineData("https://host/x=4/i=urn:bbc:pips:service:bbc_three_hd/iptv_hd_abr_v1.mpd?token=abc", false)]
    [InlineData("https://host/live/CHANNEL.MPD", false)]
    [InlineData("https://host/live/playlist.m3u8", false)]
    [InlineData("https://host/live/list.m3u", false)]
    [InlineData("https://host/live/channel.ism/Manifest", false)]
    [InlineData("rtsp://host/12", false)]
    public void Live_addresses_are_routed_by_what_they_point_at(string url, bool throughOurReader) =>
        Assert.Equal(throughOurReader, PlayerService.UsesReconnectingInput(new PlayRequest(url, IsLive: true)));

    [Fact]
    public void Films_and_switched_off_keep_alive_always_go_straight_to_the_engine()
    {
        Assert.False(PlayerService.UsesReconnectingInput(new PlayRequest("http://host/film.ts", IsLive: false)));
        Assert.False(PlayerService.UsesReconnectingInput(new PlayRequest("http://host/12.ts", IsLive: true, KeepLiveConnectionAlive: false)));
    }
}
