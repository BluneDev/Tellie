using System.Net;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Backup;
using Tellie.Core.Models;
using Tellie.Core.Sync;
using Tellie.Data;
using Tellie.Data.Services;

namespace Tellie.Tests;

/// <summary>What a follower ends up with after taking a master's lists (GitHub issues 1 and 2).</summary>
public class SyncFollowerTests
{
    private sealed class Net : HttpMessageHandler
    {
        public Func<Uri, string?> Handler = _ => null;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
            Task.FromResult(Handler(r.RequestUri!) is { } body ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static string Playlist(string guide) => $"#EXTM3U url-tvg=\"{guide}\"\n#EXTINF:-1 tvg-id=\"one\" group-title=\"UK\",One\nhttp://s/1.ts\n";

    private static string Guide(string title)
    {
        var now = DateTimeOffset.UtcNow;
        string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyyMMddHHmmss") + " +0000";
        return $"<tv><channel id=\"one\"><display-name>One</display-name></channel><programme channel=\"one\" start=\"{At(now.AddMinutes(-10))}\" stop=\"{At(now.AddMinutes(50))}\"><title>{title}</title></programme></tv>";
    }

    private static (SyncService Sync, Fixture F, Net Net) Make()
    {
        var f = new Fixture();
        var net = new Net { Handler = u => u.Host == "g.example" ? Guide("On the playlist guide") : u.Host == "extra.example" ? Guide("On my own guide") : Playlist("http://g.example/guide.xml") };
        var http = new HttpClient(net);
        var epg = new EpgService(http, f.Epg, f.Cat, f.Providers, f.Settings);
        var lists = new PlaylistSyncService(http, f.Providers, f.Cat, f.Search, epg, f.Settings);
        var sync = new SyncService(new SyncStateFile(Path.Combine(Path.GetTempPath(), "tellie-sync-" + Guid.NewGuid().ToString("N")), f.Protector), f.Providers,
            new BackupService(f.Db, f.Providers, f.Settings), lists, new ProviderCache(f.Providers), new ChannelIndex(f.Cat), new ParentalService(f.Settings, f.Cat), new StatusService(), http, epg, f.Epg, new UserDataRepository(f.Db));
        return (sync, f, net);
    }

    private static ReceivedPlaylist From(string name, string host, string user, params BEpgSource[] guides) => new(
        new BPlaylist { Name = name, Type = "M3u", Url = $"http://{host}/get.php?username={Tellie.Core.Security.UrlLogin.UserToken}&password={Tellie.Core.Security.UrlLogin.PassToken}&type=m3u",
            StreamFormat = "Ts", Enabled = true, EpgSources = guides.ToList() }, user, "pw");

    private static ReceivedSnapshot Snapshot(params ReceivedPlaylist[] lists) => new(lists.ToList(), new());

    [Fact]
    public async Task What_was_watched_on_one_box_lands_in_the_same_playlist_on_the_other()
    {
        var (there, a, _) = Make();
        var (here, b, _) = Make();
        using var __ = a; using var ___ = b;
        // The same two logins on one server, named apart, added in a different order on each.
        await there.ApplyAsync(Snapshot(From("First", "m.example", "anna"), From("Second", "m.example", "ben")), default);
        await here.ApplyAsync(Snapshot(From("Second", "m.example", "ben"), From("First", "m.example", "anna")), default);
        var ben = (await a.Providers.ListAsync()).Single(p => p.Name == "Second");
        await new UserDataRepository(a.Db).MarkWatchedAsync((await a.Cat.GetAllChannelsAsync(ben.Id)).Single());

        var sent = await there.HistoryAsync(0);
        Assert.DoesNotContain("ben", Assert.Single(sent.Playlists).Login); // a hash, not the login
        await here.MergeAsync(WHistory.Decode(sent.Encode()));

        var got = Assert.Single(await new UserDataRepository(b.Db).GetRecentChannelsAsync());
        Assert.Equal((await b.Providers.ListAsync()).Single(p => p.Name == "Second").Id, got.ProviderId);
    }

    [Fact]
    public async Task Playlists_on_one_server_with_different_logins_all_arrive_and_stay_apart()
    {
        var (sync, f, _) = Make();
        using var __ = f;
        var master = Snapshot(From("First", "m.example", "anna"), From("Second", "m.example", "ben"), From("Third", "other.example", "cat"));
        for (var round = 0; round < 2; round++) // taking them again changes nothing
        {
            await sync.ApplyAsync(master, default);
            var got = (await f.Providers.ListAsync()).Select(p => p.Name + " " + SyncService.Login(p).User).OrderBy(x => x).ToList();
            Assert.Equal(new[] { "First anna", "Second ben", "Third cat" }, got);
        }
    }

    [Fact]
    public async Task A_follower_that_already_muddled_two_of_them_gets_all_three_back()
    {
        var (sync, f, _) = Make();
        using var __ = f;
        // As 0.2.52 left it: "Second" overwrote "First".
        await sync.ApplyAsync(Snapshot(From("Second", "m.example", "ben"), From("Third", "other.example", "cat")), default);
        await sync.ApplyAsync(Snapshot(From("First", "m.example", "anna"), From("Second", "m.example", "ben"), From("Third", "other.example", "cat")), default);
        var got = (await f.Providers.ListAsync()).Select(p => p.Name + " " + SyncService.Login(p).User).OrderBy(x => x).ToList();
        Assert.Equal(new[] { "First anna", "Second ben", "Third cat" }, got);
    }

    [Fact]
    public async Task A_login_changed_on_the_master_updates_the_same_playlist()
    {
        var (sync, f, _) = Make();
        using var __ = f;
        await sync.ApplyAsync(Snapshot(From("Mine", "m.example", "anna")), default);
        await sync.ApplyAsync(Snapshot(From("Mine", "m.example", "anna2")), default);
        Assert.Equal("anna2", SyncService.Login(Assert.Single(await f.Providers.ListAsync())).User);
    }

    [Fact]
    public async Task The_guide_is_there_as_soon_as_the_lists_are_taken()
    {
        var (sync, f, _) = Make();
        using var __ = f;
        await sync.ApplyAsync(Snapshot(From("Mine", "m.example", "anna")), default);
        Assert.Contains("On the playlist guide", await Titles(f));
    }

    [Fact]
    public async Task A_guide_added_on_the_master_reaches_a_playlist_the_follower_already_has()
    {
        var (sync, f, _) = Make();
        using var __ = f;
        await sync.ApplyAsync(Snapshot(From("Mine", "m.example", "anna")), default);
        await sync.ApplyAsync(Snapshot(From("Mine", "m.example", "anna", new BEpgSource("http://extra.example/own.xml", "Mine", 0, 0))), default);
        var p = Assert.Single(await f.Providers.ListAsync());
        Assert.Contains("http://extra.example/own.xml", p.ExtraEpgUrls);
        Assert.Contains((await f.Epg.GetSourcesAsync(p.Id)), s => s.Url == "http://extra.example/own.xml" && s.LastFetched != null);
    }

    private static async Task<List<string>> Titles(Fixture f)
    {
        var p = Assert.Single(await f.Providers.ListAsync());
        var channel = Assert.Single(await f.Cat.GetAllChannelsAsync(p.Id));
        var programmes = await f.Epg.GetProgrammesAsync(new[] { channel.Id }, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1));
        return programmes.TryGetValue(channel.Id, out var list) ? list.Select(x => x.Title).ToList() : new();
    }
}
