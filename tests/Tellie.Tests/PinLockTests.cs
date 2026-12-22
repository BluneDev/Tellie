using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Epg;
using Tellie.Core.Parsing;
using Tellie.Data.Services;
using Tellie.Core.Models;
using Tellie.Playback;

namespace Tellie.Tests;

/// <summary>The PIN either locks the whole app or only what has been chosen: channels, categories, unrated, over the age limit.</summary>
public class PinLockTests
{
    private static (ParentalService Parental, List<string> Asked) Make(Fixture f, bool lockApp = false, string? entry = "1234")
    {
        f.Settings.Update(s => { s.PinHash = Tellie.Core.Security.Pin.Hash("1234"); s.ParentalOn = true; s.LockApp = lockApp; });
        var parental = new ParentalService(f.Settings, f.Cat);
        var asked = new List<string>();
        parental.AskPin = reason => { asked.Add(reason); var e = entry; if (e != "1234") entry = null; return e; };
        return (parental, asked);
    }

    private static PlaybackService Playback(Fixture f, ParentalService parental)
    {
        var http = new HttpClient();
        var providers = new ProviderCache(f.Providers);
        var index = new ChannelIndex(f.Cat);
        var status = new StatusService();
        var links = new StreamLinks(http);
        var recordings = new RecordingService(f.Rec, f.Rules, f.Cat, f.Epg, providers, index, f.Settings, status, http, links, new ServerRecorder(f.Rec, f.Providers, f.Cat));
        return new PlaybackService(new PlayerService(), providers, index, f.Cat, f.User, parental, recordings, f.Settings, status, links, f.Epg);
    }

    private static async Task<Channel> AChannel(Fixture f)
    {
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One"));
        return (await f.Cat.GetAllChannelsAsync(pid)).Single();
    }

    [Fact]
    public async Task A_film_marked_watched_while_it_plays_on_stays_watched()
    {
        using var f = new Fixture();
        using var play = Playback(f, new ParentalService(f.Settings, f.Cat));
        var channel = await AChannel(f);
        await play.PlayMovieAsync(new Movie { Id = 7, ProviderId = channel.ProviderId, Name = "Film", StreamUrl = "http://127.0.0.1:9/film.mp4" });
        var playing = play.Current!;

        play.MarkedByHand(channel.ProviderId, Kind.Movie, 7, "", watched: true);
        await f.User.SaveProgressAsync(new Progress { ProviderId = channel.ProviderId, Kind = Kind.Movie, ItemId = 7, Completed = true });
        await play.SaveProgressAsync(playing, 60_000, 600_000, completed: false); // as it does every ten seconds, and on Stop
        Assert.True((await f.User.GetProgressAsync(channel.ProviderId, Kind.Movie, 7))!.Completed);

        play.MarkedByHand(channel.ProviderId, Kind.Movie, 7, "", watched: false); // taken back: the place is kept again
        await play.SaveProgressAsync(playing, 90_000, 600_000, completed: false);
        Assert.Equal(90_000, (await f.User.GetProgressAsync(channel.ProviderId, Kind.Movie, 7))!.PositionMs);
    }

    [Fact]
    public void The_app_starts_locked_and_only_the_pin_opens_it()
    {
        using var f = new Fixture();
        var (p, _) = Make(f, lockApp: true);
        Assert.True(p.AppLocked);
        Assert.NotNull(p.TryOpen("0000"));
        Assert.True(p.AppLocked);
        Assert.Null(p.TryOpen("1234"));
        Assert.False(p.AppLocked);
        p.LockTheApp();
        Assert.True(p.AppLocked);
    }

    [Fact]
    public void Three_wrong_pins_at_the_door_make_it_wait()
    {
        using var f = new Fixture();
        var (p, _) = Make(f, lockApp: true);
        p.TryOpen("0000"); p.TryOpen("0000"); p.TryOpen("0000");
        Assert.Contains("Try again in", p.TryOpen("1234"));
        Assert.True(p.AppLocked);
    }

    [Fact]
    public void Switching_the_app_lock_on_does_not_shut_out_whoever_is_using_it()
    {
        using var f = new Fixture();
        var (p, _) = Make(f);
        f.Settings.Update(s => s.LockApp = true);
        Assert.False(p.AppLocked);
        p.LockTheApp();
        Assert.True(p.AppLocked);
    }

