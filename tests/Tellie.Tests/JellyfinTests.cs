using System.Net;
using System.Text;
using Tellie.Core.Jellyfin;
using Tellie.Core.Models;

namespace Tellie.Tests;

public class JellyfinAddressTests
{
    [Theory]
    [InlineData("nas:8096", "http://nas:8096")]
    [InlineData("  http://nas:8096/ ", "http://nas:8096")]
    [InlineData("https://x.example/web/index.html#/home", "https://x.example")]
    [InlineData("https://x.example:8920/web/", "https://x.example:8920")]
    [InlineData("https://x.example/jf", "https://x.example/jf")]
    public void Typed_addresses_become_one_clean_base(string typed, string expected) => Assert.Equal(expected, JellyfinAddress.Base(typed));

    [Theory]
    [InlineData("nas:8096", "http://nas:8096/emby")]
    [InlineData("nas:8096/emby", "http://nas:8096/emby")]
    [InlineData("http://nas:8096/emby/", "http://nas:8096/emby")]
    [InlineData("https://x.example/web/index.html#!/home", "https://x.example/emby")]
    public void Emby_addresses_end_in_emby(string typed, string expected) => Assert.Equal(expected, JellyfinAddress.EmbyBase(typed));
}

public class JellyfinClientTests
{
    private sealed class Fake : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        public List<string> Bodies { get; } = new();
        public Func<HttpRequestMessage, (HttpStatusCode, string)> Reply = _ => (HttpStatusCode.NotFound, "");
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Requests.Add(req);
            Bodies.Add(req.Content == null ? "" : await req.Content.ReadAsStringAsync(ct));
            var (code, body) = Reply(req);
            return new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json"), RequestMessage = req };
        }
    }

    private static readonly JellyfinSession Session = new("tok123", "user1");

    private static (JellyfinClient, Fake) Make(bool emby = false, string address = "nas:8096")
    {
        var f = new Fake();
        return (new JellyfinClient(new HttpClient(f), address, emby, "device-id", "MY-PC", "1.2.3"), f);
    }

    [Fact]
    public async Task Sign_in_sends_the_Tellie_header_and_returns_the_token_and_user()
    {
        var (c, f) = Make();
        f.Reply = _ => (HttpStatusCode.OK, """{"AccessToken":"tok123","User":{"Id":"user1"}}""");
        var s = await c.SignInAsync("bob", "pw");
        Assert.Equal(new JellyfinSession("tok123", "user1"), s);
        var req = f.Requests.Single();
        Assert.Equal("http://nas:8096/Users/AuthenticateByName", req.RequestUri!.ToString());
        var auth = req.Headers.GetValues("Authorization").Single();
        Assert.Contains("Client=\"Tellie\"", auth);
        Assert.Contains("DeviceId=\"device-id\"", auth);
        Assert.DoesNotContain("IMD", auth, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"Pw\":\"pw\"", f.Bodies.Single());
    }

    [Fact]
    public async Task A_wrong_password_is_a_wrong_login()
    {
        var (c, f) = Make();
        f.Reply = _ => (HttpStatusCode.Unauthorized, "");
        var e = await Assert.ThrowsAsync<JellyfinException>(() => c.SignInAsync("bob", "nope"));
        Assert.True(e.WrongLogin);
        Assert.Equal("Wrong username or password.", e.Message);
    }

    [Fact]
    public async Task Emby_uses_its_own_headers_and_the_emby_path()
    {
        var (c, f) = Make(emby: true);
        f.Reply = _ => (HttpStatusCode.OK, """{"Items":[]}""");
        await c.LibrariesAsync(Session);
        var req = f.Requests.Single();
        Assert.Equal("http://nas:8096/emby/Users/user1/Views", req.RequestUri!.ToString());
        Assert.Equal("tok123", req.Headers.GetValues("X-Emby-Token").Single());
        Assert.Contains("Client=\"Tellie\"", req.Headers.GetValues("X-Emby-Authorization").Single());
        Assert.False(req.Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task Resolve_keeps_the_address_the_server_answered_at_and_its_name()
    {
        var (c, f) = Make();
        f.Reply = r => (HttpStatusCode.OK, """{"ServerName":"Home Server"}""");
        // the server redirected http to https: the request that was finally answered is the https one
        var landed = new HttpRequestMessage(HttpMethod.Get, "https://nas.example:8920/System/Info/Public");
        var handler = new RedirectedFake(landed);
        var client = new JellyfinClient(new HttpClient(handler), "nas:8096", false, "d", "PC", "1");
        var (b, name) = await client.ResolveAsync();
        Assert.Equal("https://nas.example:8920", b);
        Assert.Equal("Home Server", name);
        Assert.Equal("https://nas.example:8920", client.BaseUrl);
    }

    private sealed class RedirectedFake(HttpRequestMessage landed) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"ServerName":"Home Server"}"""), RequestMessage = landed });
    }

    [Fact]
    public async Task Only_movie_and_show_libraries_are_listed()
    {
        var (c, f) = Make();
        f.Reply = _ => (HttpStatusCode.OK, """{"Items":[{"Id":"a","Name":"Films","CollectionType":"movies"},{"Id":"b","Name":"Shows","CollectionType":"tvshows"},{"Id":"c","Name":"Music","CollectionType":"music"},{"Id":"d","Name":"Mixed"}]}""");
        var libs = await c.LibrariesAsync(Session);
        Assert.Equal(new[] { new JellyfinLibrary("a", "Films", Kind.Movie), new JellyfinLibrary("b", "Shows", Kind.Series) }, libs);
    }

    [Fact]
    public async Task A_library_is_read_page_by_page_advancing_by_the_items_returned()
    {
        var (c, f) = Make();
        f.Reply = r => r.RequestUri!.Query.Contains("StartIndex=0")
            ? (HttpStatusCode.OK, """{"TotalRecordCount":3,"Items":[{"Id":"m1","Name":"One","ProductionYear":1999,"CommunityRating":7.5,"ImageTags":{"Primary":"x"},"DateCreated":"2024-05-01T10:00:00.0000000Z","RunTimeTicks":54000000000},{"Id":"m2","Name":"Two"}]}""")
            : (HttpStatusCode.OK, """{"TotalRecordCount":3,"Items":[{"Id":"m3","Name":"Three"}]}""");
        var pages = new List<List<Movie>>();
        await foreach (var p in c.MoviesAsync(Session, "lib1")) pages.Add(p);
        Assert.Equal(new[] { 2, 1 }, pages.Select(p => p.Count));
        Assert.Contains("StartIndex=2", f.Requests[1].RequestUri!.Query);
        Assert.Contains("ParentId=lib1", f.Requests[0].RequestUri!.Query);
        // A server that groups films into collections would otherwise list the collection, which cannot play.
        Assert.All(f.Requests, r => Assert.Contains("CollapseBoxSetItems=false", r.RequestUri!.Query));
        var one = pages[0][0];
        Assert.Equal("m1", one.RemoteId);
        Assert.Equal(1999, one.Year);
        Assert.Equal(7.5, one.Rating);
        Assert.Equal("lib1", one.CategoryRemoteId);
        Assert.Equal("http://nas:8096/Items/m1/Images/Primary?maxWidth=300", one.Poster);
        Assert.Equal(5400, one.DurationSecs);
        Assert.True(one.AddedAt > 0);
        Assert.Null(pages[0][1].Poster); // no Primary picture: none made up
    }

    [Fact]
    public async Task Stored_links_never_hold_the_token_but_play_with_it()
    {
        var (c, f) = Make();
        f.Reply = _ => (HttpStatusCode.OK, """{"TotalRecordCount":1,"Items":[{"Id":"m1","Name":"One"}]}""");
        Movie? m = null;
        await foreach (var p in c.MoviesAsync(Session, "lib1")) m = p[0];
        Assert.DoesNotContain("tok123", m!.StreamUrl);
        Assert.Contains(UrlTokens.Pass, m.StreamUrl);
        Assert.Equal("http://nas:8096/Videos/m1/stream?static=true&api_key=tok123", UrlTokens.Resolve(m.StreamUrl!, "user1", "tok123"));
    }

    [Fact]
    public async Task Episodes_without_a_file_are_left_out_and_the_rest_are_in_order()
    {
        var (c, f) = Make();
        f.Reply = r => r.RequestUri!.AbsolutePath.StartsWith("/Shows/")
            ? (HttpStatusCode.OK, """{"Items":[{"Id":"e2","Name":"Second","ParentIndexNumber":1,"IndexNumber":2},{"Id":"e1","Name":"First","ParentIndexNumber":1,"IndexNumber":1,"Overview":"Pilot"},{"Id":"e9","Name":"Missing","ParentIndexNumber":1,"IndexNumber":3,"LocationType":"Virtual"}]}""")
            : (HttpStatusCode.OK, """{"Overview":"A show","Genres":["Drama","Crime"],"BackdropImageTags":["b"]}""");
        var (s, eps) = await c.SeriesDetailAsync(Session, new Series { RemoteId = "s1", Name = "Show" });
        Assert.Equal(new[] { "e1", "e2" }, eps.Select(e => e.RemoteId));
        Assert.Equal("Pilot", eps[0].Plot);
        Assert.Equal("A show", s.Plot);
        Assert.Equal("Drama, Crime", s.Genre);
        Assert.EndsWith("/Items/s1/Images/Backdrop?maxWidth=1280", s.Backdrop);
        Assert.Contains("api_key=" + UrlTokens.Pass, eps[0].StreamUrl);
    }

    [Fact]
    public async Task A_movie_detail_has_plot_people_and_runtime()
    {
        var (c, f) = Make();
        f.Reply = _ => (HttpStatusCode.OK, """{"Overview":"Plot","Genres":["Sci-Fi"],"People":[{"Name":"Dee","Type":"Director"},{"Name":"Al","Type":"Actor"},{"Name":"Bo","Type":"Actor"}],"RunTimeTicks":36000000000}""");
        var m = await c.MovieDetailAsync(Session, new Movie { RemoteId = "m1" });
        Assert.Equal("Plot", m.Plot);
        Assert.Equal("Dee", m.Director);
        Assert.Equal("Al, Bo", m.Cast);
        Assert.Equal(3600, m.DurationSecs);
    }

    [Fact]
    public async Task Resume_points_come_back_in_milliseconds_with_the_series_for_an_episode()
    {
        var (c, f) = Make();
        f.Reply = _ => (HttpStatusCode.OK, """{"Items":[{"Id":"m1","Type":"Movie","RunTimeTicks":54000000000,"UserData":{"PlaybackPositionTicks":90000000,"LastPlayedDate":"2024-05-01T10:00:00Z"}},{"Id":"e1","Type":"Episode","SeriesId":"s1","UserData":{"PlaybackPositionTicks":0}},{"Id":"e2","Type":"Episode","SeriesId":"s1","RunTimeTicks":18000000000,"UserData":{"PlaybackPositionTicks":300000000}}]}""");
        var r = await c.ResumePointsAsync(Session);
        Assert.Equal(2, r.Count); // the one at position 0 is not a resume point
        Assert.Equal(9000, r[0].PositionMs);
        Assert.Equal(5_400_000, r[0].DurationMs);
        Assert.Equal(Kind.Movie, r[0].Kind);
        Assert.Equal(new JellyfinResume(Kind.Series, "s1", "e2", 30000, 1_800_000, 0), r[1]);
    }

    [Fact]
    public async Task Progress_is_reported_as_watched_a_stopped_position_or_unwatched()
    {
        var (c, f) = Make();
        f.Reply = _ => (HttpStatusCode.OK, "");
        await c.ReportProgressAsync(Session, "m1", 0, watched: true);
        await c.ReportProgressAsync(Session, "m1", 12_000, watched: false);
        await c.ReportProgressAsync(Session, "m1", 0, watched: false);
        Assert.Equal(("POST", "/Users/user1/PlayedItems/m1"), (f.Requests[0].Method.Method, f.Requests[0].RequestUri!.AbsolutePath));
        Assert.Equal(("POST", "/Sessions/Playing/Stopped"), (f.Requests[1].Method.Method, f.Requests[1].RequestUri!.AbsolutePath));
        Assert.Contains("\"PositionTicks\":120000000", f.Bodies[1]);
        Assert.Equal(("DELETE", "/Users/user1/PlayedItems/m1"), (f.Requests[2].Method.Method, f.Requests[2].RequestUri!.AbsolutePath));
    }

    [Fact]
    public void The_device_id_is_stable_for_a_pc_and_differs_between_pcs()
    {
        Assert.Equal(JellyfinClient.DeviceIdFor("PC-A"), JellyfinClient.DeviceIdFor("PC-A"));
        Assert.NotEqual(JellyfinClient.DeviceIdFor("PC-A"), JellyfinClient.DeviceIdFor("PC-B"));
        Assert.Equal(32, JellyfinClient.DeviceIdFor("PC-A").Length);
    }
}
