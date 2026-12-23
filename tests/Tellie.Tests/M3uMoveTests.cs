using Tellie.Core.Models;
using Tellie.Core.Parsing;
using Tellie.Data;

namespace Tellie.Tests;

/// <summary>Video files an earlier version listed as Live TV are films and shows now: what was marked on them follows.</summary>
public class M3uMoveTests
{
    private const string Film = "http://x/tide.mp4", Episode = "http://x/night.mkv", Live = "http://x/1.ts";

    private const string List = "#EXTM3U\n#EXTINF:-1 group-title=\"Films\",The Long Tide\n" + Film
        + "\n#EXTINF:-1 group-title=\"Shows\",Night Desk S01E01\n" + Episode
        + "\n#EXTINF:-1 group-title=\"News\",Harbour News\n" + Live + "\n";

    /// <summary>The playlist as the earlier version saved it: everything a channel.</summary>
    private static async Task<(Fixture F, long Id)> OldAsync()
    {
        var f = new Fixture();
        var p = new Provider { Name = "List", Type = ProviderType.M3u, Url = "http://x/list.m3u" };
        await f.Providers.SaveAsync(p);
        var data = new CatalogueData { Kinds = { Kind.Live } };
        foreach (var (group, name, url) in new[] { ("Films", "The Long Tide", Film), ("Shows", "Night Desk S01E01", Episode), ("News", "Harbour News", Live) })
        {
            data.Categories.Add(new Category { Kind = Kind.Live, RemoteId = group, Name = group });
            data.Channels.Add(new Channel { RemoteId = url, Name = name, StreamUrl = url, CategoryRemoteId = group });
        }
        await f.Cat.SaveCatalogueAsync(p.Id, data);
        return (f, p.Id);
    }

    private static async Task RefreshAsync(Fixture f, long id)
    {
        var r = await M3uParser.ParseAsync(List);
        await f.Cat.SaveCatalogueAsync(id, new CatalogueData { Kinds = { Kind.Live, Kind.Movie, Kind.Series }, Categories = r.Categories, Channels = r.Channels, Movies = r.Movies, Series = r.Series, Episodes = r.Episodes });
    }

    private static async Task<Channel> ChannelAsync(Fixture f, long id, string url) =>
        (await f.Cat.GetAllChannelsAsync()).Single(c => c.ProviderId == id && c.StreamUrl == url);

    private static async Task<Category> GroupAsync(Fixture f, long id, Kind kind, string remoteId) =>
        (await f.Cat.GetCategoriesAsync(id, kind, includeHidden: true)).Single(c => c.RemoteId == remoteId);

    [Fact]
    public async Task Favourites_move_to_the_film_and_the_show()
    {
        var (f, id) = await OldAsync();
        using var _ = f;
        foreach (var url in new[] { Film, Episode, Live }) await f.User.ToggleFavouriteAsync(id, Kind.Live, (await ChannelAsync(f, id, url)).Id);

        await RefreshAsync(f, id);

        Assert.Equal("The Long Tide", Assert.Single(await f.User.GetFavouriteMoviesAsync(id)).Name);
        var show = Assert.Single(await f.Cat.GetSeriesAsync(null, id, default));
        Assert.Equal(show.Id, Assert.Single(await f.User.GetFavouriteIdsAsync(Kind.Series)));
        Assert.Equal("Harbour News", Assert.Single(await f.User.GetFavouriteChannelsAsync(id)).Name);
    }

    [Fact]
    public async Task A_marked_group_stays_marked_under_films()
    {
        var (f, id) = await OldAsync();
        using var _ = f;
        var group = await GroupAsync(f, id, Kind.Live, "Films");
        await f.Cat.UpdateCategoryAsync(group.Id, hidden: true, pinned: true, parentalLock: true);
        await f.Cat.RenameCategoryAsync(group.Id, "Late Films");

        await RefreshAsync(f, id);

        var moved = await GroupAsync(f, id, Kind.Movie, "Films");
        Assert.True(moved.Hidden);
        Assert.True(moved.Pinned);
        Assert.True(moved.ParentalLock);
        Assert.Equal("Late Films", moved.DisplayName);
        Assert.False((await GroupAsync(f, id, Kind.Series, "Shows")).Hidden);
    }

