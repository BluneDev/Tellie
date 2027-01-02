using Tellie.Core.Models;
using Tellie.Core.Sync;
using Tellie.Data;
using Tellie.Data.Services;

namespace Tellie.Tests;

/// <summary>Films and series hidden one by one.</summary>
public class HiddenTitlesTests
{
    private static CatalogueData Library()
    {
        var d = new CatalogueData { Kinds = { Kind.Movie, Kind.Series } };
        d.Categories.Add(new Category { Kind = Kind.Movie, RemoteId = "m", Name = "Films" });
        d.Categories.Add(new Category { Kind = Kind.Series, RemoteId = "s", Name = "Shows" });
        d.Movies.Add(new Movie { RemoteId = "m1", Name = "Keeper", CategoryRemoteId = "m", StreamUrl = "http://h/m1.mp4" });
        d.Movies.Add(new Movie { RemoteId = "m2", Name = "Rubbish", CategoryRemoteId = "m", StreamUrl = "http://h/m2.mp4" });
        d.Series.Add(new Series { RemoteId = "s1", Name = "Good Show", CategoryRemoteId = "s" });
        d.Series.Add(new Series { RemoteId = "s2", Name = "Bad Show", CategoryRemoteId = "s" });
        return d;
    }

    private static async Task<(Fixture F, long Provider, Movie Film, Series Show)> HiddenAsync()
    {
        var f = new Fixture();
        var id = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(id, Library());
        var film = (await f.Cat.GetMoviesAsync(null, null, CatalogueRepository.VodSortKey.Az)).Single(m => m.Name == "Rubbish");
        var show = (await f.Cat.GetSeriesAsync(null, null, CatalogueRepository.VodSortKey.Az)).Single(s => s.Name == "Bad Show");
        await f.Cat.SetTitleHiddenAsync(Kind.Movie, film.Id, true);
        await f.Cat.SetTitleHiddenAsync(Kind.Series, show.Id, true);
        return (f, id, film, show);
    }

    private static async Task<string[]> Films(Fixture f, long? category = null) =>
        (await f.Cat.GetMoviesAsync(category, null, CatalogueRepository.VodSortKey.Az)).Select(m => m.Name).ToArray();

    private static async Task<string[]> Shows(Fixture f) =>
        (await f.Cat.GetSeriesAsync(null, null, CatalogueRepository.VodSortKey.Az)).Select(s => s.Name).ToArray();

    [Fact]
    public async Task A_hidden_title_is_in_no_list_not_even_its_own_categorys()
    {
        var (f, id, film, _) = await HiddenAsync();
        using var __ = f;

        Assert.Equal(new[] { "Keeper" }, await Films(f));
        Assert.Equal(new[] { "Keeper" }, await Films(f, film.CategoryId));
        Assert.Equal(new[] { "Good Show" }, await Shows(f));
        Assert.Equal(1, (await f.Cat.GetCategoriesAsync(id, Kind.Movie)).Single().Count);
    }

    [Fact]
    public async Task The_hidden_ones_can_be_listed_and_shown_again()
    {
        var (f, _, film, _) = await HiddenAsync();
        using var __ = f;

        var hidden = await f.Cat.GetHiddenMoviesAsync(null);
        Assert.Equal("Rubbish", hidden.Single().Name);
        Assert.True(hidden.Single().Hidden);
        Assert.Equal("Bad Show", (await f.Cat.GetHiddenSeriesAsync(null)).Single().Name);

        await f.Cat.SetTitleHiddenAsync(Kind.Movie, film.Id, false);
        Assert.Equal(new[] { "Keeper", "Rubbish" }, await Films(f));
        Assert.Empty(await f.Cat.GetHiddenMoviesAsync(null));
    }

    [Fact]
    public async Task It_stays_hidden_when_the_playlist_is_downloaded_again()
    {
        var (f, id, _, _) = await HiddenAsync();
        using var __ = f;

        await f.Cat.SaveCatalogueAsync(id, Library());

        Assert.Equal(new[] { "Keeper" }, await Films(f));
        Assert.Equal(new[] { "Good Show" }, await Shows(f));
    }

