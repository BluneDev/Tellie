using Tellie.Core.Models;

namespace Tellie.Tests;

/// <summary>A playlist that accepts its server's own certificate must say so for everything it plays, not only channels.</summary>
public class SelfSignedPlaybackTests
{
    [Fact]
    public async Task Films_and_episodes_carry_the_playlists_certificate_choice()
    {
        using var f = new Fixture();
        using var play = PlaybackChoicesTests.Playback(f);
        var pid = await f.Providers.SaveAsync(new Provider
        {
            Name = "P", Type = ProviderType.Xtream, Url = "https://host.example", Username = "bob", Password = "pw", AllowSelfSigned = true,
        });
        var film = new Movie { ProviderId = pid, RemoteId = "m1", Name = "A Film", StreamUrl = "https://host.example/film.mp4" };
        var series = new Series { Id = 1, ProviderId = pid, RemoteId = "s1", Name = "A Series" };
        var episode = new Episode { RemoteId = "e1", Season = 1, Number = 1, StreamUrl = "https://host.example/e1.mp4" };

        Assert.True(await play.PlayMovieAsync(film));
        Assert.True(play.Engine.Requested!.AllowSelfSigned);

        play.Engine.Stop();
        Assert.True(await play.PlayEpisodeAsync(series, new[] { episode }, episode));
        Assert.EndsWith("/e1.mp4", play.Engine.Requested!.Url);
        Assert.True(play.Engine.Requested!.AllowSelfSigned);
    }
}
