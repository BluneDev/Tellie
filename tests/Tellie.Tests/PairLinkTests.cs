using Tellie.Core.Sync;

namespace Tellie.Tests;

/// <summary>What the main box's QR code holds; the Android app reads it (SyncLink in PairLinkTest.kt).</summary>
public class PairLinkTests
{
    [Fact]
    public void The_link_holds_the_address_and_the_boxs_name() =>
        Assert.Equal("tellie://pair?at=192.168.1.10:47810&name=Living%20PC%20%26%20Den", PairLink.For("192.168.1.10:47810", "Living PC & Den"));

    [Fact]
    public void With_no_network_address_there_is_nothing_to_show() =>
        Assert.Null(PairLink.For("this PC:47810", "Living PC"));

    [Fact]
    public void The_code_is_drawn_as_a_picture()
    {
        var png = Tellie.App.Services.PairQr.Png("tellie://pair?at=192.168.1.10:47810&name=PC");
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
    }
}
