using System.Text;
using Tellie.Core.Models;
using Tellie.Core.Parsing;

namespace Tellie.Tests;

public class M3uParserTests
{
    private const string Sample = """
        #EXTM3U url-tvg="http://epg.example/guide.xml.gz,http://epg2.example/g.xml"
        #EXTINF:-1 tvg-id="bbc1.uk" tvg-name="BBC One HD" tvg-logo="http://l/bbc1.png" tvg-chno="101" group-title="UK, News" catchup="default" catchup-days="3",BBC One HD
        http://p.example/live/u/p/1.ts
        #EXTINF:-1 tvg-id="drm.1" group-title="Premium",DRM Channel
        #KODIPROP:inputstream.adaptive.license_type=com.widevine.alpha
        #KODIPROP:inputstream.adaptive.license_key=https://lic.example/k
        http://p.example/drm.mpd
        #EXTINF:-1 group-title="Films" tvg-logo="http://l/f.png",A Film
        http://p.example/movie/u/p/77.mkv
        #EXTINF:-1 group-title="Shows",A Show
        http://p.example/series/u/p/88.mp4
        http://orphan.example/no-extinf.ts
        """;

    private static string Entry(string group, string url, string? id = null) =>
        $"#EXTINF:-1{(id == null ? "" : $" tvg-id=\"{id}\"")} group-title=\"{group}\",BBC One\n{url}\n";

    [Fact]
    public async Task A_channel_listed_in_two_categories_is_in_both()
    {
        const string url = "http://h/live/1.ts";
        var r = await M3uParser.ParseAsync("#EXTM3U\n" + Entry("UK", url) + Entry("UK", url) + Entry("Favourites", url) + Entry("Favourites", url));
        // The same pair twice is one channel; the first listing keeps the plain address, and so the person's favourites.
        Assert.Equal(new[] { (url, "UK"), (url + "#in=Favourites", "Favourites") },
            r.Channels.Select(c => (c.RemoteId, c.CategoryRemoteId!)).Distinct());
        Assert.All(r.Channels, c => Assert.Equal(url, c.StreamUrl));
    }

    [Fact]
    public async Task With_a_guide_id_the_ids_already_in_use_stay_as_they_were()
    {
        const string url = "http://h/live/1.ts";
        var r = await M3uParser.ParseAsync("#EXTM3U\n" + Entry("A", url, "bbc1") + Entry("B", url, "bbc1") + Entry("C", url, "bbc1"));
        Assert.Equal(new[] { "bbc1", url, url + "#in=C" }, r.Channels.Select(c => c.RemoteId));
    }

    [Fact]
    public async Task A_list_of_sixty_thousand_channels_reads_in_seconds()
    {
        var text = new System.Text.StringBuilder("#EXTM3U\n");
        for (var i = 0; i < 60_000; i++) text.Append($"#EXTINF:-1 tvg-id=\"c{i}.uk\" group-title=\"G{i % 200}\",Channel {i}\nhttp://h.example/live/{i}.ts\n");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var r = await M3uParser.ParseAsync(text.ToString());
        Assert.Equal(60_000, r.Channels.Count);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task Parses_channels_attributes_and_commas_inside_quotes()
    {
        var r = await M3uParser.ParseAsync(Sample);
        var bbc = r.Channels.First(c => c.TvgId == "bbc1.uk");
        Assert.Equal("BBC One HD", bbc.Name);
        Assert.Equal(101, bbc.Number);
        Assert.Equal("UK, News", bbc.CategoryRemoteId);
        Assert.Equal("http://l/bbc1.png", bbc.Logo);
        Assert.Equal(3, bbc.ArchiveDays);
        Assert.StartsWith("default|", bbc.CatchupSource);
    }

    [Fact]
    public async Task Reads_header_epg_urls_and_drm_lines()
    {
        var r = await M3uParser.ParseAsync(Sample);
        Assert.Equal(2, r.EpgUrls.Count);
        var drm = r.Channels.First(c => c.TvgId == "drm.1");
        Assert.True(drm.IsDrm);
        Assert.Equal("com.widevine.alpha", drm.DrmType);
        Assert.Equal("https://lic.example/k", drm.DrmKey);
    }

    [Fact]
    public async Task The_episodes_of_one_show_make_one_series_under_the_ids_Android_uses()
    {
        var r = await M3uParser.ParseAsync("""
            #EXTM3U
            #EXTINF:-1 group-title="Shows",Harbour Lights - S01E02
            http://h.example/series/u/p/12.mkv
            #EXTINF:-1 group-title="Shows",Harbour Lights - S01E01
            http://h.example/series/u/p/11.mkv|User-Agent=Box
            #EXTINF:-1 group-title="Shows",US | Night Desk S02E01
            http://h.example/files/night.mp4
            #EXTINF:-1 group-title="Films",The Long Tide
            http://h.example/files/tide.mp4?t=1
            """);
        Assert.Equal(new[] { "series:harbour lights", "series:us | night desk" }, r.Series.Select(s => s.RemoteId));
        Assert.Equal("Harbour Lights", r.Series[0].Name);
        Assert.Equal(new[] { (1, 1, "http://h.example/series/u/p/11.mkv"), (1, 2, "http://h.example/series/u/p/12.mkv") },
            r.Episodes["series:harbour lights"].Select(e => (e.Season, e.Number, e.RemoteId)));
        Assert.Equal("The Long Tide", Assert.Single(r.Movies).Name);
        Assert.Empty(r.Channels);
    }

    [Fact]
    public async Task Splits_movies_and_series_and_ignores_urls_without_extinf()
    {
        var r = await M3uParser.ParseAsync(Sample);
        Assert.Single(r.Movies);
        Assert.Single(r.Series);
        Assert.Equal(2, r.Channels.Count);
        Assert.DoesNotContain(r.Channels, c => c.StreamUrl.Contains("orphan"));
        Assert.Contains(r.Categories, c => c.Kind == Kind.Movie && c.Name == "Films");
    }
}

