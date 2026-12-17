using System.Net;
using System.Text;
using Tellie.Data.Services;
using Tellie.Playback;
using Xunit;

namespace Tellie.Tests;

/// <summary>
/// Some providers answer an https address by sending the player to a plain http one. HttpClient will not take that
/// step by itself, so every place that fetches a stream has to.
/// </summary>
public class RedirectTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tellie-redirect-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class Server(Func<Uri, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(answer(request.RequestUri!));
        }
    }

    private static HttpResponseMessage SentOn(string to) => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(to, UriKind.RelativeOrAbsolute) } };

    private static HttpResponseMessage Body(string text, string type = "video/mp4")
    {
        var content = new ByteArrayContent(Encoding.ASCII.GetBytes(text));
        content.Headers.ContentType = new(type);
        return new(HttpStatusCode.OK) { Content = content };
    }

    [Fact]
    public async Task A_download_follows_a_redirect_from_https_to_http()
    {
        var server = new Server(u => u.Scheme == "https" ? SentOn("http://other/film.mp4") : Body("0123456789"));
        var target = Path.Combine(_dir, "film.mp4");
        await FileDownloader.DownloadAsync(new HttpClient(server), "https://host/film.mp4", target, null, null, CancellationToken.None);
        Assert.Equal("0123456789", File.ReadAllText(target));
    }

    [Fact]
    public async Task A_recording_follows_the_redirect_and_finds_segments_next_to_where_it_landed()
    {
        var server = new Server(u => u.AbsoluteUri switch
        {
            "https://host/live/1.m3u8" => SentOn("http://other/token/index.m3u8"),
            "http://other/token/index.m3u8" => Body("#EXTM3U\n#EXT-X-TARGETDURATION:2\n#EXTINF:2,\nseg1.ts\n#EXT-X-ENDLIST\n", "application/vnd.apple.mpegurl"),
            "http://other/token/seg1.ts" => Body("picture"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var path = Path.Combine(_dir, "rec.ts");
        var outcome = await new StreamRecorder(new HttpClient(server)).RecordAsync("https://host/live/1.m3u8", path, null, null, CancellationToken.None);
        Assert.Null(outcome.Problem);
        Assert.Equal("picture", File.ReadAllText(path));
    }

    [Fact]
    public async Task Redirects_that_go_round_in_a_circle_are_given_up()
    {
        var server = new Server(_ => SentOn("http://host/again"));
        var ex = await Assert.ThrowsAsync<DownloadException>(() =>
            FileDownloader.DownloadAsync(new HttpClient(server), "https://host/film.mp4", Path.Combine(_dir, "f.mp4"), null, null, CancellationToken.None));
        Assert.Contains("302", ex.Message);
        Assert.InRange(server.Asked.Count, 2, 8);
    }
}
