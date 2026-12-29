using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Data.Services;
using Tellie.Playback;

namespace Tellie.Tests;

/// <summary>Back to the last channel, starting on a favourite, and the language films are played in.</summary>
public class PlaybackChoicesTests
{
    internal static PlaybackService Playback(Fixture f)
    {
        var http = new HttpClient();
        var providers = new ProviderCache(f.Providers);
        var index = new ChannelIndex(f.Cat);
        var status = new StatusService();
        var links = new StreamLinks(http);
        var recordings = new RecordingService(f.Rec, f.Rules, f.Cat, f.Epg, providers, index, f.Settings, status, http, links, new ServerRecorder(f.Rec, f.Providers, f.Cat));
        return new PlaybackService(new PlayerService(), providers, index, f.Cat, f.User, new ParentalService(f.Settings, f.Cat), recordings, f.Settings, status, links, f.Epg);
    }

    private static async Task<(Channel First, Channel Second)> TwoChannels(Fixture f)
    {
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One", "ITV"));
        var all = (await f.Cat.GetAllChannelsAsync(pid)).OrderBy(c => c.Number).ToList();
        return (all[0], all[1]);
    }

    [Fact]
    public async Task The_last_channel_is_the_one_watched_before_this_one()
    {
        using var f = new Fixture();
        using var play = Playback(f);
        var (first, second) = await TwoChannels(f);

        await play.PlayChannelAsync(first);
        await play.PlayChannelAsync(first); // the same one again is not a change
        Assert.False(play.HasLastChannel);
        Assert.False(await play.LastChannelAsync());

        await play.PlayChannelAsync(second);
        Assert.True(await play.LastChannelAsync());
        Assert.Equal(first.Id, play.Current!.Channel!.Id);
        Assert.True(await play.LastChannelAsync());
        Assert.Equal(second.Id, play.Current!.Channel!.Id);
    }

    [Fact]
    public async Task Opening_goes_to_the_first_favourite_only_when_asked()
    {
        using var f = new Fixture();
        using var play = Playback(f);
        var (first, second) = await TwoChannels(f);
        f.Settings.Update(s => s.LastLiveChannelId = first.Id);

        f.Settings.Update(s => s.StartOnFirstFavourite = true);
        Assert.Equal(first.Id, await play.StartChannelIdAsync()); // no favourites yet: the last channel

        await f.User.ToggleFavouriteAsync(second.ProviderId, Kind.Live, second.Id);
        Assert.Equal(second.Id, await play.StartChannelIdAsync());
        f.Settings.Update(s => s.StartOnFirstFavourite = false);
        Assert.Equal(first.Id, await play.StartChannelIdAsync());
        f.Settings.Update(s => s.LastChannelOnStart = false);
        Assert.Null(await play.StartChannelIdAsync());
    }

    [Theory]
    [InlineData("fr", "fr,fre,fra")]
    [InlineData("en", "en,eng")]
    [InlineData(null, null)]
    [InlineData("", null)]
    public void A_language_is_asked_for_by_every_code_a_file_may_use(string? code, string? expected) =>
        Assert.Equal(expected, AudioLanguages.ForPlayer(code));
}
