using System.Net;
using System.Text;
using Tellie.Core.Jellyfin;
using Tellie.Core.Models;
using Tellie.Core.Tmdb;
using Tellie.Core.Vod;
using Tellie.Core.Xtream;
using Tellie.Data.Services;

namespace Tellie.Tests;

public class TrailerTests
{
    private sealed class Fake(Func<Uri, string?> reply) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Asked.Add(req.RequestUri!);
            var body = reply(req.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(body == null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
            { Content = new StringContent(body ?? "", Encoding.UTF8, "application/json"), RequestMessage = req });
        }
    }

    private const string Watch = "https://www.youtube.com/watch?v=dQw4w9WgXcQ";

    [Theory]
    [InlineData("dQw4w9WgXcQ")]
    [InlineData(" dQw4w9WgXcQ ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("http://youtube.com/watch?feature=x&v=dQw4w9WgXcQ&t=5")]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("youtu.be/dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ?rel=0")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ")]
    public void A_youtube_id_or_address_becomes_one_watch_address(string raw) => Assert.Equal(Watch, Trailers.YouTube(raw));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("N/A")]
    [InlineData("https://vimeo.com/123")]
    [InlineData("https://notyoutube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("file:///c:/windows/system32/calc.exe")]
    [InlineData("dQw4w9WgXcQ&calc")]
    public void Anything_else_is_not_a_youtube_trailer(string? raw) => Assert.Null(Trailers.YouTube(raw));

    [Fact]
    public void Only_web_addresses_are_ever_opened()
    {
        Assert.Equal("https://vimeo.com/123", Trailers.Web("https://vimeo.com/123"));
        Assert.Equal(Watch, Trailers.Web("https://youtu.be/dQw4w9WgXcQ"));
        Assert.Null(Trailers.Web("file:///c:/x.exe"));
        Assert.Null(Trailers.Web("steam://run/1"));
        Assert.Null(Trailers.Web("vimeo.com/123"));
    }

    [Fact]
    public async Task Xtream_reads_the_trailer_from_film_and_series_info()
    {
        var http = new HttpClient(new Fake(u => u.Query.Contains("get_vod_info") ? """{"info":{"youtube_trailer":"dQw4w9WgXcQ"}}"""
            : """{"info":{"youtube_trailer":"https://youtu.be/dQw4w9WgXcQ"},"episodes":{}}"""));
        var c = new XtreamClient(http, "http://x.example", "u", "p");
        Assert.Equal(Watch, (await c.GetVodInfoAsync(new Movie { RemoteId = "1" })).Trailer);
        Assert.Equal(Watch, (await c.GetSeriesInfoAsync(new Series { RemoteId = "2" })).series.Trailer);
    }

    [Fact]
    public async Task Xtream_with_no_trailer_says_there_is_none()
    {
        var c = new XtreamClient(new HttpClient(new Fake(_ => """{"info":{"youtube_trailer":""}}""")), "http://x.example", "u", "p");
        Assert.Equal("", (await c.GetVodInfoAsync(new Movie { RemoteId = "1" })).Trailer);
    }

    private static JellyfinClient Jellyfin(Fake f) => new(new HttpClient(f), "nas:8096", false, "d", "pc", "1.0.0");
    private static readonly JellyfinSession Session = new("tok", "u1");

    [Fact]
    public async Task A_jellyfin_servers_own_trailer_file_comes_first_and_is_played_by_Tellie()
    {
        var f = new Fake(u => u.AbsolutePath.EndsWith("/LocalTrailers") ? """[{"Id":"t9","Name":"Trailer"}]"""
            : """{"LocalTrailerCount":1,"RemoteTrailers":[{"Url":"https://youtu.be/dQw4w9WgXcQ"}]}""");
        var t = await Jellyfin(f).TrailerAsync(Session, "m1");
        Assert.Equal(new Trailer(JellyfinClient.StreamUrl("http://nas:8096", "t9"), IsFile: true), t);
        Assert.Equal("/Users/u1/Items/m1/LocalTrailers", f.Asked[1].AbsolutePath);
    }

    [Fact]
    public async Task Otherwise_the_jellyfin_servers_trailer_link_is_used()
    {
        var f = new Fake(_ => """{"LocalTrailerCount":0,"RemoteTrailers":[{"Url":"file:///x"},{"Url":"https://youtu.be/dQw4w9WgXcQ"}]}""");
        Assert.Equal(new Trailer(Watch, IsFile: false), await Jellyfin(f).TrailerAsync(Session, "m1"));
        Assert.Single(f.Asked);
    }

    [Fact]
    public async Task A_jellyfin_item_without_trailers_has_none() =>
        Assert.Null(await Jellyfin(new Fake(_ => """{"Id":"m1"}""")).TrailerAsync(Session, "m1"));

    [Fact]
    public void Tmdbs_newest_official_trailer_is_chosen_over_teasers_and_clips()
    {
        var json = """
        {"results":[
          {"site":"YouTube","type":"Clip","key":"aaaaaaaaaaa","official":true,"published_at":"2024-05-01T00:00:00.000Z"},
          {"site":"YouTube","type":"Teaser","key":"bbbbbbbbbbb","official":true,"published_at":"2024-04-01T00:00:00.000Z"},
          {"site":"YouTube","type":"Trailer","key":"ccccccccccc","official":false,"published_at":"2024-06-01T00:00:00.000Z"},
          {"site":"YouTube","type":"Trailer","key":"ddddddddddd","official":true,"published_at":"2024-01-01T00:00:00.000Z"},
          {"site":"YouTube","type":"Trailer","key":"eeeeeeeeeee","official":true,"published_at":"2024-02-01T00:00:00.000Z"},
          {"site":"Vimeo","type":"Trailer","key":"999","official":true,"published_at":"2025-01-01T00:00:00.000Z"}
        ]}
        """;
        Assert.Equal("https://www.youtube.com/watch?v=eeeeeeeeeee", TmdbClient.ParseVideos(json));
    }

    [Fact]
    public void A_teaser_will_do_when_there_is_no_trailer_but_a_clip_will_not()
    {
        Assert.Equal("https://www.youtube.com/watch?v=bbbbbbbbbbb",
            TmdbClient.ParseVideos("""{"results":[{"site":"YouTube","type":"Teaser","key":"bbbbbbbbbbb"}]}"""));
        Assert.Null(TmdbClient.ParseVideos("""{"results":[{"site":"YouTube","type":"Clip","key":"aaaaaaaaaaa"}]}"""));
        Assert.Null(TmdbClient.ParseVideos("""{"results":[]}"""));
        Assert.Throws<TmdbException>(() => TmdbClient.ParseVideos("<html>"));
    }

    [Fact]
    public async Task Tmdb_is_asked_for_a_films_or_a_series_videos()
    {
        var f = new Fake(_ => """{"results":[]}""");
        var c = new TmdbClient(new HttpClient(f), "key");
        await c.TrailerAsync(series: false, 5);
        await c.TrailerAsync(series: true, 6);
        Assert.Equal(["/3/movie/5/videos", "/3/tv/6/videos"], f.Asked.Select(u => u.AbsolutePath));
    }

    // ---- through the playlist -----------------------------------------------------------------------------------

    private static async Task<(PlaylistSyncService, Fixture, Fake, long)> Playlist(ProviderType type, Func<Uri, string?> reply)
    {
        var f = new Fixture();
        var server = new Fake(reply);
        var http = new HttpClient(server);
        var sync = new PlaylistSyncService(http, f.Providers, f.Cat, f.Search, new EpgService(http, f.Epg, f.Cat, f.Providers, f.Settings), f.Settings);
        var id = await f.Providers.SaveAsync(new Provider { Name = "P", Type = type, Url = "http://x.example", Username = "bob", Password = "pw" });
        return (sync, f, server, id);
    }

    [Fact]
    public async Task A_playlist_gives_the_providers_trailer_and_is_asked_only_once()
    {
        var (sync, f, server, id) = await Playlist(ProviderType.Xtream, _ => """{"info":{"youtube_trailer":"dQw4w9WgXcQ"}}""");
        using var _ = f;
        Assert.Equal(new Trailer(Watch, false), await sync.TrailerAsync(Kind.Movie, id, "7", null));
        Assert.Equal(new Trailer(Watch, false), await sync.TrailerAsync(Kind.Movie, id, "7", null));
        Assert.Single(server.Asked);
    }

    [Fact]
    public async Task What_the_page_already_fetched_is_not_fetched_again()
    {
        var (sync, f, server, id) = await Playlist(ProviderType.Xtream, _ => null);
        using var _ = f;
        Assert.Equal(new Trailer(Watch, false), await sync.TrailerAsync(Kind.Series, id, "7", Watch));
        Assert.Null(await sync.TrailerAsync(Kind.Series, id, "8", ""));
        Assert.Empty(server.Asked);
    }

    [Fact]
    public async Task An_m3u_playlist_or_a_failing_server_has_no_trailer()
    {
        var (sync, f, server, id) = await Playlist(ProviderType.M3u, _ => null);
        using var _ = f;
        Assert.Null(await sync.TrailerAsync(Kind.Movie, id, "7", null));
        Assert.Empty(server.Asked);

        var (bad, g, _, other) = await Playlist(ProviderType.Xtream, _ => null);
        using var __ = g;
        Assert.Null(await bad.TrailerAsync(Kind.Movie, other, "7", null));
    }
}