public class XmltvParserTests
{
    private const string Xml = """
        <?xml version="1.0" encoding="UTF-8"?>
        <tv>
          <channel id="bbc1.uk"><display-name>BBC One</display-name><display-name>BBC 1</display-name><icon src="http://i/bbc1.png"/></channel>
          <channel id="itv.uk"><display-name>ITV</display-name></channel>
          <programme start="20250101180000 +0000" stop="20250101190000 +0000" channel="bbc1.uk">
            <title lang="en">News</title><desc>The news.</desc><episode-num system="onscreen">S1E2</episode-num>
            <icon src="http://i/n.png"/><rating system="BBFC"><value>PG</value></rating>
          </programme>
          <programme start="20250101190000 +0100" stop="20250101200000 +0100" channel="bbc1.uk"><title>Second</title></programme>
          <programme start="20250101190000 +0000" stop="20250101200000 +0000" channel="itv.uk"><title>No desc</title><category>X</category></programme>
          <programme start="20250101200000 +0000" channel="itv.uk"><title>No stop</title></programme>
          <programme start="bad" channel="itv.uk"><title>Bad time</title></programme>
        </tv>
        """;

    private static (List<EpgChannel>, List<Programme>) Run(XmltvParser.Options? o = null)
    {
        var ch = new List<EpgChannel>(); var pr = new List<Programme>();
        XmltvParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(Xml)), ch.Add, pr.Add, o);
        return (ch, pr);
    }

    [Fact]
    public void Reads_channels_with_several_display_names()
    {
        var (ch, _) = Run();
        Assert.Equal(3, ch.Count);
        Assert.Contains(ch, c => c.XmltvId == "bbc1.uk" && c.DisplayName == "BBC 1" && c.Icon == "http://i/bbc1.png");
        Assert.Contains(ch, c => c.XmltvId == "itv.uk");
    }

    [Fact]
    public void Reads_every_programme_without_skipping_siblings()
    {
        var (_, pr) = Run();
        // Regression: ReadElementContentAsString advances the reader; a naive loop dropped the node after it.
        Assert.Equal(4, pr.Count);
        var news = pr.First(p => p.Title == "News");
        Assert.Equal("The news.", news.Desc);
        Assert.Equal("S1E2", news.EpisodeNum);
        Assert.Equal("http://i/n.png", news.Icon);
        Assert.Equal(8, news.AgeRating);
        Assert.Equal(DateTimeOffset.Parse("2025-01-01T18:00:00Z").ToUnixTimeMilliseconds(), news.Start);
    }

    [Fact]
    public void Applies_time_zone_and_defaults_missing_stop_to_30_minutes()
    {
        var (_, pr) = Run();
        var second = pr.First(p => p.Title == "Second");
        Assert.Equal(DateTimeOffset.Parse("2025-01-01T18:00:00Z").ToUnixTimeMilliseconds(), second.Start); // 19:00 +0100
        var noStop = pr.First(p => p.Title == "No stop");
        Assert.Equal(30 * 60_000, noStop.Stop - noStop.Start);
        Assert.DoesNotContain(pr, p => p.Title == "Bad time");
    }

    [Fact]
    public void Drops_programmes_outside_the_keep_window_and_applies_offset()
    {
        // With +60 min: News 19:00-20:00 and Second 19:00-20:00 end before 20:30 and are dropped; the ITV ones are kept.
        var o = new XmltvParser.Options(KeepFrom: DateTimeOffset.Parse("2025-01-01T20:30:00Z"), OffsetMinutes: 60);
        var (_, pr) = Run(o);
        Assert.DoesNotContain(pr, p => p.Title == "News");
        var itv = pr.First(p => p.Title == "No desc");
        Assert.Equal(DateTimeOffset.Parse("2025-01-01T20:00:00Z").ToUnixTimeMilliseconds(), itv.Start);
    }

    [Theory]
    [InlineData("<tv><programme start=\"20250101180000 +0000\" channel=\"a\"><title>X")]
    [InlineData("<tv><channel id=\"a\"><display-name>X")]
    [InlineData("<tv><programme start=\"20250101180000 +0000\" channel=\"a\"><title>Ok</title></programme><programme start=\"2025")]
    [InlineData("not xml at all")]
    public void Truncated_or_malformed_xml_throws_instead_of_looping_forever(string xml)
    {
        // Regression: after an XML error ReadState is Error and EOF stays false, which made a loop spin forever.
        var task = Task.Run(() => XmltvParser.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)), _ => { }, _ => { }));
        var finished = Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10))).GetAwaiter().GetResult() == task;
        Assert.True(finished, "parser did not return");
        Assert.IsAssignableFrom<System.Xml.XmlException>(task.Exception!.InnerException);
    }

    [Theory]
    [InlineData("20250101180000 +0000", "2025-01-01T18:00:00Z")]
    [InlineData("20250101180000 -0500", "2025-01-01T23:00:00Z")]
    [InlineData("20250101180000", "2025-01-01T18:00:00Z")]
    [InlineData("202501011800", "2025-01-01T18:00:00Z")]
    public void ParseTime_handles_common_forms(string input, string expectedUtc) =>
        Assert.Equal(DateTimeOffset.Parse(expectedUtc), XmltvParser.ParseTime(input));

    [Fact]
    public void ParseTime_rejects_garbage() => Assert.Null(XmltvParser.ParseTime("soon"));

    [Theory]
    [InlineData("PG", 8)] [InlineData("TV-MA", 18)] [InlineData("12A", 12)] [InlineData("U", 0)] [InlineData("wat", null)]
    public void AgeFromRating_maps_known_labels(string v, int? expected) => Assert.Equal(expected, XmltvParser.AgeFromRating(v));
}
