using System.Net;
using Tellie.Core.Sports;

namespace Tellie.Tests;

public class EspnAddressTests
{
    private sealed class Recorder : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
        }
    }

    private sealed class NoErgast : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(request.RequestUri!.Host == "api.jolpi.ca"
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"children":[{"standings":{"entries":[{"athlete":{"displayName":"Kimi Antonelli"},"stats":[{"name":"rank","displayValue":"1"},{"name":"championshipPts","displayValue":"442"}]}]}}]}""")
                });
    }

    [Fact]
    public async Task Formula_1_drivers_come_from_ESPN_when_the_other_source_refuses()
    {
        var espn = new EspnClient(new HttpClient(new NoErgast()));
        var row = Assert.Single(await espn.GetF1DriversAsync());
        Assert.Equal(("Kimi Antonelli", "442", 1), (row.Team, row.Points, row.Rank));
        Assert.Null(espn.Problem);
    }

    /// <summary>ESPN refuses apps at site.api.espn.com (403) and answers the same requests at site.web.api.espn.com.</summary>
    [Fact]
    public async Task Games_and_tables_are_asked_for_at_the_address_that_answers()
    {
        var recorder = new Recorder();
        var espn = new EspnClient(new HttpClient(recorder));
        await espn.GetGamesAsync(EspnClient.Leagues[0]);
        await espn.GetStandingsAsync(EspnClient.Leagues[0]);
        Assert.Equal(new[] { "site.web.api.espn.com", "site.web.api.espn.com" }, recorder.Asked.Select(u => u.Host));
    }
}
