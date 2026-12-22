using System.Net;
using System.Text;
using Tellie.Core.Models;
using Tellie.Core.Stalker;
using Tellie.Data;
using Tellie.Data.Services;

namespace Tellie.Tests;

/// <summary>Jellyfin, Emby and Stalker playlists through the real sync into a real (temporary) database.</summary>
public class MediaSourceSyncTests
{
    private sealed class Server : HttpMessageHandler
    {
        public Func<HttpRequestMessage, string?> Reply = _ => null;
        /// <summary>When set, a request waits for this before it is answered (it is never answered if the sync is cancelled first).</summary>
        public Task? Hold;
        public List<string> Paths { get; } = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Paths.Add(r.RequestUri!.PathAndQuery);
            if (Hold != null) await Hold.WaitAsync(ct);
            var body = Reply(r);
            return body == null ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : body == "401" ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json"), RequestMessage = r };
        }
    }

    private static (PlaylistSyncService, Fixture, Server) Make()
    {
        var f = new Fixture();
        var server = new Server();
        var http = new HttpClient(server);
        var epg = new EpgService(http, f.Epg, f.Cat, f.Providers, f.Settings);
        return (new PlaylistSyncService(http, f.Providers, f.Cat, f.Search, epg, f.Settings), f, server);
    }

    // ---- Jellyfin ---------------------------------------------------------------------------------------------

    private const string Views = """{"Items":[{"Id":"lf","Name":"Films","CollectionType":"movies"},{"Id":"ls","Name":"Shows","CollectionType":"tvshows"},{"Id":"lm","Name":"Music","CollectionType":"music"}]}""";

    private static string? JellyfinReply(HttpRequestMessage r)
    {
        var path = r.RequestUri!.AbsolutePath; var q = r.RequestUri.Query;
        if (path == "/Users/u1/Views") return Views;
        if (path == "/Users/u1/Items" && q.Contains("ParentId=lf")) return """{"TotalRecordCount":2,"Items":[{"Id":"m1","Name":"One","ProductionYear":2001},{"Id":"m2","Name":"Two"}]}""";
        if (path == "/Users/u1/Items" && q.Contains("ParentId=ls")) return """{"TotalRecordCount":1,"Items":[{"Id":"s1","Name":"Show"}]}""";
        if (path == "/Users/u1/Items/s1") return """{"Overview":"About","Genres":["Drama"]}""";
        if (path == "/Shows/s1/Episodes") return """{"Items":[{"Id":"e1","Name":"Pilot","ParentIndexNumber":1,"IndexNumber":1}]}""";
        if (path == "/Users/u1/Items/m1") return """{"Overview":"A plot","Genres":["Sci-Fi"]}""";
        return null;
    }

    private static Provider JellyfinProvider(ProviderType t = ProviderType.Jellyfin) =>
        new() { Name = "Home", Type = t, Url = "http://nas:8096", Username = "u1", Password = "TOKEN", ContentOff = "Live" };

    [Fact]
    public async Task A_jellyfin_server_fills_movies_and_series_by_library_and_leaves_music_out()
    {
        var (sync, f, server) = Make(); server.Reply = JellyfinReply;
        var id = await f.Providers.SaveAsync(JellyfinProvider());
        var r = await sync.SyncAsync(id);
        Assert.Equal(new SyncResult(0, 2, 1, 2), r);
        var movies = await f.Cat.GetMoviesAsync(null, id, CatalogueRepository.VodSortKey.Az);
        Assert.Equal(new[] { "One", "Two" }, movies.Select(m => m.Name).OrderBy(x => x));
        Assert.All(movies, m => Assert.DoesNotContain("TOKEN", m.StreamUrl));
        var provider = (await f.Providers.GetAsync(id))!;
        Assert.Equal("http://nas:8096/Videos/m1/stream?static=true&api_key=TOKEN", UrlTokens.Resolve(movies.Single(m => m.RemoteId == "m1").StreamUrl!, provider));
        Assert.DoesNotContain(server.Paths, p => p.Contains("lm")); // the music library was never asked for items
    }

    [Fact]
    public async Task A_removed_library_item_goes_on_the_next_sync()
    {
        var (sync, f, server) = Make(); server.Reply = JellyfinReply;
        var id = await f.Providers.SaveAsync(JellyfinProvider());
        await sync.SyncAsync(id);
        server.Reply = r => r.RequestUri!.AbsolutePath == "/Users/u1/Items" && r.RequestUri.Query.Contains("ParentId=lf")
            ? """{"TotalRecordCount":1,"Items":[{"Id":"m2","Name":"Two"}]}""" : JellyfinReply(r);
        await sync.SyncAsync(id);
        Assert.Equal(new[] { "Two" }, (await f.Cat.GetMoviesAsync(null, id, CatalogueRepository.VodSortKey.Az)).Select(m => m.Name));
    }

    [Fact]
    public async Task An_emby_server_is_read_under_emby()
    {
        var (sync, f, server) = Make();
        server.Reply = r => r.RequestUri!.AbsolutePath.StartsWith("/emby/") ? JellyfinReply(new HttpRequestMessage(r.Method, r.RequestUri.ToString().Replace("/emby/", "/"))) : null;
        var p = JellyfinProvider(ProviderType.Emby); p.Url = "http://nas:8096/emby";
        var id = await f.Providers.SaveAsync(p);
        Assert.Equal(2, (await sync.SyncAsync(id)).Movies);
        Assert.All(server.Paths, path => Assert.StartsWith("/emby/", path));
    }

    [Fact]
    public async Task A_refused_token_says_so_and_leaves_what_was_loaded_alone()
    {
        var (sync, f, server) = Make(); server.Reply = JellyfinReply;
        var id = await f.Providers.SaveAsync(JellyfinProvider());
        await sync.SyncAsync(id);
        server.Reply = _ => "401";
        var e = await Assert.ThrowsAsync<Tellie.Core.Jellyfin.JellyfinException>(() => sync.SyncAsync(id));
        Assert.Equal("Wrong username or password.", e.Message);
        Assert.Equal(2, (await f.Cat.GetMoviesAsync(null, id, CatalogueRepository.VodSortKey.Az)).Count);
    }

    [Fact]
    public async Task A_server_with_no_saved_sign_in_asks_for_one()
    {
        var (sync, f, _) = Make();
        var p = JellyfinProvider(); p.Password = null; p.Username = null;
        var id = await f.Providers.SaveAsync(p);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => sync.SyncAsync(id));
        Assert.StartsWith("Sign in to this server again", e.Message);
    }

    [Fact]
    public async Task Jellyfin_detail_pages_load_on_demand_and_are_saved()
    {
        var (sync, f, server) = Make(); server.Reply = JellyfinReply;
        var id = await f.Providers.SaveAsync(JellyfinProvider());
        await sync.SyncAsync(id);
        var movie = (await f.Cat.GetMoviesAsync(null, id, CatalogueRepository.VodSortKey.Az)).Single(m => m.RemoteId == "m1");
        Assert.Equal("A plot", (await sync.LoadMovieDetailAsync(movie)).Plot);
        var show = (await f.Cat.GetSeriesAsync(null, id, CatalogueRepository.VodSortKey.Az)).Single();
        var eps = await sync.LoadEpisodesAsync(show);
        Assert.Equal("Pilot", Assert.Single(eps).Title);
        Assert.Contains("api_key=" + UrlTokens.Pass, eps[0].StreamUrl);
        server.Paths.Clear();
        await sync.LoadEpisodesAsync(show); // from the saved copy
        Assert.Empty(server.Paths);
    }

    // ---- Stalker ----------------------------------------------------------------------------------------------

    private static string? StalkerReply(HttpRequestMessage r)
    {
        var q = r.RequestUri!.Query;
        string Js(string js) => """{"js":""" + js + "}";
        if (r.RequestUri.AbsolutePath != "/portal.php") return null;
        if (q.Contains("action=handshake")) return Js("""{"token":"T1"}""");
        if (q.Contains("action=get_profile")) return Js("""{"id":"1"}""");
        if (q.Contains("type=itv") && q.Contains("action=get_genres")) return Js("""[{"id":"1","title":"UK"}]""");
        if (q.Contains("action=get_all_channels")) return Js("""{"data":[{"id":"101","name":"BBC One","cmd":"ffmpeg http://localhost/ch/101","tv_genre_id":"1","number":"1"}]}""");
        if (q.Contains("type=vod") && q.Contains("action=get_categories")) return Js("""[{"id":"5","title":"Films"}]""");
        if (q.Contains("type=vod") && q.Contains("category=5")) return Js("""{"max_page_items":"10","total_items":"2","data":[{"id":"1","name":"A Film","cmd":"/media/1"},{"id":"2","name":"A Show","is_series":"1"}]}""");
        if (q.Contains("type=series")) return Js("false");
        if (q.Contains("action=create_link")) return Js("""{"cmd":"ffmpeg http://cdn.example.com/s/abc.ts"}""");
        if (q.Contains("type=vod") && q.Contains("movie_id=2") && q.Contains("season_id=0")) return Js("""{"max_page_items":"10","total_items":"1","data":[{"id":"11","season_number":"1","cmd":"/media/show-s1","series":[1,2]}]}""");
        return Js("""{"data":[]}""");
    }

    private static Provider StalkerProvider() =>
        new() { Name = "Box", Type = ProviderType.Stalker, Url = "http://portal.example.com/c/", Username = "00:1A:79:AA:BB:CC", Password = "SN1\nDEV1" };

    [Fact]
    public async Task A_stalker_portal_fills_live_movies_and_series_and_stores_no_login_in_the_links()
    {
        var (sync, f, server) = Make(); server.Reply = StalkerReply;
        var id = await f.Providers.SaveAsync(StalkerProvider());
        var r = await sync.SyncAsync(id);
        Assert.Equal(new SyncResult(1, 1, 1, 3), r); // 1 genre + 1 film category + 1 series category
        var ch = (await f.Cat.GetAllChannelsAsync(id)).Single();
        Assert.Equal("BBC One", ch.Name);
        Assert.StartsWith($"stalker://{id}/itv?cmd=", ch.StreamUrl);
        Assert.DoesNotContain("00%3A1A", ch.StreamUrl);
        Assert.DoesNotContain("00:1A", ch.StreamUrl);
        var movie = (await f.Cat.GetMoviesAsync(null, id, CatalogueRepository.VodSortKey.Az)).Single();
        Assert.Equal(new StalkerLink(id, "vod", "/media/1"), StalkerLink.Parse(movie.StreamUrl));
        Assert.Equal("vod:2", (await f.Cat.GetSeriesAsync(null, id, CatalogueRepository.VodSortKey.Az)).Single().RemoteId);
    }

    [Fact]
    public async Task Stalker_episodes_load_on_demand_and_play_through_the_portal()
    {
        var (sync, f, server) = Make(); server.Reply = StalkerReply;
        var id = await f.Providers.SaveAsync(StalkerProvider());
        await sync.SyncAsync(id);
        var show = (await f.Cat.GetSeriesAsync(null, id, CatalogueRepository.VodSortKey.Az)).Single();
        var eps = await sync.LoadEpisodesAsync(show);
        Assert.Equal(new[] { 1, 2 }, eps.Select(e => e.Number));
        var links = new StreamLinks(new HttpClient(server));
        var provider = (await f.Providers.GetAsync(id))!;
        var target = await links.ResolveAsync(eps[0].StreamUrl, provider);
        Assert.Equal("http://cdn.example.com/s/abc.ts", target.Url);
        Assert.Contains("MAG200", target.UserAgent);
    }

    [Fact]
    public async Task A_portal_without_a_mac_address_asks_for_one()
    {
        var (sync, f, _) = Make();
        var p = StalkerProvider(); p.Username = "not-a-mac";
        var id = await f.Providers.SaveAsync(p);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => sync.SyncAsync(id));
        Assert.Contains("MAC address", e.Message);
    }

    [Fact]
    public async Task A_portal_that_is_only_live_does_not_ask_for_videos()
    {
        var (sync, f, server) = Make(); server.Reply = StalkerReply;
        var p = StalkerProvider(); p.ContentOff = "Movie,Series";
        var id = await f.Providers.SaveAsync(p);
        var r = await sync.SyncAsync(id);
        Assert.Equal(1, r.Channels);
        Assert.DoesNotContain(server.Paths, x => x.Contains("type=vod"));
    }

    [Fact]
    public async Task Cancelling_stops_a_running_update_and_waits_for_it_before_a_delete()
    {
        var (sync, f, server) = Make(); server.Reply = JellyfinReply;
        server.Hold = new TaskCompletionSource().Task; // the server never answers
        var id = await f.Providers.SaveAsync(JellyfinProvider());
        var running = sync.SyncAsync(id);
        while (server.Paths.Count == 0) await Task.Delay(10); // it is now waiting on the server
        Assert.False(running.IsCompleted);

        await sync.CancelAsync(id).WaitAsync(TimeSpan.FromSeconds(10));
        // Cancel returns once the update has let go of the database; its task can be a moment behind.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.True(running.IsCompleted);

        await f.Providers.DeleteAsync(id);
        Assert.Null(await f.Providers.GetAsync(id));
        await sync.CancelAsync(id); // nothing running: returns at once
    }
    // ---- backups ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Backups_hold_no_token_no_mac_and_ask_for_the_login_again_on_restore()
    {
        var (_, f, _) = Make();
        var jf = JellyfinProvider(); jf.Password = "SECRET-TOKEN";
        var jfId = await f.Providers.SaveAsync(jf);
        var st = StalkerProvider(); st.Password = "SERIAL-123\nDEVICE-456";
        var stId = await f.Providers.SaveAsync(st);
        var backup = new BackupService(f.Db, f.Providers, f.Settings);
        var json = Tellie.Core.Backup.BackupFile.Encode(await backup.BuildAsync());
        foreach (var secret in new[] { "SECRET-TOKEN", "00:1A:79", "SERIAL-123", "DEVICE-456" }) Assert.DoesNotContain(secret, json);
        Assert.Contains("\"Jellyfin\"", json);
        Assert.Contains("\"Stalker\"", json);
        var file = Tellie.Core.Backup.BackupFile.Decode(json);
        Assert.All(file.Playlists, p => Assert.True(p.NeedsLogin));

        // restoring with the login typed again keeps it (the Jellyfin one is the token that was just traded for the password)
        var restoredJf = await backup.CreateProviderAsync(file.Playlists.Single(p => p.Type == "Jellyfin"), "u1", "NEW-TOKEN");
        var j = (await f.Providers.GetAsync(restoredJf))!;
        Assert.Equal((ProviderType.Jellyfin, "u1", "NEW-TOKEN"), (j.Type, j.Username, j.Password));
        var restoredSt = await backup.CreateProviderAsync(file.Playlists.Single(p => p.Type == "Stalker"), "00:1A:79:11:22:33", "");
        var s = (await f.Providers.GetAsync(restoredSt))!;
        Assert.Equal((ProviderType.Stalker, "00:1A:79:11:22:33"), (s.Type, s.Username));
        Assert.True(jfId != restoredJf && stId != restoredSt);
    }

    // ---- links ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Ordinary_links_just_get_the_login_put_in_and_keep_the_playlists_user_agent()
    {
        var links = new StreamLinks(new HttpClient(new Server()));
        var p = new Provider { Id = 1, Type = ProviderType.Xtream, Username = "bob", Password = "p w", UserAgent = "Custom/1" };
        var t = await links.ResolveAsync($"http://h/live/{UrlTokens.User}/{UrlTokens.Pass}/1.ts", p);
        Assert.Equal(new PlayTarget("http://h/live/bob/p%20w/1.ts", "Custom/1"), t);
    }

    [Fact]
    public async Task A_stalker_link_that_cannot_be_read_says_to_update_the_playlist()
    {
        var links = new StreamLinks(new HttpClient(new Server()));
        var e = await Assert.ThrowsAsync<StalkerException>(() => links.ResolveAsync("stalker://nonsense", new Provider { Id = 1, Type = ProviderType.Stalker, Url = "http://p" }));
        Assert.Contains("Update the playlist", e.Message);
    }

    [Fact]
    public void One_portal_session_is_kept_per_playlist_until_it_is_edited()
    {
        var links = new StreamLinks(new HttpClient(new Server()));
        var p = StalkerProvider(); p.Id = 4;
        var first = links.PortalFor(p);
        Assert.Same(first, links.PortalFor(p));
        p.Username = "00:1A:79:AA:BB:DD";
        Assert.NotSame(first, links.PortalFor(p));
    }
}
