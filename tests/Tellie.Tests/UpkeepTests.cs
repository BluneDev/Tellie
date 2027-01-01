using System.Net;
using Dapper;
using Microsoft.Extensions.Logging;
using Tellie.App.Services;
using Tellie.Core.Models;
using Tellie.Data.Services;

namespace Tellie.Tests;

public class UpkeepTests
{
    /// <summary>Serves what each address is given, and notes the order things were asked for.</summary>
    private sealed class Web : HttpMessageHandler
    {
        public Dictionary<string, Func<string>> Hosts = new();
        public List<string> Asked = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var host = r.RequestUri!.Host;
            Asked.Add(host);
            return Task.FromResult(Hosts.TryGetValue(host, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body()) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class Lines : ILogger<EpgService>
    {
        public List<string> Written = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> text) => Written.Add(text(state, ex));
    }

    private sealed class Rig : IDisposable
    {
        public Fixture F = new();
        public Web Web = new();
        public Lines Log = new();
        public EpgService Epg;
        public PlaylistSyncService Sync;
        public ChannelIndex Index;
        public CatalogueUpkeep Upkeep;

        public Rig()
        {
            var http = new HttpClient(Web);
            Epg = new EpgService(http, F.Epg, F.Cat, F.Providers, F.Settings, Log);
            Sync = new PlaylistSyncService(http, F.Providers, F.Cat, F.Search, Epg, F.Settings);
            Index = new ChannelIndex(F.Cat);
            Upkeep = new CatalogueUpkeep(F.Settings, new ProviderCache(F.Providers), Sync, Epg, Index, new ParentalService(F.Settings, F.Cat));
        }

        public Task<long> Add(string name, string host) =>
            F.Providers.SaveAsync(new Provider { Name = name, Type = ProviderType.M3u, Url = $"http://{host}/list.m3u" });

        /// <summary>As if the playlists and/or their guides were last fetched days ago.</summary>
        public void Age(bool playlists, bool guides)
        {
            using var c = F.Db.Open();
            if (playlists) c.Execute("UPDATE provider SET lastSync=1000");
            if (guides) c.Execute("UPDATE epg_source SET lastFetched=1000");
        }

        public async Task<string?> OnNow(long playlist, string channel)
        {
            var c = (await F.Cat.GetAllChannelsAsync(playlist)).Single(x => x.Name == channel);
            return (await F.Epg.NowNextAsync(c.Id, DateTimeOffset.UtcNow)).Now?.Title;
        }

        public void Dispose() => F.Dispose();
    }

    private static string M3u(string guideHost, params string[] ids) =>
        $"#EXTM3U url-tvg=\"http://{guideHost}/guide.xml\"\n" +
        string.Concat(ids.Select(i => $"#EXTINF:-1 tvg-id=\"{i}\" group-title=\"UK\",{i}\nhttp://s/{i}.ts\n"));

    private static string At(int hours) => DateTime.UtcNow.AddHours(hours).ToString("yyyyMMddHHmmss") + " +0000";

    private static string Guide(params string[] ids) =>
        "<tv>" + string.Concat(ids.Select(i => $"<channel id=\"{i}\"><display-name>{i}</display-name></channel>"))
        + string.Concat(ids.Select(i => $"<programme start=\"{At(-1)}\" stop=\"{At(1)}\" channel=\"{i}\"><title>Now on {i}</title></programme>"))
        + "</tv>";

    [Fact]
    public async Task A_saved_playlists_guide_is_fetched_and_shown_before_the_playlists_download()
    {
        using var r = new Rig();
        r.Web.Hosts["m.example"] = () => M3u("g.example", "bbc1");
        r.Web.Hosts["g.example"] = () => Guide("bbc1");
        await r.Add("M", "m.example");
        await r.Upkeep.RunAsync(firstRun: true);
        r.Age(playlists: true, guides: true);
        r.Web.Asked.Clear();
        var shownAfter = new List<string[]>();
        r.Index.GuideChanged += () => shownAfter.Add(r.Web.Asked.ToArray());

        await r.Upkeep.RunAsync(firstRun: true);

        Assert.Equal("g.example", r.Web.Asked.First());
        Assert.DoesNotContain("m.example", shownAfter.First());
    }

    [Fact]
    public async Task A_new_playlist_has_its_guide_by_the_end_of_the_same_pass()
    {
        using var r = new Rig();
        r.Web.Hosts["m.example"] = () => M3u("g.example", "bbc1");
        r.Web.Hosts["g.example"] = () => Guide("bbc1");
        var id = await r.Add("M", "m.example");

        await r.Upkeep.RunAsync(firstRun: true);

        Assert.Equal("Now on bbc1", await r.OnNow(id, "bbc1"));
    }

