using System.Net;
using System.Text;
using Tellie.Core.Epg;
using Tellie.Core.Models;
using Tellie.Data.Services;

namespace Tellie.Tests;

/// <summary>Getting a schedule onto as many channels as possible without putting the wrong one on any.</summary>
public class GuideCoverageTests
{
    private const string PlutoId = "5e8db96bccae160007c71eec";
    private const string PlutoStream = "https://jmp2.uk/plu-" + PlutoId + ".m3u8";

    private static Channel Ch(long id, string name, string url = "http://h/1.ts", string? tvgId = null) => new() { Id = id, Name = name, StreamUrl = url, TvgId = tvgId };

    private static EpgChannel Ep(string id, string name, bool empty = false, bool pluto = false, long source = 1) =>
        new() { SourceId = source, XmltvId = id, DisplayName = name, NormalisedName = NameNormaliser.Normalise(name), NoProgrammes = empty, PlutoOnly = pluto };

    [Fact]
    public void An_entry_with_programmes_beats_an_empty_one_of_the_same_name()
    {
        var link = Assert.Single(EpgMatcher.Match(new[] { Ch(1, "Channel 5") }, new long[] { 1 },
            new[] { Ep("Channel.5.uk", "Channel 5", empty: true), Ep("Channel.5.HD.uk", "Channel 5 HD") }));

        Assert.Equal("Channel.5.HD.uk", link.XmltvId);
    }

    [Fact]
    public void A_pluto_channel_is_matched_by_the_id_in_its_address()
    {
        var link = Assert.Single(EpgMatcher.Match(new[] { Ch(1, "Cagney & Lacey", PlutoStream, "CagneyLacey.de@GB") }, new long[] { 1 },
            new[] { Ep(PlutoId, "Called something else", pluto: true) }));

        Assert.Equal(PlutoId, link.XmltvId);
    }

    [Fact]
    public void The_pluto_guide_is_not_put_on_a_channel_from_elsewhere()
    {
        var channels = new[] { Ch(1, "Top Gear", "http://other/top.m3u8"), Ch(2, "Top Gear (1080p)", PlutoStream) };

        var links = EpgMatcher.Match(channels, new long[] { 1 }, new[] { Ep(PlutoId, "Top Gear", pluto: true) });

        Assert.Equal(new long[] { 2 }, links.Select(l => l.ChannelId));
    }

    [Fact]
    public async Task Refreshing_adds_the_pluto_guide_for_pluto_channels_and_links_them()
    {
        using var f = new Fixture();
        f.Settings.Update(s => s.UseOpenSourceGuide = true);
        var pid = await f.AddProvider();
        var data = Fixture.Data("Cagney & Lacey");
        data.Channels[0].StreamUrl = PlutoStream;
        await f.Cat.SaveCatalogueAsync(pid, data);
        var web = new FakeGuide();
        var epg = new EpgService(new HttpClient(web), f.Epg, f.Cat, f.Providers, f.Settings);

        Assert.True(await epg.RefreshAsync(pid), "new guide data should be reported");
        Assert.False(await epg.RefreshAsync(pid), "nothing was due the second time");

        Assert.Equal(EpgService.PlutoGuideUrl, Assert.Single(web.Asked));
        var channel = Assert.Single(await f.Cat.GetAllChannelsAsync(pid));
        var (now, _) = await f.Epg.NowNextAsync(channel.Id, DateTimeOffset.UtcNow);
        Assert.Equal("Now Showing", now?.Title);
    }

    [Theory]
    [InlineData("http://h/1.ts", true)]
    [InlineData(PlutoStream, false)]
    public async Task No_pluto_guide_without_pluto_channels_or_with_open_guides_switched_off(string url, bool openGuides)
    {
        using var f = new Fixture();
        f.Settings.Update(s => s.UseOpenSourceGuide = openGuides);
        var pid = await f.AddProvider();
        var data = Fixture.Data("Cagney & Lacey");
        data.Channels[0].StreamUrl = url;
        await f.Cat.SaveCatalogueAsync(pid, data);
        var web = new FakeGuide();
        var epg = new EpgService(new HttpClient(web), f.Epg, f.Cat, f.Providers, f.Settings);

        await epg.RefreshAsync(pid);

        Assert.DoesNotContain(EpgService.PlutoGuideUrl, web.Asked);
    }

    [Fact]
    public async Task Stored_guide_channels_say_whether_they_have_programmes()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var source = new EpgSource { ProviderId = pid, Url = "http://epg" };
        await f.Epg.SaveSourceAsync(source);
        await f.Epg.ImportAsync(source, new MemoryStream(Encoding.UTF8.GetBytes(FakeGuide.Xml())), new Tellie.Core.Parsing.XmltvParser.Options());

        var stored = (await f.Epg.GetEpgChannelsAsync(new[] { source.Id })).ToDictionary(e => e.XmltvId);

        Assert.False(stored[PlutoId].NoProgrammes);
        Assert.True(stored["empty.uk"].NoProgrammes);
    }

    private sealed class FakeGuide : HttpMessageHandler
    {
        public List<string> Asked { get; } = new();

        public static string Xml()
        {
            static string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyyMMddHHmmss") + " +0000";
            var now = DateTimeOffset.UtcNow;
            return $"""
                <tv><channel id="{PlutoId}"><display-name>Called something else</display-name></channel>
                <channel id="empty.uk"><display-name>Empty</display-name></channel>
                <programme channel="{PlutoId}" start="{At(now.AddMinutes(-30))}" stop="{At(now.AddMinutes(30))}"><title>Now Showing</title></programme></tv>
                """;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Xml()) });
        }
    }
}