    [Fact]
    public void Opening_the_app_does_not_open_the_things_that_are_locked_inside_it()
    {
        using var f = new Fixture();
        var (p, _) = Make(f, lockApp: true);
        p.TryOpen("1234");
        Assert.False(p.IsUnlocked);
    }

    [Fact]
    public async Task Nothing_plays_and_nothing_is_asked_while_the_app_is_locked()
    {
        using var f = new Fixture();
        var channel = await AChannel(f);
        var (p, asked) = Make(f, lockApp: true);
        using var play = Playback(f, p);
        Assert.False(await play.PlayChannelAsync(channel));
        Assert.False(await play.PlayMovieAsync(new Movie { Id = 1, ProviderId = channel.ProviderId, Name = "Film", StreamUrl = "http://film" }));
        play.PlayFile("nowhere.ts", "A recording");
        Assert.Null(play.Current);
        Assert.Empty(asked);
    }

    [Fact]
    public async Task A_locked_category_asks_for_its_films_wherever_they_are_opened_from()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One"));
        var category = (await f.Cat.GetCategoriesAsync(null, Kind.Live, includeHidden: true)).First();
        var (p, asked) = Make(f, entry: null);
        using var play = Playback(f, p);
        Assert.True(await play.AllowVodAsync(category.Id, "m:1", "Film"));
        await p.SetCategoryLockAsync(category.Id, true);
        Assert.False(await play.AllowVodAsync(category.Id, "m:1", "Film"));
        Assert.Single(asked);
        var channel = (await f.Cat.GetAllChannelsAsync(pid)).Single();
        Assert.False(await play.PlayChannelAsync(channel));
    }

    [Fact]
    public async Task With_unrated_locked_a_channel_without_a_guide_and_a_film_both_ask()
    {
        using var f = new Fixture();
        var channel = await AChannel(f);
        f.Settings.Update(s => s.LockUnrated = true);
        var (p, asked) = Make(f, entry: null);
        using var play = Playback(f, p);
        Assert.True(await play.RatedNowAsync(channel));
        Assert.False(await play.PlayChannelAsync(channel));
        Assert.False(await play.AllowVodAsync(null, "m:1", "Film"));
        Assert.Equal(2, asked.Count);
        Assert.Contains("\"Film\" has no age rating", asked[1]);
    }

    [Fact]
    public async Task With_unrated_left_open_films_do_not_ask()
    {
        using var f = new Fixture();
        var (p, asked) = Make(f);
        using var play = Playback(f, p);
        Assert.True(await play.AllowVodAsync(null, "m:1", "Film"));
        Assert.Empty(asked);
    }

    [Fact]
    public void Changing_the_locks_asks_once_a_visit_and_unlocks_nothing()
    {
        using var f = new Fixture();
        var (p, asked) = Make(f);
        Assert.True(p.AllowChanges());
        Assert.True(p.AllowChanges());
        Assert.Single(asked);
        Assert.False(p.IsUnlocked);
        p.EndChanges();
        p.AllowChanges();
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public async Task A_playlist_update_keeps_a_category_locked()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One"));
        var category = (await f.Cat.GetCategoriesAsync(null, Kind.Live, includeHidden: true)).First();
        var (p, _) = Make(f);
        await p.SetCategoryLockAsync(category.Id, true);
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One"));
        Assert.Contains(await f.Cat.GetCategoriesAsync(null, Kind.Live, includeHidden: true), c => c.ParentalLock);
    }

    [Fact]
    public void The_backup_word_opens_as_well_as_the_pin()
    {
        using var f = new Fixture();
        var (p, _) = Make(f, lockApp: true);
        p.SetWord("Teapot");
        var screen = new LockViewModel(p);
        Assert.Null(p.TryOpen(" teapot "));
        p.LockTheApp();
        foreach (var d in "1234") screen.Type(d);
        Assert.Equal("●●●●", screen.Dots);
        screen.Submit();
        Assert.False(screen.Locked);
        p.ClearPin();
        Assert.False(p.HasWord);
        Assert.False(f.Settings.Current.LockApp);
    }
}