    [Theory]
    [InlineData(true)]  // the guide is due too, so it has just been fetched when the new channel arrives
    [InlineData(false)] // the guide is not due at all
    public async Task A_channel_a_playlist_update_adds_gets_its_guide_in_the_same_pass(bool guideDue)
    {
        using var r = new Rig();
        var channels = new[] { "bbc1" };
        r.Web.Hosts["m.example"] = () => M3u("g.example", channels);
        r.Web.Hosts["g.example"] = () => Guide("bbc1", "bbc2");
        var id = await r.Add("M", "m.example");
        await r.Upkeep.RunAsync(firstRun: true);
        channels = new[] { "bbc1", "bbc2" };
        r.Age(playlists: true, guides: guideDue);
        var shown = 0;
        r.Index.GuideChanged += () => shown++;

        await r.Upkeep.RunAsync(firstRun: false);

        Assert.Equal("Now on bbc2", await r.OnNow(id, "bbc2"));
        Assert.True(shown > 0);
    }

    [Fact]
    public async Task Each_playlists_guide_is_shown_without_waiting_for_the_next_playlists()
    {
        using var r = new Rig();
        r.Web.Hosts["m.example"] = () => M3u("g.example", "bbc1");
        r.Web.Hosts["n.example"] = () => M3u("h.example", "itv1");
        r.Web.Hosts["g.example"] = () => Guide("bbc1");
        r.Web.Hosts["h.example"] = () => Guide("itv1");
        await r.Add("M", "m.example");
        await r.Add("N", "n.example");
        await r.Upkeep.RunAsync(firstRun: true);
        r.Age(playlists: false, guides: true);
        r.Web.Asked.Clear();
        var shownAfter = new List<string[]>();
        r.Index.GuideChanged += () => shownAfter.Add(r.Web.Asked.ToArray());

        await r.Upkeep.RunAsync(firstRun: false);

        Assert.Single(shownAfter.First()); // only the first playlist's guide had been asked for
    }

    [Fact]
    public async Task Each_guide_download_is_logged_with_the_time_it_covers()
    {
        using var r = new Rig();
        r.Web.Hosts["m.example"] = () => M3u("g.example", "bbc1");
        r.Web.Hosts["g.example"] = () => "<tv><channel id=\"bbc1\"><display-name>bbc1</display-name></channel>"
            + $"<programme start=\"{At(-1)}\" stop=\"{At(1)}\" channel=\"bbc1\"><title>A</title></programme>"
            + $"<programme start=\"{At(1)}\" stop=\"{At(30)}\" channel=\"bbc1\"><title>B</title></programme></tv>";
        await r.Add("Mine", "m.example");
        var before = DateTime.UtcNow;

        await r.Upkeep.RunAsync(firstRun: true);

        static string Day(DateTime t) => t.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
        var line = Assert.Single(r.Log.Written, l => l.StartsWith("Guide for Mine"));
        Assert.Contains("Playlist guide: 2 programmes", line);
        Assert.Contains(Day(before.AddHours(-1)), line);
        Assert.Contains(Day(before.AddHours(30)), line);
        Assert.DoesNotContain("g.example", line); // an address can hold a login
    }

    [Theory]
    [InlineData("<tv></tv>")]
    [InlineData("<tv><channel id=\"bbc1\"><display-name>bbc1</display-name></channel></tv>")]
    public async Task A_guide_that_comes_back_with_no_programmes_does_not_replace_the_saved_one(string empty)
    {
        using var r = new Rig();
        var emptied = false;
        r.Web.Hosts["m.example"] = () => M3u("g.example", "bbc1");
        r.Web.Hosts["g.example"] = () => emptied ? empty : Guide("bbc1");
        var id = await r.Add("M", "m.example");
        await r.Upkeep.RunAsync(firstRun: true);
        emptied = true;
        r.Age(playlists: false, guides: true);

        await r.Upkeep.RunAsync(firstRun: false);

        Assert.Equal("Now on bbc1", await r.OnNow(id, "bbc1"));
        Assert.Contains("no programmes", (await r.F.Epg.GetSourcesAsync()).Single().LastStatus);
    }

    [Fact]
    public async Task A_download_that_breaks_off_does_not_unlink_the_saved_guide()
    {
        using var r = new Rig();
        r.F.Settings.Update(s => { s.UseOpenSourceGuide = true; s.OpenSourceGuideFiles = new() { "other.xml" }; });
        var broken = false;
        r.Web.Hosts["m.example"] = () => M3u("g.example", "bbc1");
        // Breaks off among the channels, before a single programme.
        r.Web.Hosts["g.example"] = () => broken ? "<tv><channel id=\"bbc1\"><display-name>bbc1</display-name></channel><chan" : Guide("bbc1");
        r.Web.Hosts["epgshare01.online"] = () => Guide("zzz"); // another guide that still downloads, so channels are matched again
        var id = await r.Add("M", "m.example");
        await r.Upkeep.RunAsync(firstRun: true);
        Assert.Equal("Now on bbc1", await r.OnNow(id, "bbc1"));
        broken = true;
        r.Age(playlists: false, guides: true);

        await r.Upkeep.RunAsync(firstRun: false);

        Assert.Equal("Now on bbc1", await r.OnNow(id, "bbc1"));
    }
}
