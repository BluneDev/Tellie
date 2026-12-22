using System.Net;
using System.Text;
using Tellie.Core.Backup;
using Tellie.Core.Dispatcharr;
using Tellie.Core.Models;
using Tellie.Core.Sync;
using Tellie.Data;
using Tellie.Data.Services;
using Tellie.Playback;
using Xunit;
using Rec = Tellie.Core.Models.Recording;

namespace Tellie.Tests;

public class DispatcharrTests
{
    /// <summary>A Dispatcharr API with one channel (id 7) that keeps what it is asked to record.</summary>
    private sealed class Server : HttpMessageHandler
    {
        public readonly Dictionary<int, (long Start, long End, string Status)> Recordings = new();
        public readonly List<string> Calls = new();
        public int? Answer;
        public bool Down;
        private int _next = 1;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (Down) throw new HttpRequestException("no route");
            Assert.Equal("secret", req.Headers.GetValues("X-API-Key").Single());
            Assert.DoesNotContain("secret", req.RequestUri!.ToString());
            var path = req.RequestUri.PathAndQuery;
            Calls.Add($"{req.Method} {path}");
            if (Answer is { } code) return new HttpResponseMessage((HttpStatusCode)code);
            if (path == "/api/channels/channels/") return Json("""{"results":[{"id":7,"uuid":"abc-1","tvg_id":"bbc1"}],"next":"http://elsewhere.example/api/channels/channels/?page=2"}""");
            if (path == "/api/channels/recordings/" && req.Method == HttpMethod.Get)
                return Json("[" + string.Join(",", Recordings.Select(r => $$$$"""{"id":{{{{r.Key}}}},"channel":7,"start_time":"{{{{Iso(r.Value.Start)}}}}","end_time":"{{{{Iso(r.Value.End)}}}}","custom_properties":{"status":"{{{{r.Value.Status}}}}","program":{"title":"News"}}}""")) + "]");
            if (path == "/api/channels/recordings/")
            {
                var body = System.Text.Json.JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct)).RootElement;
                Assert.Equal(7, body.GetProperty("channel").GetInt32());
                Recordings[_next] = (Ms(body.GetProperty("start_time").GetString()!), Ms(body.GetProperty("end_time").GetString()!), "recording");
                return Json($$"""{"id":{{_next++}}}""");
            }
            if (path.EndsWith("/stop/")) { var id = int.Parse(path.Split('/')[4]); Recordings[id] = Recordings[id] with { Status = "stopped" }; return Json("{}"); }
            if (req.Method == HttpMethod.Delete && path.StartsWith("/api/channels/recordings/"))
                return new HttpResponseMessage(Recordings.Remove(int.Parse(path.Split('/')[4])) ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);
            return Json("{}");
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        private static string Iso(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("O");
        private static long Ms(string iso) => DateTimeOffset.Parse(iso).ToUnixTimeMilliseconds();
    }

    private static readonly long Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() * 1000;

    private static async Task<(ServerRecorder Recorder, Server Server, Channel Channel, Provider Provider)> Make(Fixture f, string? key = "secret")
    {
        var p = new Provider { Name = "Home", Type = ProviderType.Dispatcharr, Url = "http://box.local:9191", Password = key };
        p.Id = await f.Providers.SaveAsync(p);
        var data = new CatalogueData { Kinds = { Kind.Live } };
        data.Channels.Add(new Channel { RemoteId = "1", Name = "BBC One", StreamUrl = "http://box.local:9191/proxy/ts/stream/abc-1" });
        await f.Cat.SaveCatalogueAsync(p.Id, data);
        var server = new Server();
        var recorder = new ServerRecorder(f.Rec, f.Providers, f.Cat, x => new DispatcharrClient(new HttpClient(server), x.Url, x.Password!));
        return (recorder, server, (await f.Cat.GetAllChannelsAsync(p.Id)).Single(), p);
    }

    private static Rec Planned(Channel ch) => new() { ProviderId = ch.ProviderId, ChannelId = ch.Id, ChannelName = ch.Name, Title = "News", ScheduledStart = Now, ScheduledEnd = Now + 3_600_000 };

    [Theory]
    [InlineData("box.local:9191", "http://box.local:9191")]
    [InlineData(" https://tv.example/output/m3u?x=1 ", "https://tv.example")]
    [InlineData("http://box.local:9191/", "http://box.local:9191")]
    public void The_address_is_cut_back_to_the_server(string typed, string kept) => Assert.Equal(kept, DispatcharrClient.BaseOf(typed));

    [Fact]
    public async Task The_server_records_stops_and_deletes()
    {
        using var f = new Fixture();
        var (recorder, server, channel, _) = await Make(f);

        var r = Planned(channel);
        Assert.True(await recorder.RecordAsync(r, channel));
        Assert.Equal((1, RecStatus.Recording, "http://box.local:9191/api/channels/recordings/1/file/"), (r.ServerId!.Value, r.Status, r.Location));
        Assert.DoesNotContain(server.Calls, c => c.Contains("page=2")); // a next page on another host is not followed

        Assert.False(await recorder.SyncAsync()); // already the same
        Assert.Single(await f.Rec.ListAsync());

        await recorder.StopAsync(r);
        Assert.Equal("stopped", server.Recordings[1].Status);
        Assert.Equal(RecStatus.Stopped, (await f.Rec.ListAsync()).Single().Status);

        await recorder.RemoveAsync(r);
        Assert.Empty(server.Recordings);
        Assert.Empty(await f.Rec.ListAsync());
    }

    [Fact]
    public async Task Recordings_made_on_the_server_show_here_and_ones_gone_from_it_say_so()
    {
        using var f = new Fixture();
        var (recorder, server, channel, _) = await Make(f);
        server.Recordings[9] = (Now - 7_200_000, Now - 3_600_000, "completed");

        Assert.True(await recorder.SyncAsync());
        var made = (await f.Rec.ListAsync()).Single();
        Assert.Equal((9, "News", RecStatus.Done, channel.Id), (made.ServerId!.Value, made.Title, made.Status, made.ChannelId!.Value));

        server.Down = true;
        Assert.False(await recorder.SyncAsync()); // out of reach: left as it was
        Assert.Equal(RecStatus.Done, (await f.Rec.ListAsync()).Single().Status);
        await Assert.ThrowsAsync<ServerRecordException>(() => recorder.RemoveAsync(made));
        Assert.Single(await f.Rec.ListAsync());

        server.Down = false;
        server.Recordings.Clear();
        Assert.True(await recorder.SyncAsync());
        Assert.Equal(ServerRecorder.Gone, (await f.Rec.ListAsync()).Single().StatusReason);
    }

    [Fact]
    public async Task A_refused_key_leaves_recording_to_this_computer_and_a_failure_is_said()
    {
        using var f = new Fixture();
        var (recorder, server, channel, p) = await Make(f);

        server.Answer = 500;
        await Assert.ThrowsAsync<ServerRecordException>(() => recorder.RecordAsync(Planned(channel), channel));
        Assert.True(await recorder.ServesAsync(p.Id));

        server.Answer = 401;
        Assert.False(await recorder.RecordAsync(Planned(channel), channel));
        Assert.False(await recorder.ServesAsync(p.Id));
        Assert.Empty(await f.Rec.ListAsync());
    }

    [Fact]
    public async Task Without_a_key_nothing_goes_to_the_server()
    {
        using var f = new Fixture();
        var (recorder, server, channel, _) = await Make(f, key: null);
        Assert.False(await recorder.RecordAsync(Planned(channel), channel));
        Assert.False(await recorder.SeriesRuleAsync(channel, "News"));
        Assert.Empty(server.Calls);
    }

    [Fact]
    public async Task A_series_rule_goes_to_the_server_with_its_guide_id()
    {
        using var f = new Fixture();
        var (recorder, server, channel, _) = await Make(f);
        Assert.True(await recorder.SeriesRuleAsync(channel, "News & Weather"));
        await recorder.RemoveSeriesRuleAsync(channel, "News & Weather");
        Assert.Contains("POST /api/channels/series-rules/evaluate/", server.Calls);
        Assert.Contains("DELETE /api/channels/series-rules/?tvg_id=bbc1&title=News%20%26%20Weather", server.Calls);
    }

    [Fact]
    public void The_key_travels_to_a_follower_as_its_login_and_never_into_a_backup_address()
    {
        var file = new BackupFile { Playlists = { new BPlaylist { Name = "Home", Type = "Dispatcharr", Url = "http://box.local:9191" } } };
        var there = SyncConverter.FromAndroid(SyncConverter.ToAndroid(file, new (string?, string?)[] { (null, "secret") })).Playlists.Single();
        Assert.Equal(("Dispatcharr", "", "secret"), (there.Playlist.Type, there.Username, there.Password));
        Assert.DoesNotContain("secret", SyncConverter.ToAndroidBackupJson(file));
        Assert.False(file.Playlists[0].NeedsLogin);
    }

    /// <summary>A file server that answers a range and wants the key.</summary>
    private sealed class Files : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (!req.Headers.TryGetValues("X-API-Key", out var k) || k.Single() != "secret") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            var all = Encoding.ASCII.GetBytes("0123456789");
            var from = (int?)req.Headers.Range?.Ranges.Single().From;
            var resp = new HttpResponseMessage(from == null ? HttpStatusCode.OK : HttpStatusCode.PartialContent) { Content = new ByteArrayContent(all[(from ?? 0)..]) };
            if (from is { } f) resp.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(f, 9, 10);
            return Task.FromResult(resp);
        }
    }

    [Fact]
    public async Task The_relay_adds_the_key_and_passes_ranges_on()
    {
        using var relay = new HeaderRelay(new HttpClient(new Files()), new Uri("http://box.local/file"), new Dictionary<string, string> { ["X-API-Key"] = "secret" });
        using var http = new HttpClient();
        Assert.Equal("0123456789", await http.GetStringAsync(relay.Url));

        var req = new HttpRequestMessage(HttpMethod.Get, relay.Url);
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(6, null);
        using var resp = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.PartialContent, resp.StatusCode);
        Assert.Equal("bytes 6-9/10", resp.Content.Headers.ContentRange!.ToString());
        Assert.Equal("6789", await resp.Content.ReadAsStringAsync());

        using var other = await http.GetAsync(new Uri(relay.Url, "/guess"));
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }
}
