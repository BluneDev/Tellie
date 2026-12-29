using System.Net;
using System.Text;
using Tellie.Core.Models;
using Tellie.Core.Stalker;

namespace Tellie.Tests;

public class StalkerBasicsTests
{
    [Fact]
    public void A_login_is_packed_into_the_password_and_unpacked_again()
    {
        var l = new StalkerLogin("00:1A:79:AA:BB:CC", "SN123", "DEV1", null, "MAG254");
        Assert.Equal("SN123\nDEV1\n\nMAG254", l.Packed());
        Assert.Equal(l, StalkerLogin.From("00:1a:79:aa:bb:cc", l.Packed()));
        Assert.Null(new StalkerLogin("00:1A:79:AA:BB:CC").Packed());
        Assert.Equal("SN123", new StalkerLogin("00:1A:79:AA:BB:CC", "SN123").Packed()); // empty tail dropped
    }

    [Theory]
    [InlineData("00:1A:79:AA:BB:CC", true)]
    [InlineData(" 00:1a:79:aa:bb:cc ", true)]
    [InlineData("00-1A-79-AA-BB-CC", false)]
    [InlineData("00:1A:79:AA:BB", false)]
    [InlineData("", false)]
    public void A_mac_address_has_six_pairs(string mac, bool ok) => Assert.Equal(ok, StalkerAddress.IsValidMac(mac));

    [Theory]
    [InlineData("http://portal.example.com/c/", "http://portal.example.com")]
    [InlineData("http://portal.example.com/stalker_portal/c", "http://portal.example.com")]
    [InlineData("http://portal.example.com/portal.php", "http://portal.example.com")]
    [InlineData("http://portal.example.com:8080/stalker_portal/server/load.php", "http://portal.example.com:8080")]
    [InlineData("http://portal.example.com", "http://portal.example.com")]
    public void The_portal_root_is_what_is_left_after_the_client_paths(string typed, string expected) => Assert.Equal(expected, StalkerAddress.Base(typed));

    [Fact]
    public void Saved_links_round_trip_and_hold_no_login()
    {
        var link = new StalkerLink(7, "vod", "ffmpeg http://x/y z?a=1&b=2", 3);
        var text = link.ToString();
        Assert.StartsWith("stalker://7/vod?cmd=", text);
        Assert.Equal(link, StalkerLink.Parse(text));
        Assert.Equal(new StalkerLink(7, "itv", "ffmpeg http://h/live"), StalkerLink.Parse(new StalkerLink(7, "itv", "ffmpeg http://h/live").ToString()));
        Assert.Null(StalkerLink.Parse("http://x/y"));
        Assert.Null(StalkerLink.Parse("stalker://x/itv?cmd=a"));
        Assert.True(StalkerLink.IsLink(text));
        Assert.False(StalkerLink.IsLink("http://x"));
    }

    [Theory]
    [InlineData("ffmpeg http://h/live.ts", "http://h/live.ts")]
    [InlineData("auto http://h/a?b=1", "http://h/a?b=1")]
    [InlineData("http://h/plain", "http://h/plain")]
    [InlineData("rtmp://h/x", "rtmp://h/x")]
    [InlineData("ffmpeg ", null)]
    [InlineData(null, null)]
    public void The_stream_address_is_found_in_a_cmd(string? cmd, string? expected) => Assert.Equal(expected, StalkerClient.CmdUrl(cmd));

    [Fact]
    public void After_too_many_requests_it_waits_as_told_or_doubles()
    {
        Assert.Equal(7000, StalkerClient.RateLimitWait(7, 0));
        Assert.Equal(60_000, StalkerClient.RateLimitWait(500, 0)); // capped at a minute
        Assert.Equal(1000, StalkerClient.RateLimitWait(0, 0));
        Assert.Equal(new[] { 2000, 4000, 8000, 16000, 32000, 32000 }, Enumerable.Range(0, 6).Select(i => StalkerClient.RateLimitWait(null, i)));
    }

    [Fact]
    public void An_added_date_is_read_as_UTC_and_junk_is_null()
    {
        Assert.Equal(DateTimeOffset.Parse("2024-05-01T18:30:00Z").ToUnixTimeMilliseconds(), StalkerCatalogue.AddedMs("2024-05-01 18:30:00"));
        Assert.Null(StalkerCatalogue.AddedMs("sometime"));
        Assert.Null(StalkerCatalogue.AddedMs(null));
    }
}

