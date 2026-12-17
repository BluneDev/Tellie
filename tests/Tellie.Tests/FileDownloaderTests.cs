using System.Net;
using System.Text;
using Tellie.Data.Services;
using Xunit;

namespace Tellie.Tests;

public class FileDownloaderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tellie-dl-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<long?> RangeStarts { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RangeStarts.Add(request.Headers.Range?.Ranges.First().From);
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Reply(HttpStatusCode code, string body, string type = "video/mp4", long? claimed = null)
    {
        var content = new ByteArrayContent(Encoding.ASCII.GetBytes(body));
        content.Headers.ContentType = new(type);
        if (claimed != null) content.Headers.ContentLength = claimed;
        return new HttpResponseMessage(code) { Content = content };
    }

    private string Target => Path.Combine(_dir, "film.mp4");
    private Task Run(Server server, string url = "http://host/film.mp4") =>
        FileDownloader.DownloadAsync(new HttpClient(server), url, Target, null, null, CancellationToken.None);

    [Fact]
    public async Task Saves_the_file_and_leaves_no_part_file()
    {
        await Run(new Server(_ => Reply(HttpStatusCode.OK, "0123456789")));
        Assert.Equal("0123456789", File.ReadAllText(Target));
        Assert.False(File.Exists(Target + ".part"));
    }

    [Fact]
    public async Task Carries_on_from_a_half_downloaded_file()
    {
        File.WriteAllText(Target + ".part", "01234");
        var server = new Server(_ => Reply(HttpStatusCode.PartialContent, "56789"));
        await Run(server);
        Assert.Equal(5, server.RangeStarts.Single());
        Assert.Equal("0123456789", File.ReadAllText(Target));
    }

    [Fact]
    public async Task Starts_again_when_the_server_ignores_the_range()
    {
        File.WriteAllText(Target + ".part", "junk");
        await Run(new Server(_ => Reply(HttpStatusCode.OK, "0123456789")));
        Assert.Equal("0123456789", File.ReadAllText(Target));
    }

    [Fact]
    public async Task Refuses_an_error_page()
    {
        var ex = await Assert.ThrowsAsync<DownloadException>(() => Run(new Server(_ => Reply(HttpStatusCode.OK, "<html>limit reached</html>", "text/html"))));
        Assert.Contains("web page", ex.Message);
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public async Task Refuses_a_streaming_playlist()
    {
        await Assert.ThrowsAsync<DownloadException>(() => Run(new Server(_ => Reply(HttpStatusCode.OK, "#EXTM3U", "application/vnd.apple.mpegurl")), "http://host/film.m3u8"));
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public async Task A_cut_off_download_is_kept_to_resume_and_not_called_complete()
    {
        await Assert.ThrowsAsync<DownloadException>(() => Run(new Server(_ => Reply(HttpStatusCode.OK, "01234", claimed: 10))));
        Assert.False(File.Exists(Target));
        Assert.Equal("01234", File.ReadAllText(Target + ".part"));
    }

    [Fact]
    public async Task A_refusal_says_what_the_server_said()
    {
        var ex = await Assert.ThrowsAsync<DownloadException>(() => Run(new Server(_ => Reply(HttpStatusCode.Forbidden, "no"))));
        Assert.Contains("403", ex.Message);
    }
}
