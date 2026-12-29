using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Channels;
using Tellie.Core.Models;
using Tellie.Data.Services;
using Tellie.Playback;

namespace Tellie.Tests;

/// <summary>Sort by channel number, and numbering from 1 in each category.</summary>
public class ChannelNumberTests
{
    private static PlaybackService Playback(Fixture f)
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
        return (all[0], all[1]); // the playlist's numbers 1 and 2
    }

    [Fact]
    public void Channel_number_order_uses_the_number_you_gave_and_puts_none_last()
    {
        var list = new[]
        {
            new Channel { Name = "c", Number = 30 }, new Channel { Name = "none" },
            new Channel { Name = "a", Number = 90, CustomNumber = 5 }, new Channel { Name = "b", Number = 10 },
        };

        Assert.Equal(new[] { "a", "b", "c", "none" }, ChannelRules.Sort(list, SortBy.Number).Select(c => c.Name));
    }

    [Fact]
    public async Task Counting_from_one_shows_and_dials_the_place_in_the_list()
    {
        using var f = new Fixture();
        using var play = Playback(f);
        var (first, second) = await TwoChannels(f);
        f.Settings.Update(s => s.NumberPerCategory = true);
        play.ZapList = new[] { second, first };

        Assert.Equal(1, play.NumberOf(second));
        Assert.Equal(2, play.NumberOf(first));
        Assert.True(await play.PlayNumberAsync(1));
        Assert.Equal(second.Id, play.Current!.Channel!.Id);
        Assert.False(await play.PlayNumberAsync(3));
    }

    [Fact]
    public async Task With_counting_off_the_playlists_numbers_stay()
    {
        using var f = new Fixture();
        using var play = Playback(f);
        var (first, second) = await TwoChannels(f);
        play.ZapList = new[] { second, first };

        Assert.Equal(1, play.NumberOf(first));
        Assert.True(await play.PlayNumberAsync(1));
        Assert.Equal(first.Id, play.Current!.Channel!.Id);
    }

    [Fact]
    public void A_row_shows_its_place_when_given_one_and_saves_nothing()
    {
        var channel = new Channel { Name = "BBC One", Number = 501 };

        Assert.Equal("501", new ChannelItem(channel, false).Number);
        Assert.Equal("2", new ChannelItem(channel, false) { Place = 2 }.Number);
        Assert.Null(channel.CustomNumber);
    }
}