    [Fact]
    public async Task It_is_left_out_of_search_favourites_and_continue_watching()
    {
        var (f, id, film, show) = await HiddenAsync();
        using var __ = f;
        await f.User.ToggleFavouriteAsync(id, Kind.Movie, film.Id);
        await f.User.ToggleFavouriteAsync(id, Kind.Series, show.Id);
        await f.User.SaveProgressAsync(new Progress { ProviderId = id, Kind = Kind.Movie, ItemId = film.Id, PositionMs = 60_000, DurationMs = 600_000 });
        await f.Search.RebuildAsync(id);

        Assert.Empty(await f.Search.SearchAsync("Rubbish"));
        Assert.Empty(await f.Search.SearchAsync("Bad Show"));
        Assert.Single(await f.Search.SearchAsync("Keeper"));
        Assert.Empty(await f.User.GetFavouriteMoviesAsync());
        Assert.Empty(await f.User.GetFavouriteSeriesAsync());
        Assert.Empty(await f.User.GetContinueWatchingAsync());

        // Shown again, the star and the place are still there.
        await f.Cat.SetTitleHiddenAsync(Kind.Movie, film.Id, false);
        Assert.Single(await f.User.GetFavouriteMoviesAsync());
        Assert.Single(await f.User.GetContinueWatchingAsync());
    }

    [Fact]
    public async Task Its_name_is_not_sent_to_TMDB()
    {
        var (f, _, film, _) = await HiddenAsync();
        using var __ = f;
        var tmdb = new TmdbRepository(f.Db);

        Assert.False(await tmdb.MayBeSentAsync(Kind.Movie, film.Id));
        Assert.Equal(new[] { "Keeper" }, (await tmdb.NamesAsync(Kind.Movie)).Select(n => n.Name));
    }

    [Fact]
    public async Task A_backup_carries_what_is_hidden()
    {
        var (f, id, _, _) = await HiddenAsync();
        using var __ = f;
        var backup = new BackupService(f.Db, f.Providers, f.Settings);

        var file = await backup.BuildAsync();

        var g = new Fixture();
        using var ___ = g;
        var there = await g.AddProvider();
        await g.Cat.SaveCatalogueAsync(there, Library());
        await new BackupService(g.Db, g.Providers, g.Settings).ApplyUserDataAsync(there, file.Playlists.Single());
        Assert.Equal(new[] { "Keeper" }, await Films(g));
        Assert.Equal(new[] { "Good Show" }, await Shows(g));
    }

    [Fact]
    public async Task It_crosses_to_Android_and_back()
    {
        var (f, _, _, _) = await HiddenAsync();
        using var __ = f;
        var file = await new BackupService(f.Db, f.Providers, f.Settings).BuildAsync(await f.Providers.ListAsync(), forAndroid: true);

        var json = SyncConverter.ToAndroidBackupJson(file);
        var got = SyncConverter.FromAndroidBackup(json).Playlists.Single().Playlist;

        Assert.Contains("\"hiddenTitles\"", json);
        Assert.Equal(new[] { "Movie m2", "Series s2" }, got.HiddenTitles!.Select(t => $"{t.Kind} {t.RemoteId}").Order());
    }

    [Fact]
    public async Task Sync_takes_over_what_the_other_box_says_and_an_older_box_says_nothing()
    {
        var (f, id, _, _) = await HiddenAsync();
        using var __ = f;
        var service = new BackupService(f.Db, f.Providers, f.Settings);
        var file = await service.BuildAsync();

        // A box that has not heard of hiding titles sends no list: what is hidden here stays hidden.
        file.Playlists.Single().HiddenTitles = null;
        await service.ApplyUserDataAsync(id, file.Playlists.Single(), replace: true);
        Assert.Equal(new[] { "Keeper" }, await Films(f));

        // An empty list is a box that shows everything.
        file.Playlists.Single().HiddenTitles = new();
        await service.ApplyUserDataAsync(id, file.Playlists.Single(), replace: true);
        Assert.Equal(new[] { "Keeper", "Rubbish" }, await Films(f));
    }
}
