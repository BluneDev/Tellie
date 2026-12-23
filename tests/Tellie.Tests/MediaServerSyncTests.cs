using System.Net;
using System.Text;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Data;
using Tellie.Playback;
using Tellie.Data.Services;

namespace Tellie.Tests;

public class MediaServerSyncTests
{
    private sealed class Server : HttpMessageHandler
    {
        public List<string> Requests { get; } = new();
        public string Resume = """{"Items":[]}""";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Requests.Add($"{req.Method} {req.RequestUri!.AbsolutePath}");
            var body = req.RequestUri.AbsolutePath.EndsWith("/Items/Resume") ? Resume : "";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json"), RequestMessage = req });
        }
    }

    private const string Watching = """
        {"Items":[
          {"Id":"m1","Type":"Movie","RunTimeTicks":54000000000,"UserData":{"PlaybackPositionTicks":6000000000,"LastPlayedDate":"2030-05-01T10:00:00Z"}},
          {"Id":"e2","Type":"Episode","SeriesId":"s1","RunTimeTicks":18000000000,"UserData":{"PlaybackPositionTicks":3000000000,"LastPlayedDate":"2030-05-02T10:00:00Z"}},
          {"Id":"gone","Type":"Movie","UserData":{"PlaybackPositionTicks":3000000000}}
        ]}
        """;

    private static async Task<long> Library(Fixture f, ProviderType type)
    {
        var pid = await f.AddProvider("Server", type);
        var d = new CatalogueData { Kinds = { Kind.Movie, Kind.Series } };
        d.Movies.Add(new Movie { RemoteId = "m1", Name = "A film", StreamUrl = "http://h/m1" });
        d.Series.Add(new Series { RemoteId = "s1", Name = "A show" });
        await f.Cat.SaveCatalogueAsync(pid, d);
        return pid;
    }

    private static MediaServerSync Sync(Fixture f, Server s) => new(new HttpClient(s), f.Providers, f.Cat, f.User);

    [Theory]
    [InlineData(ProviderType.Jellyfin)]
    [InlineData(ProviderType.Emby)]
    public async Task What_the_server_says_is_part_watched_joins_Continue_watching(ProviderType type)
    {
        using var f = new Fixture();
        await Library(f, type);
        var sync = Sync(f, new Server { Resume = Watching });
        var told = 0;
        sync.Changed += () => told++;

        await sync.ImportResumeAsync();

        var rows = await f.User.GetContinueWatchingAsync();
        Assert.Equal(new[] { (Kind.Series, "e2", 300_000L), (Kind.Movie, "", 600_000L) }, rows.Select(r => (r.Kind, r.Episode, r.PositionMs)));
        Assert.Equal(1, told);
    }

    [Fact]
    public async Task A_newer_place_kept_here_wins_over_the_servers()
    {
        using var f = new Fixture();
        var pid = await Library(f, ProviderType.Jellyfin);
        var film = (await f.Cat.GetMoviesAsync(null, pid, CatalogueRepository.VodSortKey.Az)).Single();
        await f.User.SaveProgressAsync(new Progress { ProviderId = pid, Kind = Kind.Movie, ItemId = film.Id, PositionMs = 900_000, DurationMs = 5_400_000 });

        // The server's place is from 2024; ours was saved just now.
        await Sync(f, new Server { Resume = Watching.Replace("2030", "2024") }).ImportResumeAsync();

        Assert.Equal(900_000, (await f.User.GetProgressAsync(pid, Kind.Movie, film.Id))!.PositionMs);
    }

    [Fact]
    public async Task The_server_is_asked_at_most_every_five_minutes_unless_forced_and_playlists_are_never_asked()
    {
        using var f = new Fixture();
        await Library(f, ProviderType.Jellyfin);
        await f.AddProvider("Plain", ProviderType.Xtream);
        var server = new Server { Resume = Watching };
        var sync = Sync(f, server);

        await sync.ImportResumeAsync();
        await sync.ImportResumeAsync();
        Assert.Single(server.Requests);
        await sync.ImportResumeAsync(force: true);
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task Where_a_title_was_left_is_told_to_the_server()
    {
        using var f = new Fixture();
        var pid = await Library(f, ProviderType.Jellyfin);
        var film = (await f.Cat.GetMoviesAsync(null, pid, CatalogueRepository.VodSortKey.Az)).Single();
        var show = (await f.Cat.GetSeriesAsync(null, pid, CatalogueRepository.VodSortKey.Az)).Single();
        var server = new Server();
        var sync = Sync(f, server);

        await sync.ReportAsync(pid, Kind.Movie, film.Id, "", 600_000, watched: false);
        await sync.ReportAsync(pid, Kind.Series, show.Id, "e2", 1_800_000, watched: true);
        await sync.ReportAsync(pid, Kind.Series, show.Id, "e2", 1_800_000, watched: true); // the player saves more than once at the end

        Assert.Equal(new[] { "POST /Sessions/Playing/Stopped", "POST /Users/bob/PlayedItems/e2" }, server.Requests);
    }

    [Fact]
    public async Task The_player_tells_the_server_when_it_keeps_a_place()
    {
        using var f = new Fixture();
        var pid = await Library(f, ProviderType.Jellyfin);
        var film = (await f.Cat.GetMoviesAsync(null, pid, CatalogueRepository.VodSortKey.Az)).Single();
        var server = new Server();
        var http = new HttpClient();
        var providers = new ProviderCache(f.Providers);
        var index = new ChannelIndex(f.Cat);
        var status = new StatusService();
        var links = new StreamLinks(http);
        var recordings = new RecordingService(f.Rec, f.Rules, f.Cat, f.Epg, providers, index, f.Settings, status, http, links, new ServerRecorder(f.Rec, f.Providers, f.Cat));
        using var play = new PlaybackService(new PlayerService(), providers, index, f.Cat, f.User, new ParentalService(f.Settings, f.Cat), recordings, f.Settings, status, links, f.Epg,
            media: Sync(f, server));

        await play.SaveProgressAsync(new NowPlaying(PlaybackKind.Movie, "A film", ProviderId: pid, ItemId: film.Id), 600_000, 5_400_000, completed: false);

        for (var i = 0; i < 200 && server.Requests.Count == 0; i++) await Task.Delay(10);
        Assert.Equal(new[] { "POST /Sessions/Playing/Stopped" }, server.Requests);
    }

    [Fact]
    public async Task A_playlist_that_is_not_a_media_server_is_told_nothing()
    {
        using var f = new Fixture();
        var pid = await Library(f, ProviderType.Xtream);
        var server = new Server();

        await Sync(f, server).ReportAsync(pid, Kind.Movie, 1, "", 600_000, watched: false);

        Assert.Empty(server.Requests);
    }
}
