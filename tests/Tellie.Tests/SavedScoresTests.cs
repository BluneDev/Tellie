using System.Net;
using Tellie.Core.Sports;
using Xunit;

namespace Tellie.Tests;

/// <summary>Scores are kept on disk, so SportsHub can show the last ones at once and then refresh them.</summary>
public sealed class SavedScoresTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tellie-scores-" + Guid.NewGuid().ToString("N"));
    private static readonly League League = EspnClient.LeagueFor("eng.1");

    private sealed class Service : HttpMessageHandler
    {
        public int Asked;
        public bool Down;
        public string Team = "Arsenal";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked++;
            if (Down) throw new HttpRequestException("no network");
            var body = """{"standings":{"entries":[{"team":{"id":"1","displayName":"NAME"},"stats":[]}]}}""".Replace("NAME", Team);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private EspnClient Client(Service service) => new(new HttpClient(service), _folder);

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    [Fact]
    public async Task The_last_answer_is_there_next_time_without_asking()
    {
        var service = new Service();
        await Client(service).GetStandingsAsync(League);
        var later = Client(service); // as after a restart

        using (later.ServeSaved())
            Assert.Equal("Arsenal", Assert.Single(await later.GetStandingsAsync(League)).Team);
        Assert.Equal(1, service.Asked);
    }

    [Fact]
    public async Task With_nothing_saved_there_is_nothing_and_no_request()
    {
        var service = new Service();
        var espn = Client(service);

        using (espn.ServeSaved()) Assert.Empty(await espn.GetStandingsAsync(League));
        Assert.Equal(0, service.Asked);
    }

    [Fact]
    public async Task Afterwards_the_service_is_asked_again()
    {
        var service = new Service();
        await Client(service).GetStandingsAsync(League);
        service.Team = "Chelsea";
        var later = Client(service);
        using (later.ServeSaved()) await later.GetStandingsAsync(League);

        Assert.Equal("Chelsea", Assert.Single(await later.GetStandingsAsync(League)).Team);
    }

    [Fact]
    public async Task When_the_service_cannot_be_reached_the_saved_answer_stands()
    {
        var service = new Service();
        await Client(service).GetStandingsAsync(League);
        service.Down = true;
        var later = Client(service);

        Assert.Equal("Arsenal", Assert.Single(await later.GetStandingsAsync(League)).Team);
        Assert.NotNull(later.Problem);
    }
}