    [Fact]
    public async Task A_pin_on_one_entry_locks_the_group_it_lands_in()
    {
        var (f, id) = await OldAsync();
        using var _ = f;
        var channel = await ChannelAsync(f, id, Film);
        channel.ParentalLock = true;
        await f.Cat.UpdateChannelAsync(channel);

        await RefreshAsync(f, id);

        Assert.True((await GroupAsync(f, id, Kind.Movie, "Films")).ParentalLock);
        Assert.False((await GroupAsync(f, id, Kind.Series, "Shows")).ParentalLock);
    }

    [Fact]
    public async Task A_locked_live_group_locks_a_film_group_already_there()
    {
        var (f, id) = await OldAsync();
        using var _ = f;
        var films = new CatalogueData { Kinds = { Kind.Movie }, Categories = { new Category { Kind = Kind.Movie, RemoteId = "Films", Name = "Films" } } };
        films.Movies.Add(new Movie { RemoteId = "http://x/movie/9", Name = "Coast Road", StreamUrl = "http://x/movie/9", CategoryRemoteId = "Films" });
        await f.Cat.SaveCatalogueAsync(id, films);
        await f.Cat.UpdateCategoryAsync((await GroupAsync(f, id, Kind.Live, "Films")).Id, hidden: true, parentalLock: true);

        await RefreshAsync(f, id);

        var there = await GroupAsync(f, id, Kind.Movie, "Films");
        Assert.True(there.ParentalLock);
        Assert.False(there.Hidden); // what was chosen for the film group itself stands
    }

    [Fact]
    public async Task It_happens_once()
    {
        var (f, id) = await OldAsync();
        using var _ = f;
        await f.Cat.UpdateCategoryAsync((await GroupAsync(f, id, Kind.Live, "Films")).Id, hidden: true);
        await f.User.ToggleFavouriteAsync(id, Kind.Live, (await ChannelAsync(f, id, Film)).Id);
        await RefreshAsync(f, id);
        await f.Cat.UpdateCategoryAsync((await GroupAsync(f, id, Kind.Movie, "Films")).Id, hidden: false);
        await f.User.ToggleFavouriteAsync(id, Kind.Movie, Assert.Single(await f.User.GetFavouriteMoviesAsync(id)).Id);

        await RefreshAsync(f, id);

        Assert.False((await GroupAsync(f, id, Kind.Movie, "Films")).Hidden);
        Assert.Empty(await f.User.GetFavouriteMoviesAsync(id));
    }

    [Fact]
    public async Task A_hidden_live_group_leaves_a_film_group_of_the_same_name_alone()
    {
        var f = new Fixture();
        using var _ = f;
        var p = new Provider { Name = "Login", Type = ProviderType.Xtream, Url = "http://x" };
        await f.Providers.SaveAsync(p);
        var live = new CatalogueData
        {
            Kinds = { Kind.Live },
            Categories = { new Category { Kind = Kind.Live, RemoteId = "5", Name = "News" } },
            Channels = { new Channel { RemoteId = "1", Name = "Harbour News", StreamUrl = "http://x/live/1.ts", CategoryRemoteId = "5" } },
        };
        await f.Cat.SaveCatalogueAsync(p.Id, live);
        await f.Cat.UpdateCategoryAsync((await GroupAsync(f, p.Id, Kind.Live, "5")).Id, hidden: true);

        live.Kinds.Add(Kind.Movie);
        live.Categories.Add(new Category { Kind = Kind.Movie, RemoteId = "5", Name = "Drama" });
        live.Movies.Add(new Movie { RemoteId = "9", Name = "The Long Tide", StreamUrl = "http://x/movie/9.mp4", CategoryRemoteId = "5" });
        await f.Cat.SaveCatalogueAsync(p.Id, live);

        Assert.False((await GroupAsync(f, p.Id, Kind.Movie, "5")).Hidden);
    }
}
