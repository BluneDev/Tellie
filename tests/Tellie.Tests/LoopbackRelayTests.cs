using System.Net;
using System.Text;
using Tellie.Playback;
using Xunit;

namespace Tellie.Tests;

/// <summary>The video engine only buffers properly what it fetches itself, so our reader's stream is handed to it over this PC.</summary>
public class LoopbackRelayTests
{
    private static readonly HttpClient Http = new();

    private static LoopbackRelay Relay(string content) => new(new MemoryStream(Encoding.ASCII.GetBytes(content)));

    [Fact]
    public async Task Hands_the_whole_stream_to_whoever_asks()
    {
        using var relay = Relay("0123456789");
        Assert.StartsWith("http://127.0.0.1:", relay.Url.AbsoluteUri);
        Assert.Equal("0123456789", await Http.GetStringAsync(relay.Url));
    }

    [Fact]
    public async Task Only_answers_its_own_unguessable_address()
    {
        using var relay = Relay("secret");
        using var reply = await Http.GetAsync(new Uri(relay.Url, "/live.ts"));
        Assert.Equal(HttpStatusCode.NotFound, reply.StatusCode);
    }

    [Fact]
    public async Task A_stream_with_nothing_in_it_is_reported_as_a_failure()
    {
        using var relay = Relay("");
        using var reply = await Http.GetAsync(relay.Url);
        Assert.Equal(HttpStatusCode.BadGateway, reply.StatusCode);
    }
}