public class StalkerPortalTests
{
    /// <summary>A pretend portal: answers by "type" and "action", counts handshakes, and can expire the token once.</summary>
    private sealed class Portal : HttpMessageHandler
    {
        public int Handshakes, Profiles;
        public bool ExpireNext;
        public bool NoAllChannels;
        public List<HttpRequestMessage> Requests { get; } = new();
        public Dictionary<string, string> Answers = new();
        /// <summary>These requests fail this many times before they are answered.</summary>
        public Dictionary<string, int> Fails = new();

        private static Dictionary<string, string> Query(Uri u) =>
            u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('=', 2))
                .ToDictionary(x => Uri.UnescapeDataString(x[0]), x => x.Length > 1 ? Uri.UnescapeDataString(x[1]) : "", StringComparer.Ordinal);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Requests.Add(req);
            var q = Query(req.RequestUri!);
            string Js(string js) => $$"""{"js":{{js}}}""";
            HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            q.TryGetValue("type", out var type); q.TryGetValue("action", out var action);
            if (req.RequestUri!.AbsolutePath != "/portal.php") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            if (action == "handshake") { Handshakes++; return Task.FromResult(Ok(Js($$"""{"token":"TOK{{Handshakes}}"}"""))); }
            var bearer = req.Headers.TryGetValues("Authorization", out var a) ? a.Single() : "";
            if (action == "get_profile") { Profiles++; return Task.FromResult(Ok(Js("""{"id":"1","name":"box"}"""))); }
            if (ExpireNext) { ExpireNext = false; return Task.FromResult(Ok("Authorization failed.")); }
            if (bearer == "") return Task.FromResult(Ok("<html>login</html>"));
            if (action == "get_all_channels" && NoAllChannels) return Task.FromResult(Ok(Js("false")));
            var key = type + "/" + action + (q.TryGetValue("genre", out var g) ? "/g" + g : "") + (q.TryGetValue("category", out var c) ? "/c" + c : "")
                      + (q.TryGetValue("season_id", out var s) && type != "itv" ? "/s" + s : "") + (q.TryGetValue("p", out var p) && p != "1" ? "/p" + p : "");
            if (Fails.TryGetValue(key, out var left) && left > 0) { Fails[key] = left - 1; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)); }
            return Task.FromResult(Answers.TryGetValue(key, out var body) ? Ok(Js(body)) : Ok(Js("""{"data":[]}""")));
        }
    }

    private static (StalkerClient, Portal) Make(Portal? portal = null, string address = "http://portal.example.com/c/")
    {
        portal ??= new Portal();
        return (new StalkerClient(new HttpClient(portal), address, new StalkerLogin("00:1A:79:AA:BB:CC", "SN1", "DEV1"), null), portal);
    }

    [Fact]
    public async Task It_signs_in_once_with_the_mac_and_box_details_and_reuses_the_token()
    {
        var (c, p) = Make();
        p.Answers["itv/get_genres"] = """[{"id":"1","title":"UK"}]""";
        await c.CallAsync(default, ("type", "itv"), ("action", "get_genres"));
        await c.CallAsync(default, ("type", "itv"), ("action", "get_genres"));
        Assert.Equal(1, p.Handshakes);
        Assert.Equal(1, p.Profiles);
        var call = p.Requests.Last();
        Assert.Equal("Bearer TOK1", call.Headers.GetValues("Authorization").Single());
        Assert.Contains("mac=00%3A1A%3A79%3AAA%3ABB%3ACC", call.Headers.GetValues("Cookie").Single());
        Assert.Contains("MAG200", call.Headers.GetValues("User-Agent").Single());
        Assert.Contains("JsHttpRequest=1-xml", call.RequestUri!.Query);
        var profile = p.Requests.Single(r => r.RequestUri!.Query.Contains("action=get_profile"));
        Assert.Contains("sn=SN1", profile.RequestUri!.Query);
        Assert.Contains("device_id=DEV1", profile.RequestUri.Query);
    }

    [Fact]
    public async Task When_the_token_stops_working_it_signs_in_again_once()
    {
        var (c, p) = Make();
        p.Answers["itv/get_genres"] = """[{"id":"1","title":"UK"}]""";
        await c.CallAsync(default, ("type", "itv"), ("action", "get_genres"));
        p.ExpireNext = true;
        var js = await c.CallAsync(default, ("type", "itv"), ("action", "get_genres"));
        Assert.Equal(2, p.Handshakes);
        Assert.Equal("UK", StalkerClient.Field(StalkerClient.Rows(js)[0], "title"));
    }

    [Fact]
    public async Task A_portal_that_keeps_refusing_gives_a_clear_message()
    {
        var (c, p) = Make();
        // every non-handshake answer is the not-signed-in page
        var handler = new AlwaysRefused();
        var client = new StalkerClient(new HttpClient(handler), "http://portal.example.com", new StalkerLogin("00:1A:79:AA:BB:CC"), null);
        var e = await Assert.ThrowsAsync<StalkerException>(() => client.CallAsync(default, ("type", "itv"), ("action", "get_genres")));
        Assert.Contains("Check the MAC address", e.Message);
    }

    [Fact]
    public async Task A_long_listing_comes_back_in_order_and_reports_each_page()
    {
        var (c, p) = Make();
        p.Answers["vod/get_ordered_list/c5"] = """{"max_page_items":"1","total_items":"30","data":[{"id":"1"}]}""";
        for (var n = 2; n <= 30; n++) p.Answers[$"vod/get_ordered_list/c5/p{n}"] = $$"""{"max_page_items":"1","total_items":"30","data":[{"id":"{{n}}"}]}""";
        var seen = 0;
        c.RowsRead = n => Interlocked.Add(ref seen, n);
        var rows = await c.PagedAsync(default, ("type", "vod"), ("category", "5"));
        Assert.Equal(Enumerable.Range(1, 30).Select(i => i.ToString()), rows.Select(r => StalkerClient.Field(r, "id")));
        Assert.Equal(30, seen);
    }

    [Fact]
    public async Task A_page_that_fails_is_asked_again_before_the_list_is_given_up()
    {
        var (c, p) = Make();
        c.PageRetryDelay = TimeSpan.Zero;
        p.Answers["vod/get_ordered_list/c5"] = """{"max_page_items":"1","total_items":"3","data":[{"id":"1"}]}""";
        p.Answers["vod/get_ordered_list/c5/p2"] = """{"max_page_items":"1","total_items":"3","data":[{"id":"2"}]}""";
        p.Answers["vod/get_ordered_list/c5/p3"] = """{"max_page_items":"1","total_items":"3","data":[{"id":"3"}]}""";
        p.Fails["vod/get_ordered_list/c5/p2"] = 2;
        var rows = await c.PagedAsync(default, ("type", "vod"), ("category", "5"));
        Assert.Equal(new[] { "1", "2", "3" }, rows.Select(r => StalkerClient.Field(r, "id")));

        p.Fails["vod/get_ordered_list/c5/p2"] = 100; // never answers: it is said, not left out quietly
        await Assert.ThrowsAsync<HttpRequestException>(() => c.PagedAsync(default, ("type", "vod"), ("category", "5")));
        Assert.Equal(100 - 4, p.Fails["vod/get_ordered_list/c5/p2"]);
    }

    [Fact]
    public async Task A_film_listed_without_a_cmd_plays_by_its_id()
    {
        var (c, p) = Make();
        p.Answers["vod/get_categories"] = """[{"id":"5","title":"Films"}]""";
        p.Answers["vod/get_ordered_list/c5"] = """{"max_page_items":"10","total_items":"1","data":[{"id":"3","o_name":"No cmd"}]}""";
        var film = Assert.Single((await new StalkerCatalogue(c, 9).VodAsync()).Movies);
        Assert.Equal(new StalkerLink(9, "vod", "/media/3.mpg"), StalkerLink.Parse(film.StreamUrl));
    }

    [Fact]
    public async Task A_portal_with_fewer_pages_than_it_said_stops_at_the_gap()
    {
        var (c, p) = Make();
        p.Answers["vod/get_ordered_list/c5"] = """{"max_page_items":"1","total_items":"50","data":[{"id":"1"}]}""";
        p.Answers["vod/get_ordered_list/c5/p2"] = """{"max_page_items":"1","total_items":"50","data":[{"id":"2"}]}""";
        p.Answers["vod/get_ordered_list/c5/p3"] = """{"max_page_items":"1","total_items":"50","data":[{"id":"3"}]}""";
        var rows = await c.PagedAsync(default, ("type", "vod"), ("category", "5"));
        Assert.Equal(new[] { "1", "2", "3" }, rows.Select(r => StalkerClient.Field(r, "id")));
    }
    private sealed class AlwaysRefused : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var q = req.RequestUri!.Query;
            var body = q.Contains("action=handshake") ? """{"js":{"token":"T"}}""" : q.Contains("action=get_profile") ? """{"js":{"id":"1"}}""" : "<html>please log in</html>";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task A_host_that_is_not_a_portal_says_so()
    {
        var client = new StalkerClient(new HttpClient(new NotAPortal()), "http://example.com", new StalkerLogin("00:1A:79:AA:BB:CC"), null);
        var e = await Assert.ThrowsAsync<StalkerException>(() => client.CallAsync(default, ("type", "itv"), ("action", "get_genres")));
        Assert.Contains("No Stalker portal found at http://example.com", e.Message);
    }

    private sealed class NotAPortal : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>A web forwarder: every address on it ends up on the real portal's start page.</summary>
    private sealed class Forwarder : HttpMessageHandler
    {
        public readonly Portal Real = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (req.RequestUri!.Host != "go.example.com") return new HttpMessageInvoker(Real, disposeHandler: false).SendAsync(req, ct);
            // What following the redirect leaves behind: the answer, and the address it finally came from.
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("<html>portal</html>"), RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://real.example.com:8080/c/index.html?x=1") });
        }
    }

    [Fact]
    public async Task A_portal_behind_a_forwarding_address_is_found()
    {
        var web = new Forwarder();
        var client = new StalkerClient(new HttpClient(web), "http://go.example.com/tv", new StalkerLogin("00:1A:79:AA:BB:CC"), null);
        await client.CallAsync(default, ("type", "itv"), ("action", "get_genres"));
        Assert.Equal("http://real.example.com:8080", client.Base);
        Assert.Equal(1, web.Real.Handshakes);
    }

    [Theory]
    [InlineData("http://h/play/live.php?mac=m&stream=&extension=ts", "ffmpeg http://localhost/play/live.php?stream=4521&extension=ts", "http://h/play/live.php?mac=m&stream=4521&extension=ts")]
    [InlineData("http://h/live.php?stream=", "ffmpeg http://x/ch?stream=7", "http://h/live.php?stream=7")]
    [InlineData("http://h/live.php?stream=9&a=1", "ffmpeg http://x/ch?stream=7", "http://h/live.php?stream=9&a=1")]
    [InlineData("http://h/live.php?stream=", "ffmpeg http://x/ch/101", "http://h/live.php?stream=")]
    public void A_stream_number_the_portal_left_out_comes_from_the_channel(string given, string cmd, string expected) =>
        Assert.Equal(expected, StalkerClient.WithStreamId(given, cmd));

    [Fact]
    public async Task A_portal_message_in_the_profile_is_shown()
    {
        var client = new StalkerClient(new HttpClient(new Blocked()), "http://portal.example.com", new StalkerLogin("00:1A:79:AA:BB:CC"), null);
        var e = await Assert.ThrowsAsync<StalkerException>(() => client.CallAsync(default, ("type", "itv"), ("action", "get_genres")));
        Assert.StartsWith("Portal: Account suspended. Many portals also need the box's serial number and device ID", e.Message);
    }

    private sealed class Blocked : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var body = req.RequestUri!.Query.Contains("action=handshake") ? """{"js":{"token":"T"}}""" : """{"js":{"block_msg":"Account suspended"}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Live_channels_come_from_one_list_with_numbers_read_as_strings()
    {
        var (c, p) = Make();
        p.Answers["itv/get_genres"] = """{"data":[{"id":"*","title":"All"},{"id":"1","title":"UK"},{"id":2,"title":"Sport"}]}""";
        p.Answers["itv/get_all_channels"] = """{"data":[{"id":101,"name":"BBC One","cmd":"ffmpeg http://localhost/ch/101","tv_genre_id":"1","logo":"/logos/bbc.png","number":"1","xmltv_id":"bbc1.uk"},{"id":"102","name":"Sky Sports","cmd":"ffmpeg http://localhost/ch/102","tv_genre_id":2,"logo":"http://i/s.png","number":2},{"id":"103","name":"No cmd"}]}""";
        var cat = new StalkerCatalogue(c, 9);
        var genres = await cat.LiveCategoriesAsync();
        Assert.Equal(new[] { "1", "2" }, genres.Select(g => g.RemoteId)); // "*" (All) is not a category
        var channels = await cat.LiveChannelsAsync(genres);
        Assert.Equal(2, channels.Count);
        var bbc = channels[0];
        Assert.Equal(("101", "BBC One", "1", 1, "bbc1.uk"), (bbc.RemoteId, bbc.Name, bbc.CategoryRemoteId, bbc.Number, bbc.TvgId));
        Assert.Equal("http://portal.example.com/logos/bbc.png", bbc.Logo);
        Assert.Equal(new StalkerLink(9, "itv", "ffmpeg http://localhost/ch/101"), StalkerLink.Parse(bbc.StreamUrl));
        Assert.DoesNotContain("00:1A", bbc.StreamUrl);
    }

    [Fact]
    public async Task Without_a_full_list_channels_are_read_genre_by_genre()
    {
        var (c, p) = Make();
        p.NoAllChannels = true;
        p.Answers["itv/get_genres"] = """[{"id":"1","title":"UK"}]""";
        p.Answers["itv/get_ordered_list/g1"] = """{"max_page_items":"1","total_items":"2","data":[{"id":"1","name":"A","cmd":"ffmpeg http://h/1"}]}""";
        p.Answers["itv/get_ordered_list/g1/p2"] = """{"max_page_items":"1","total_items":"2","data":[{"id":"2","name":"B","cmd":"ffmpeg http://h/2"}]}""";
        var cat = new StalkerCatalogue(c, 9);
        var channels = await cat.LiveChannelsAsync(await cat.LiveCategoriesAsync());
        Assert.Equal(new[] { "A", "B" }, channels.Select(x => x.Name));
        Assert.All(channels, ch => Assert.Equal("1", ch.CategoryRemoteId));
    }

    [Fact]
    public async Task A_genre_missing_from_the_full_list_is_asked_for_on_its_own()
    {
        var (c, p) = Make();
        p.Answers["itv/get_genres"] = """[{"id":"1","title":"UK"},{"id":"9","title":"Adult"}]""";
        p.Answers["itv/get_all_channels"] = """{"data":[{"id":"1","name":"A","cmd":"ffmpeg http://h/1","tv_genre_id":"1"}]}""";
        p.Answers["itv/get_ordered_list/g9"] = """{"max_page_items":"5","total_items":"1","data":[{"id":"90","name":"Late","cmd":"ffmpeg http://h/90"}]}""";
        var cat = new StalkerCatalogue(c, 9);
        var channels = await cat.LiveChannelsAsync(await cat.LiveCategoriesAsync());
        Assert.Equal(new[] { "A", "Late" }, channels.Select(x => x.Name));
        Assert.Equal("9", channels[1].CategoryRemoteId);
    }

    [Fact]
    public async Task Movies_and_old_style_series_come_from_the_same_video_pages()
    {
        var (c, p) = Make();
        p.Answers["vod/get_categories"] = """[{"id":"5","title":"Films"}]""";
        p.Answers["vod/get_ordered_list/c5"] = """{"max_page_items":"10","total_items":"2","data":[{"id":"1","name":"A Film","cmd":"/media/1.mpg","screenshot_uri":"http://i/1.jpg","year":"2001","rating_imdb":"7.1","added":"2024-05-01 18:30:00"},{"id":"2","name":"A Show","is_series":"1","screenshot_uri":"/s/2.jpg"}]}""";
        var vod = await new StalkerCatalogue(c, 9).VodAsync();
        var film = Assert.Single(vod.Movies);
        Assert.Equal(("1", "5", 2001, 7.1), (film.RemoteId, film.CategoryRemoteId, film.Year, film.Rating));
        Assert.Equal(new StalkerLink(9, "vod", "/media/1.mpg"), StalkerLink.Parse(film.StreamUrl));
        var show = Assert.Single(vod.Series);
        Assert.Equal(("vod:2", "vod:5"), (show.RemoteId, show.CategoryRemoteId));
        Assert.Equal("http://portal.example.com/s/2.jpg", show.Poster);
        Assert.Equal(new[] { "vod:5" }, vod.SeriesCategories.Select(x => x.RemoteId));
        Assert.Equal(new[] { Kind.Series }, vod.SeriesCategories.Select(x => x.Kind));
    }

    [Fact]
    public async Task A_first_page_import_reads_one_page_per_category_and_a_category_can_be_completed_later()
    {
        var (c, p) = Make();
        p.Answers["vod/get_categories"] = """[{"id":"5","title":"Films"},{"id":"6","title":"Kids"}]""";
        p.Answers["vod/get_ordered_list/c5"] = """{"max_page_items":"1","total_items":"3","data":[{"id":"1","name":"One","cmd":"/m/1"}]}""";
        p.Answers["vod/get_ordered_list/c5/p2"] = """{"max_page_items":"1","total_items":"3","data":[{"id":"2","name":"Two","cmd":"/m/2"}]}""";
        p.Answers["vod/get_ordered_list/c5/p3"] = """{"max_page_items":"1","total_items":"3","data":[{"id":"3","name":"Three","cmd":"/m/3"}]}""";
        p.Answers["vod/get_ordered_list/c6"] = """{"max_page_items":"1","total_items":"1","data":[{"id":"9","name":"Cartoon","cmd":"/m/9"}]}""";
        var cat = new StalkerCatalogue(c, 9);

        var first = await cat.VodAsync(default, firstPageOnly: true);
        Assert.Equal(new[] { "1", "9" }, first.Movies.Select(m => m.RemoteId).OrderBy(x => x));
        Assert.DoesNotContain(p.Requests, r => r.RequestUri!.Query.Contains("p=2"));

        var rest = await cat.CompleteVodCategoryAsync(first.MovieCategories.Single(x => x.RemoteId == "5"));
        Assert.Equal(new[] { "1", "2", "3" }, rest.Movies.Select(m => m.RemoteId).OrderBy(x => x));
    }
    [Fact]
    public async Task Old_style_seasons_give_one_episode_per_listed_number_with_the_season_cmd()
    {
        var (c, p) = Make();
        p.Answers["vod/get_ordered_list/s0"] = """{"max_page_items":"10","total_items":"1","data":[{"id":"11","name":"Season 2","season_number":"2","cmd":"/media/show-s2","series":[1,2],"description":"About","genres_str":"Drama"}]}""";
        var (s, eps) = await new StalkerCatalogue(c, 9).SeriesDetailAsync(new Series { RemoteId = "vod:2", Name = "A Show" });
        Assert.Equal(new[] { (2, 1), (2, 2) }, eps.Select(e => (e.Season, e.Number)));
        Assert.Equal(new StalkerLink(9, "vod", "/media/show-s2", 2), StalkerLink.Parse(eps[1].StreamUrl));
        Assert.Equal("About", s.Plot);
        Assert.Equal("Drama", s.Genre);
    }

    [Fact]
    public async Task A_link_is_turned_into_a_stream_address_by_the_portal_each_time()
    {
        var (c, p) = Make();
        p.Answers["itv/create_link"] = """{"cmd":"ffmpeg http://stream.example.com/live/abc.ts?token=XYZ"}""";
        var url = await c.CreateLinkAsync(new StalkerLink(9, "itv", "ffmpeg http://localhost/ch/101"));
        Assert.Equal("http://stream.example.com/live/abc.ts?token=XYZ", url);
        var req = p.Requests.Last();
        Assert.Contains("action=create_link", req.RequestUri!.Query);
        Assert.Contains("cmd=ffmpeg%20http%3A%2F%2Flocalhost%2Fch%2F101", req.RequestUri.Query);
    }

    [Fact]
    public async Task When_the_portal_gives_no_link_the_cmd_is_used_unless_it_points_at_localhost()
    {
        var (c, p) = Make();
        Assert.Equal("http://cdn.example.com/a.mp4", await c.CreateLinkAsync(new StalkerLink(9, "vod", "ffmpeg http://cdn.example.com/a.mp4")));
        var e = await Assert.ThrowsAsync<StalkerException>(() => c.CreateLinkAsync(new StalkerLink(9, "vod", "ffmpeg http://localhost/a.mp4")));
        Assert.Contains("didn't give a stream link", e.Message);
    }
}
