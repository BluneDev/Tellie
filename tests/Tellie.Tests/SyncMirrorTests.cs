using System.Net;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Backup;
using Tellie.Core.Models;
using Tellie.Core.Sync;
using Tellie.Data;
using Tellie.Data.Services;

namespace Tellie.Tests;

/// <summary>A follower is a copy of its main box: what is undone or removed there is undone or removed here too.</summary>
public class SyncMirrorTests
{
    private sealed class Net : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(r.RequestUri!.AbsolutePath.EndsWith(".xml")
                ? "<tv></tv>"
                : "#EXTM3U\n#EXTINF:-1 tvg-id=\"one\" group-title=\"UK\",One\nhttp://s/1.ts\n#EXTINF:-1 tvg-id=\"two\" group-title=\"News\",Two\nhttp://s/2.ts\n"),
        });
    }

    private static (SyncService Sync, Fixture F) Make(SyncStateFile? state = null, HttpClient? wire = null)
    {
        var f = new Fixture();
        var http = wire ?? new HttpClient(new Net());
        var epg = new EpgService(http, f.Epg, f.Cat, f.Providers, f.Settings);
        var lists = new PlaylistSyncService(http, f.Providers, f.Cat, f.Search, epg, f.Settings);
        var sync = new SyncService(state ?? new SyncStateFile(Path.Combine(Path.GetTempPath(), "tellie-sync-" + Guid.NewGuid().ToString("N")), f.Protector), f.Providers,
            new BackupService(f.Db, f.Providers, f.Settings), lists, new ProviderCache(f.Providers), new ChannelIndex(f.Cat), new ParentalService(f.Settings, f.Cat), new StatusService(), http, epg, f.Epg, new UserDataRepository(f.Db));
        return (sync, f);
    }

    private static ReceivedPlaylist List(string name, Action<BPlaylist>? with = null)
    {
        var b = new BPlaylist { Name = name, Type = "M3u", Url = $"http://{name.ToLowerInvariant()}.example/list.m3u", StreamFormat = "Ts", Enabled = true };
        with?.Invoke(b);
        return new ReceivedPlaylist(b, null, null);
    }

    private static ReceivedSnapshot Snapshot(params ReceivedPlaylist[] lists) => new(lists.ToList(), new());

    private static BCategory Cat(string id, bool hidden = false) => new("Live", id, hidden, 0, false, "Playlist", false);

    private static async Task<Channel> Channel(Fixture f, string id)
    {
        var p = Assert.Single(await f.Providers.ListAsync());
        return (await f.Cat.GetAllChannelsAsync(p.Id)).Single(c => c.RemoteId == id);
    }

    [Fact]
    public async Task What_is_undone_on_the_main_box_is_undone_on_the_follower()
    {
        var (sync, f) = Make();
        using var _ = f;
        await sync.ApplyAsync(Snapshot(List("Mine", b =>
        {
            b.Categories.Add(Cat("UK", hidden: true));
            b.HiddenChannels.Add("one"); b.LockedChannels.Add("one");
            b.ChannelNumbers.Add(new BChannelNumber("one", 7));
            b.ChannelEdits.Add(new BChannelEdit("one", "Renamed", 30, null));
            b.Favourites.Add(new BFavourite("Live", "one"));
        })), default);
        var before = await Channel(f, "one");
        Assert.Equal(("Renamed", 7, true, true), (before.CustomName, before.CustomNumber, before.Hidden, before.ParentalLock));

        await sync.ApplyAsync(Snapshot(List("Mine", b => b.Categories.Add(Cat("UK")))), default);

        var after = await Channel(f, "one");
        Assert.Equal((null, null, false, false, null), (after.CustomName, after.CustomNumber, after.Hidden, after.ParentalLock, after.EpgOffsetMinutes));
        Assert.Empty(await f.User.GetFavouriteChannelsAsync());
        var p = Assert.Single(await f.Providers.ListAsync());
        Assert.DoesNotContain(await f.Cat.GetCategoriesAsync(p.Id, Kind.Live, includeHidden: true), c => c.Hidden);
    }

    [Fact]
    public async Task A_guide_removed_on_the_main_box_goes_from_the_follower()
    {
        var (sync, f) = Make();
        using var _ = f;
        await sync.ApplyAsync(Snapshot(List("Mine", b => b.EpgSources.Add(new BEpgSource("http://extra.example/own.xml", "Mine", 0, 0)))), default);
        await sync.ApplyAsync(Snapshot(List("Mine")), default);
        var p = Assert.Single(await f.Providers.ListAsync());
        Assert.Empty(p.ExtraEpgUrls);
        Assert.DoesNotContain(await f.Epg.GetSourcesAsync(p.Id), s => s.Url == "http://extra.example/own.xml");
    }

    [Fact]
    public async Task A_playlist_removed_on_the_main_box_is_removed_on_the_follower()
    {
        var (sync, f) = Make();
        using var _ = f;
        var came = new HashSet<long>(); // what the main box gave
        await sync.ApplyAsync(Snapshot(List("First"), List("Second")), default, came: came);
        await sync.ApplyAsync(Snapshot(List("First")), default, came: came);
        var left = Assert.Single(await f.Providers.ListAsync());
        Assert.Equal("First", left.Name);
        Assert.Equal(new[] { left.Id }, came);
    }

    [Fact]
    public async Task A_playlist_added_on_the_follower_stays()
    {
        var (sync, f) = Make();
        using var _ = f;
        var came = new HashSet<long>();
        await f.AddProvider("Before pairing");
        await sync.ApplyAsync(Snapshot(List("First"), List("Second")), default, came: came);
        await f.AddProvider("Added since");
        await f.AddProvider("A server", ProviderType.Jellyfin);
        await sync.ApplyAsync(Snapshot(List("First")), default, came: came);
        Assert.Equal(new[] { "A server", "Added since", "Before pairing", "First" }, (await f.Providers.ListAsync()).Select(p => p.Name).OrderBy(n => n));
    }

    private sealed class NetOrBox : DelegatingHandler
    {
        private readonly HttpMessageInvoker _lists = new(new Net());
        public NetOrBox() : base(new HttpClientHandler()) { }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
            r.RequestUri!.Host == "127.0.0.1" ? base.SendAsync(r, ct) : _lists.SendAsync(r, ct);
    }

    [Fact]
    public async Task The_follower_remembers_what_the_main_box_gave_between_syncs_and_pairing_again()
    {
        using var main = new Fixture();
        foreach (var name in new[] { "First", "Second" })
            await main.Providers.SaveAsync(new Provider { Name = name, Type = ProviderType.M3u, Url = $"http://{name.ToLowerInvariant()}.example/list.m3u" });
        var sends = new[] { "First", "Second" };
        var keys = new Dictionary<string, byte[]>();
        using var server = new SyncServer(id => keys.GetValueOrDefault(id), (id, key, _) => keys[id] = key, async ct =>
        {
            var file = await new BackupService(main.Db, main.Providers, main.Settings).BuildAsync((await main.Providers.ListAsync(ct)).Where(p => sends.Contains(p.Name)).ToList(), ct, forAndroid: true);
            return SyncConverter.ToAndroid(file, new (string?, string?)[sends.Length]).Encode();
        });
        server.Start();
        var state = new SyncStateFile(Path.Combine(Path.GetTempPath(), "tellie-sync-" + Guid.NewGuid().ToString("N")), new Tellie.Core.Security.NullProtector());
        state.Update(s => s.Role = SyncRole.Follower);
        var (sync, f) = Make(state, new HttpClient(new NetOrBox()));
        using var _ = f;
        var at = $"127.0.0.1:{server.Port}";

        Assert.True(await sync.PairByAddressAsync(at, () => server.Pairing!.Code));
        await f.AddProvider("Added here");
        Assert.True(await sync.PairByAddressAsync(at, () => server.Pairing!.Code)); // pairing again forgets nothing
        sends = new[] { "First" };
        await sync.PullAsync("address:" + at);

        Assert.Equal(new[] { "Added here", "First" }, (await f.Providers.ListAsync()).Select(p => p.Name).OrderBy(n => n));
        Assert.Single(state.Load().Masters.Single().Playlists!);
    }

    [Fact]
    public async Task A_main_box_with_no_playlists_removes_nothing()
    {
        var (sync, f) = Make();
        using var _ = f;
        await sync.ApplyAsync(Snapshot(List("First")), default);
        await sync.ApplyAsync(Snapshot(), default);
        Assert.Single(await f.Providers.ListAsync());
    }

    [Fact]
    public async Task With_more_than_one_main_box_nothing_is_removed()
    {
        var (sync, f) = Make();
        using var _ = f;
        await sync.ApplyAsync(Snapshot(List("First")), default, exact: false);
        await sync.ApplyAsync(Snapshot(List("Second")), default, exact: false);
        Assert.Equal(2, (await f.Providers.ListAsync()).Count);
    }

    [Fact]
    public async Task The_main_box_sends_every_category_and_your_names_and_order_for_them()
    {
        var (sync, f) = Make();
        using var _ = f;
        await sync.ApplyAsync(Snapshot(List("Mine")), default);
        var p = Assert.Single(await f.Providers.ListAsync());
        var cats = await f.Cat.GetCategoriesAsync(p.Id, Kind.Live, includeHidden: true);
        await f.Cat.RenameCategoryAsync(cats.Single(c => c.RemoteId == "UK").Id, "Britain");
        await f.Cat.SetCategoryOrderAsync(cats.OrderBy(c => c.RemoteId).Select(c => c.Id).ToList()); // News, then UK

        var file = await new BackupService(f.Db, f.Providers, f.Settings).BuildAsync(await f.Providers.ListAsync(), forAndroid: true);
        var wire = SyncConverter.FromAndroid(WSnapshot.Decode(SyncConverter.ToAndroid(file, new (string?, string?)[] { (null, null) }).Encode()));

        var got = Assert.Single(wire.Playlists).Playlist.Categories.Where(c => c.Kind == "Live").OrderBy(c => c.SortOrder).ToList();
        Assert.Equal(new[] { "News", "UK" }, got.Select(c => c.RemoteId)); // in this box's order, which is what an Android follower shows
        Assert.Equal(("Britain", 1), (got[1].CustomName, got[1].UserOrder));
    }

    [Fact]
    public async Task A_follower_trades_places_with_the_main_box_when_asked_but_not_twice_in_a_moment()
    {
        var asked = 0;
        var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        using var server = new SyncServer(_ => key, (_, _, _) => { }, _ => Task.FromResult("{}"), history: (h, _) => { asked++; return Task.FromResult(new WHistory { Now = 1 }); });
        server.Start();
        var state = new SyncStateFile(Path.Combine(Path.GetTempPath(), "tellie-sync-" + Guid.NewGuid().ToString("N")), new Tellie.Core.Security.NullProtector());
        state.Update(s => { s.Role = SyncRole.Follower; s.Masters.Add(new PairedMaster { ServiceName = "m", Name = "Main", FollowerId = "f1", Key = SyncProtocol.ToHex(key), Address = $"127.0.0.1:{server.Port}" }); });
        var (sync, f) = Make(state, new HttpClient());
        using var _ = f;

        await sync.ShareHistoryNowAsync();
        await sync.ShareHistoryNowAsync(TimeSpan.FromMinutes(1)); // a title page opened straight after
        Assert.Equal(1, asked);
        await sync.ShareHistoryNowAsync(); // a film was just left: that one goes at once
        Assert.Equal(2, asked);
    }

    [Fact]
    public async Task With_hide_new_categories_on_what_a_refresh_brings_new_starts_hidden()
    {
        using var f = new Fixture();
        var id = await f.AddProvider("H");
        var p = (await f.Providers.GetAsync(id))!;
        p.HideNewCategories = true;
        await f.Providers.SaveAsync(p);
        Assert.True((await f.Providers.GetAsync(id))!.HideNewCategories);
        await f.Cat.SaveCatalogueAsync(id, Fixture.Data("One")); // the first download: nothing is "new" yet

        var more = Fixture.Data("One");
        more.Categories.Add(new Category { Kind = Kind.Live, RemoteId = "2", Name = "Shopping" });
        await f.Cat.SaveCatalogueAsync(id, more);

        var cats = await f.Cat.GetCategoriesAsync(id, Kind.Live, includeHidden: true);
        Assert.Equal((false, true), (cats.Single(c => c.RemoteId == "1").Hidden, cats.Single(c => c.RemoteId == "2").Hidden));
    }

    [Fact]
    public async Task The_switch_travels_and_a_copy_keeps_hiding_what_the_main_box_has_not_seen()
    {
        var (sync, f) = Make();
        using var _ = f;
        ReceivedSnapshot Master() => Snapshot(List("Mine", b => { b.HideNewCategories = true; b.Categories.Add(Cat("UK")); }));
        await sync.ApplyAsync(Master(), default);
        var p = Assert.Single(await f.Providers.ListAsync());
        Assert.True(p.HideNewCategories);
        // "News" stands for a category that reached this box's last download before the main box's: it arrived hidden.
        var news = (await f.Cat.GetCategoriesAsync(p.Id, Kind.Live, includeHidden: true)).Single(c => c.RemoteId == "News");
        await f.Cat.UpdateCategoryAsync(news.Id, hidden: true);
        await sync.ApplyAsync(Master(), default);
        Assert.True((await f.Cat.GetCategoriesAsync(p.Id, Kind.Live, includeHidden: true)).Single(c => c.RemoteId == "News").Hidden);

        var file = await new BackupService(f.Db, f.Providers, f.Settings).BuildAsync(await f.Providers.ListAsync(), forAndroid: true);
        var wire = SyncConverter.FromAndroid(WSnapshot.Decode(SyncConverter.ToAndroid(file, new (string?, string?)[] { (null, null) }).Encode()));
        Assert.True(Assert.Single(wire.Playlists).Playlist.HideNewCategories);
    }

    [Fact]
    public async Task An_M3U_series_opens_to_its_episodes_and_keeps_its_favourite_from_before()
    {
        var (sync, f) = Make();
        using var _ = f;
        var path = Path.Combine(Path.GetTempPath(), "tellie-" + Guid.NewGuid().ToString("N") + ".m3u");
        await File.WriteAllTextAsync(path, "#EXTM3U\n#EXTINF:-1 group-title=\"Shows\",US | Night Desk S01E01\nhttp://h.example/series/u/p/1.mkv\n");
        var p = new Provider { Name = "List", Type = ProviderType.M3u, Url = path };
        await f.Providers.SaveAsync(p);
        // What an earlier version saved: the episode as a "series" of its own, favourited.
        await f.Cat.SaveCatalogueAsync(p.Id, new CatalogueData
        {
            Kinds = { Kind.Series },
            Series = { new Series { RemoteId = "http://h.example/series/u/p/1.mkv", Name = "US | Night Desk S01E01" } },
        });
        var old = Assert.Single(await f.Cat.GetSeriesAsync(null, p.Id, default));
        await new UserDataRepository(f.Db).ToggleFavouriteAsync(p.Id, Kind.Series, old.Id);
        var epg = new EpgService(new HttpClient(), f.Epg, f.Cat, f.Providers, f.Settings);
        var lists = new PlaylistSyncService(new HttpClient(), f.Providers, f.Cat, f.Search, epg, f.Settings);

        await lists.SyncAsync(p.Id);

        var series = Assert.Single(await f.Cat.GetSeriesAsync(null, p.Id, default));
        Assert.Equal(("series:us | night desk", "US | Night Desk"), (series.RemoteId, series.Name));
        var episode = Assert.Single(await lists.LoadEpisodesAsync(series));
        Assert.Equal((1, 1, "http://h.example/series/u/p/1.mkv"), (episode.Season, episode.Number, episode.StreamUrl));
        var file = await new BackupService(f.Db, f.Providers, f.Settings).BuildAsync(await f.Providers.ListAsync(), forAndroid: true);
        Assert.Contains(file.Playlists.Single(x => x.Name == "List").Favourites, x => x.Kind == "Series" && x.RemoteId == "series:us | night desk");
    }

    [Fact]
    public void An_Android_main_boxs_category_order_holds_on_a_Windows_follower()
    {
        var snap = new WSnapshot();
        snap.Backup.Playlists.Add(new WPlaylist { Name = "A", Type = "M3U", Url = "http://a.example/list.m3u", Categories = { new WCategory("LIVE", "UK", false, 3, false, "PLAYLIST", false) } });
        Assert.Equal(3, Assert.Single(Assert.Single(SyncConverter.FromAndroid(snap).Playlists).Playlist.Categories).UserOrder);
    }
}
