using System.Net;
using System.Text;
using Dapper;
using Tellie.Core.Backup;
using Tellie.Core.Models;
using Tellie.Core.Parsing;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.Data.Services;
using Rec = Tellie.Core.Models.Recording;

namespace Tellie.Tests;

/// <summary>Reversible "encryption" so tests can prove the database never holds the plain value.</summary>
internal sealed class ReverseProtector : ICredentialProtector
{
    public string Protect(string plain) => "enc:" + new string(plain.Reverse().ToArray());
    public string Unprotect(string stored) => stored.StartsWith("enc:") ? new string(stored[4..].Reverse().ToArray()) : stored;
}

internal sealed class Fixture : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tellie-t-" + Guid.NewGuid().ToString("N"));
    public Database Db;
    public ICredentialProtector Protector = new ReverseProtector();
    public ProviderRepository Providers;
    public CatalogueRepository Cat;
    public EpgRepository Epg;
    public UserDataRepository User;
    public RecordingRepository Rec;
    public SearchRepository Search;
    public RecordingRuleRepository Rules;
    public SettingsStore Settings;

    public Fixture()
    {
        Db = new Database(Path.Combine(_dir, "t.db"));
        Providers = new(Db, Protector); Cat = new(Db); Epg = new(Db); User = new(Db); Rec = new(Db); Search = new(Db); Rules = new(Db);
        Settings = new(Path.Combine(_dir, "settings.json"));
    }

    public async Task<long> AddProvider(string name = "P", ProviderType t = ProviderType.Xtream) =>
        await Providers.SaveAsync(new Provider { Name = name, Type = t, Url = "http://host.example", Username = "bob", Password = "pw" });

    public static CatalogueData Data(params string[] channelNames)
    {
        var d = new CatalogueData { Kinds = { Kind.Live } };
        d.Categories.Add(new Category { Kind = Kind.Live, RemoteId = "1", Name = "UK" });
        var i = 0;
        foreach (var n in channelNames) d.Channels.Add(new Channel { RemoteId = "c" + ++i, Name = n, Number = i, CategoryRemoteId = "1", StreamUrl = $"http://h/{i}.ts", TvgId = "id" + i });
        return d;
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public class ProviderRepositoryTests
{
    [Fact]
    public async Task Credentials_are_protected_in_the_database_and_read_back_plain()
    {
        using var f = new Fixture();
        var id = await f.AddProvider();
        await using var c = await f.Db.OpenAsync();
        var raw = await c.QuerySingleAsync<(string Url, string Username, string Password)>("SELECT url AS Url, username AS Username, password AS Password FROM provider WHERE id=@id", new { id });
        Assert.StartsWith("enc:", raw.Url); Assert.StartsWith("enc:", raw.Username); Assert.StartsWith("enc:", raw.Password);
        Assert.Equal("enc:wp", raw.Password); // went through the protector, not stored as typed
        var p = await f.Providers.GetAsync(id);
        Assert.Equal(("http://host.example", "bob", "pw"), (p!.Url, p.Username, p.Password));
    }

    [Fact]
    public async Task Delete_cascades_to_content()
    {
        using var f = new Fixture();
        var id = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(id, Fixture.Data("A", "B"));
        await f.Providers.DeleteAsync(id);
        await using var c = await f.Db.OpenAsync();
        Assert.Equal(0, await c.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM channel"));
        Assert.Equal(0, await c.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM category"));
    }
}

public class CatalogueRepositoryTests
{
    [Fact]
    public async Task Resync_keeps_user_edits_and_removes_vanished_channels()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One", "ITV", "Gone"));
        var cat = (await f.Cat.GetCategoriesAsync(pid, Kind.Live)).Single();
        var chs = await f.Cat.GetChannelsAsync(cat.Id);
        var bbc = chs.Single(c => c.RemoteId == "c1");
        bbc.CustomName = "My BBC"; bbc.CustomNumber = 501; bbc.Hidden = false; bbc.ParentalLock = true;
        await f.Cat.UpdateChannelAsync(bbc);
        await f.User.ToggleFavouriteAsync(pid, Kind.Live, bbc.Id);

        var again = Fixture.Data("BBC One (renamed upstream)", "ITV");
        await f.Cat.SaveCatalogueAsync(pid, again);

        var after = await f.Cat.GetChannelsAsync(cat.Id, includeHidden: true);
        Assert.Equal(2, after.Count);
        var kept = after.Single(c => c.RemoteId == "c1");
        Assert.Equal(bbc.Id, kept.Id); // same row: favourites and links survive
        Assert.Equal("BBC One (renamed upstream)", kept.Name);
        Assert.Equal(("My BBC", 501, true), (kept.CustomName, kept.CustomNumber, kept.ParentalLock));
        Assert.Contains(bbc.Id, await f.User.GetFavouriteIdsAsync(Kind.Live));
        Assert.DoesNotContain(after, c => c.RemoteId == "c3");
    }

    [Fact]
    public async Task A_renamed_category_keeps_its_name_through_a_playlist_refresh()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("A"));
        var cat = (await f.Cat.GetCategoriesAsync(pid, Kind.Live)).Single();

        await f.Cat.RenameCategoryAsync(cat.Id, "  Freeview ");
        var upstream = Fixture.Data("A");
        upstream.Categories[0].Name = "UK | HD";
        await f.Cat.SaveCatalogueAsync(pid, upstream);
        var renamed = (await f.Cat.GetCategoriesAsync(pid, Kind.Live)).Single();
        Assert.Equal(("Freeview", "UK | HD"), (renamed.DisplayName, renamed.Name));

        await f.Cat.RenameCategoryAsync(cat.Id, " "); // nothing typed: back to the playlist's name
        Assert.Equal("UK | HD", (await f.Cat.GetCategoriesAsync(pid, Kind.Live)).Single().DisplayName);
    }

    [Fact]
    public async Task Hidden_categories_and_empty_ones_are_not_listed_and_counts_are_right()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = Fixture.Data("A", "B");
        d.Categories.Add(new Category { Kind = Kind.Live, RemoteId = "2", Name = "Empty" });
        await f.Cat.SaveCatalogueAsync(pid, d);
        var cats = await f.Cat.GetCategoriesAsync(pid, Kind.Live);
        Assert.Equal(("UK", 2), (cats.Single().Name, cats.Single().Count));
        await f.Cat.UpdateCategoryAsync(cats[0].Id, hidden: true);
        Assert.Empty(await f.Cat.GetCategoriesAsync(pid, Kind.Live));
        Assert.Equal(2, (await f.Cat.GetCategoriesAsync(pid, Kind.Live, includeHidden: true)).Single(c => c.Name == "UK").Count);
    }

    [Fact]
    public async Task Many_categories_are_switched_off_and_on_in_one_go()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = Fixture.Data("A");
        d.Categories.Add(new Category { Kind = Kind.Live, RemoteId = "2", Name = "Two" });
        await f.Cat.SaveCatalogueAsync(pid, d);
        var ids = (await f.Cat.GetCategoriesAsync(pid, Kind.Live, includeHidden: true)).Select(c => c.Id).ToList();

        await f.Cat.SetCategoriesHiddenAsync(ids, true);
        Assert.All(await f.Cat.GetCategoriesAsync(pid, Kind.Live, includeHidden: true), c => Assert.True(c.Hidden));
        await f.Cat.SetCategoriesHiddenAsync(ids.Take(1).ToList(), false);
        Assert.Single((await f.Cat.GetCategoriesAsync(pid, Kind.Live, includeHidden: true)).Where(c => !c.Hidden));
    }

    [Fact]
    public async Task All_movies_and_all_series_leave_out_hidden_categories()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = new CatalogueData { Kinds = { Kind.Movie, Kind.Series } };
        foreach (var n in new[] { "Keep", "Drop" })
        {
            d.Categories.Add(new Category { Kind = Kind.Movie, RemoteId = "m" + n, Name = n });
            d.Categories.Add(new Category { Kind = Kind.Series, RemoteId = "s" + n, Name = n });
            d.Movies.Add(new Movie { RemoteId = "m" + n, Name = n + " film", CategoryRemoteId = "m" + n, StreamUrl = "http://h/m" + n });
            d.Series.Add(new Series { RemoteId = "s" + n, Name = n + " show", CategoryRemoteId = "s" + n });
        }
        d.Movies.Add(new Movie { RemoteId = "loose", Name = "Loose film", StreamUrl = "http://h/loose" });
        await f.Cat.SaveCatalogueAsync(pid, d);
        var drop = (await f.Cat.GetCategoriesAsync(pid, Kind.Movie)).Concat(await f.Cat.GetCategoriesAsync(pid, Kind.Series)).Where(c => c.Name == "Drop").ToList();

        await f.Cat.SetCategoriesHiddenAsync(drop.Select(c => c.Id).ToList(), true);

        var az = CatalogueRepository.VodSortKey.Az;
        Assert.Equal(new[] { "Keep film", "Loose film" }, (await f.Cat.GetMoviesAsync(null, pid, az)).Select(m => m.Name));
        Assert.Equal(new[] { "Keep show" }, (await f.Cat.GetSeriesAsync(null, pid, az)).Select(s => s.Name));
        // Asked for by name, a category still gives what is in it.
        Assert.Single(await f.Cat.GetMoviesAsync(drop.Single(c => c.Kind == Kind.Movie).Id, pid, az));
    }

    [Fact]
    public async Task A_category_order_of_your_own_survives_a_playlist_refresh()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        CatalogueData Playlist(params string[] names)
        {
            var d = new CatalogueData { Kinds = { Kind.Live } };
            var i = 0;
            foreach (var n in names)
            {
                d.Categories.Add(new Category { Kind = Kind.Live, RemoteId = n, Name = n, SortOrder = i++ });
                d.Channels.Add(new Channel { RemoteId = "c" + n, Name = n, CategoryRemoteId = n, StreamUrl = "http://h/" + n });
            }
            return d;
        }
        await f.Cat.SaveCatalogueAsync(pid, Playlist("A", "B", "C"));
        var cats = await f.Cat.GetCategoriesAsync(pid, Kind.Live);

        await f.Cat.SetCategoryOrderAsync(new[] { cats[2].Id, cats[0].Id, cats[1].Id });
        await f.Cat.SaveCatalogueAsync(pid, Playlist("A", "B", "C", "D"));

        // What the provider adds later goes to the end.
        Assert.Equal(new[] { "C", "A", "B", "D" }, (await f.Cat.GetCategoriesAsync(pid, Kind.Live)).Select(c => c.Name));
    }

    [Fact]
    public async Task Favourite_channels_can_be_put_in_order()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("A", "B", "C"));
        var all = (await f.Cat.GetAllChannelsAsync(pid)).OrderBy(c => c.Number).ToList();
        foreach (var c in all) await f.User.ToggleFavouriteAsync(pid, Kind.Live, c.Id);

        await f.User.SetFavouriteOrderAsync(Kind.Live, new[] { all[1].Id, all[2].Id, all[0].Id });

        Assert.Equal(new[] { "B", "C", "A" }, (await f.User.GetFavouriteChannelsAsync()).Select(c => c.Name));
    }

    [Fact]
    public async Task Merged_channels_are_hidden_from_lists_and_listed_as_sources()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("Sky News HD", "Sky News SD", "Sky News 4K"));
        var all = await f.Cat.GetAllChannelsAsync(pid);
        var merges = Tellie.Core.Channels.ChannelRules.FindMerges(all, across: false);
        await f.Cat.SetMergesAsync(pid, merges);
        var cat = (await f.Cat.GetCategoriesAsync(pid, Kind.Live)).Single();
        var visible = await f.Cat.GetChannelsAsync(cat.Id);
        Assert.Single(visible);
        Assert.Equal("Sky News 4K", visible[0].Name);
        Assert.True(visible[0].MergeHead);
        Assert.Equal(2, (await f.Cat.GetMergeSourcesAsync(visible[0].Id)).Count);
        await f.Cat.SetMergesAsync(pid, Array.Empty<(long, long)>());
        Assert.Equal(3, (await f.Cat.GetChannelsAsync(cat.Id)).Count);
    }

    [Fact]
    public async Task Movies_and_series_can_be_ordered_by_rating_or_release_year()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = new CatalogueData { Kinds = { Kind.Movie, Kind.Series } };
        d.Categories.Add(new Category { Kind = Kind.Movie, RemoteId = "m", Name = "Films" });
        d.Categories.Add(new Category { Kind = Kind.Series, RemoteId = "s", Name = "Shows" });
        // Films often have no year of their own, only one in the title.
        foreach (var (id, name, rating) in new[] { ("1", "Old (1999)", 9.0), ("2", "Unknown", 5.0), ("3", "New (2025) (US)", 2.0) })
            d.Movies.Add(new Movie { RemoteId = id, Name = name, Rating = rating, CategoryRemoteId = "m", StreamUrl = "u" });
        d.Series.Add(new Series { RemoteId = "4", Name = "Earlier", Year = 2001, CategoryRemoteId = "s" });
        d.Series.Add(new Series { RemoteId = "5", Name = "Later", Year = 2024, CategoryRemoteId = "s" });
        await f.Cat.SaveCatalogueAsync(pid, d);

        Assert.Equal(new[] { "New (2025) (US)", "Old (1999)", "Unknown" }, (await f.Cat.GetMoviesAsync(null, pid, CatalogueRepository.VodSortKey.Year)).Select(m => m.Name));
        Assert.Equal(new[] { "Old (1999)", "Unknown", "New (2025) (US)" }, (await f.Cat.GetMoviesAsync(null, pid, CatalogueRepository.VodSortKey.Rating)).Select(m => m.Name));
        Assert.Equal(new[] { "Later", "Earlier" }, (await f.Cat.GetSeriesAsync(null, pid, CatalogueRepository.VodSortKey.Year)).Select(m => m.Name));
    }

    [Fact]
    public async Task Recently_added_is_the_newest_first_and_honours_the_limit()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = new CatalogueData { Kinds = { Kind.Movie } };
        d.Categories.Add(new Category { Kind = Kind.Movie, RemoteId = "m", Name = "Films" });
        foreach (var (id, added) in new[] { ("1", 100L), ("2", 500L), ("3", 300L), ("4", 400L), ("5", 200L) })
            d.Movies.Add(new Movie { RemoteId = id, Name = "Film " + id, AddedAt = added, CategoryRemoteId = "m", StreamUrl = "u" });
        await f.Cat.SaveCatalogueAsync(pid, d);

        var recent = await f.Cat.GetMoviesAsync(null, null, CatalogueRepository.VodSortKey.Added, limit: 3);
        Assert.Equal(new[] { "Film 2", "Film 4", "Film 3" }, recent.Select(m => m.Name));
    }

    [Fact]
    public async Task A_playlist_can_be_moved_up_or_down_and_new_ones_go_last()
    {
        using var f = new Fixture();
        var a = await f.AddProvider("A"); var b = await f.AddProvider("B"); var c = await f.AddProvider("C");
        async Task<string> Names() => string.Join("", (await f.Providers.ListAsync()).Select(p => p.Name));
        Assert.Equal("ABC", await Names());

        await f.Providers.MoveAsync(b, +1);  Assert.Equal("ACB", await Names());
        await f.Providers.MoveAsync(b, -1);  Assert.Equal("ABC", await Names());
        await f.Providers.MoveAsync(a, -1);  Assert.Equal("ABC", await Names()); // the first, up: nothing
        await f.Providers.MoveAsync(c, +1);  Assert.Equal("ABC", await Names()); // the last, down: nothing
        await f.Providers.MoveAsync(999, +1); // not there: no error
    }

    [Fact]
    public async Task One_playlist_can_be_moved_without_error()
    {
        using var f = new Fixture();
        var a = await f.AddProvider("A");
        await f.Providers.MoveAsync(a, +1); await f.Providers.MoveAsync(a, -1);
        Assert.Single(await f.Providers.ListAsync());
    }

    [Fact]
    public async Task Favourites_can_be_limited_to_one_playlist()
    {
        using var f = new Fixture();
        var a = await f.AddProvider("A"); var b = await f.AddProvider("B");
        async Task<long> Id(string table, long pid) { await using var c = await f.Db.OpenAsync(); return await c.ExecuteScalarAsync<long>($"SELECT id FROM {table} WHERE providerId=@pid", new { pid }); }
        foreach (var pid in new[] { a, b })
        {
            var d = new CatalogueData { Kinds = { Kind.Live, Kind.Movie, Kind.Series } };
            d.Categories.Add(new Category { Kind = Kind.Live, RemoteId = "1", Name = "UK" });
            d.Categories.Add(new Category { Kind = Kind.Movie, RemoteId = "m", Name = "Films" });
            d.Categories.Add(new Category { Kind = Kind.Series, RemoteId = "s", Name = "Shows" });
            d.Channels.Add(new Channel { RemoteId = "c1", Name = "Chan " + pid, Number = 1, CategoryRemoteId = "1", StreamUrl = "http://h/1.ts" });
            d.Movies.Add(new Movie { RemoteId = "m1", Name = "Film " + pid, CategoryRemoteId = "m", StreamUrl = "u" });
            d.Series.Add(new Series { RemoteId = "s1", Name = "Show " + pid, CategoryRemoteId = "s" });
            await f.Cat.SaveCatalogueAsync(pid, d);
            foreach (var (kind, id) in new[] {
                (Kind.Live, await Id("channel", pid)),
                (Kind.Movie, await Id("movie", pid)),
                (Kind.Series, await Id("series", pid)) })
                await f.User.ToggleFavouriteAsync(pid, kind, id);
        }
        Assert.Equal(2, (await f.User.GetFavouriteChannelsAsync()).Count);
        Assert.Equal(new[] { "Chan " + a }, (await f.User.GetFavouriteChannelsAsync(a)).Select(x => x.Name));
        Assert.Equal(new[] { "Film " + b }, (await f.User.GetFavouriteMoviesAsync(b)).Select(x => x.Name));
        Assert.Equal(new[] { "Show " + a }, (await f.User.GetFavouriteSeriesAsync(a)).Select(x => x.Name));
    }

    [Fact]
    public async Task Recording_rules_save_list_and_delete()
    {
        using var f = new Fixture();
        var id = await f.Rules.SaveAsync(new Tellie.Core.Recording.RecordingRule(0, Tellie.Core.Recording.RuleKind.Series, "News", 7, 20 * 60));
        var key = await f.Rules.SaveAsync(new Tellie.Core.Recording.RecordingRule(0, Tellie.Core.Recording.RuleKind.Keyword, "snooker"));
        var rules = await f.Rules.ListAsync();
        Assert.Equal(2, rules.Count);
        Assert.Equal((Tellie.Core.Recording.RuleKind.Series, "News", 7L, 1200), (rules[0].Kind, rules[0].Text, rules[0].ChannelId, rules[0].StartMinuteOfDay));
        Assert.Null(rules[1].ChannelId); Assert.True(rules[1].Enabled);
        await f.Rules.SaveAsync(rules[1] with { Enabled = false });
        Assert.False((await f.Rules.ListAsync())[1].Enabled);
        await f.Rules.DeleteAsync(id);
        Assert.Equal(new[] { key }, (await f.Rules.ListAsync()).Select(r => r.Id));
    }

    [Fact]
    public async Task A_name_search_reaches_titles_past_the_five_thousand_a_list_shows()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = new CatalogueData { Kinds = { Kind.Movie, Kind.Series } };
        d.Categories.Add(new Category { Kind = Kind.Series, RemoteId = "s", Name = "Shows" });
        for (var i = 0; i < 5200; i++) d.Series.Add(new Series { RemoteId = "a" + i, Name = $"A{i:0000} show", CategoryRemoteId = "s" });
        d.Series.Add(new Series { RemoteId = "z", Name = "EN - The Simpsons (1989)", CategoryRemoteId = "s" });
        d.Series.Add(new Series { RemoteId = "p", Name = "100% Wolf", CategoryRemoteId = "s" });
        await f.Cat.SaveCatalogueAsync(pid, d);
        var az = CatalogueRepository.VodSortKey.Az;

        Assert.DoesNotContain(await f.Cat.GetSeriesAsync(null, pid, az), s => s.Name.Contains("Simpsons"));
        Assert.Single(await f.Cat.GetSeriesAsync(null, pid, az, name: "the simpson"));
        Assert.Equal("100% Wolf", Assert.Single(await f.Cat.GetSeriesAsync(null, pid, az, name: "100%")).Name); // % is a letter, not a wildcard
    }

    [Fact]
    public async Task Each_film_and_series_category_counts_its_own_titles()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = new CatalogueData { Kinds = { Kind.Movie, Kind.Series } };
        foreach (var (kind, id) in new[] { (Kind.Movie, "a"), (Kind.Movie, "b"), (Kind.Movie, "empty"), (Kind.Series, "s") })
            d.Categories.Add(new Category { Kind = kind, RemoteId = id, Name = id });
        foreach (var (id, category) in new[] { ("1", "a"), ("2", "a"), ("3", "b") })
            d.Movies.Add(new Movie { RemoteId = id, Name = id, CategoryRemoteId = category, StreamUrl = "u" });
        d.Series.Add(new Series { RemoteId = "4", Name = "4", CategoryRemoteId = "s" });
        await f.Cat.SaveCatalogueAsync(pid, d);

        Assert.Equal(new[] { ("a", 2), ("b", 1) }, (await f.Cat.GetCategoriesAsync(pid, Kind.Movie)).Select(c => (c.Name, c.Count)));
        Assert.Equal(new[] { ("s", 1) }, (await f.Cat.GetCategoriesAsync(pid, Kind.Series)).Select(c => (c.Name, c.Count)));
        Assert.Equal(0, (await f.Cat.GetCategoriesAsync(pid, Kind.Movie, includeHidden: true)).Single(c => c.Name == "empty").Count);
    }

    [Fact]
    public async Task Movies_series_and_episode_cache_roundtrip()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = new CatalogueData { Kinds = { Kind.Movie, Kind.Series } };
        d.Categories.Add(new Category { Kind = Kind.Movie, RemoteId = "m", Name = "Films" });
        d.Categories.Add(new Category { Kind = Kind.Series, RemoteId = "s", Name = "Shows" });
        d.Movies.Add(new Movie { RemoteId = "7", Name = "Zed", CategoryRemoteId = "m", StreamUrl = "u", AddedAt = 5 });
        d.Movies.Add(new Movie { RemoteId = "8", Name = "Alpha", CategoryRemoteId = "m", StreamUrl = "u", AddedAt = 9 });
        d.Series.Add(new Series { RemoteId = "9", Name = "Show", CategoryRemoteId = "s" });
        await f.Cat.SaveCatalogueAsync(pid, d);
        Assert.Equal(new[] { "Alpha", "Zed" }, (await f.Cat.GetMoviesAsync(null, pid, CatalogueRepository.VodSortKey.Az)).Select(m => m.Name));
        Assert.Equal("Alpha", (await f.Cat.GetMoviesAsync(null, pid, CatalogueRepository.VodSortKey.Added)).First().Name);
        var s = (await f.Cat.GetSeriesAsync(null, pid, CatalogueRepository.VodSortKey.Playlist)).Single();
        await f.Cat.SaveSeriesDetailAsync(s, new[] { new Episode { RemoteId = "e1", Season = 1, Number = 2, Title = "Two", StreamUrl = "x" }, new Episode { RemoteId = "e0", Season = 1, Number = 1, Title = "One", StreamUrl = "y" } });
        Assert.Equal(new[] { "One", "Two" }, (await f.Cat.GetEpisodesAsync(s.Id)).Select(e => e.Title));
        // Resync must keep the cached episodes and any resume points.
        await f.User.SaveProgressAsync(new Progress { ProviderId = pid, Kind = Kind.Series, ItemId = s.Id, Episode = "e1", PositionMs = 60000, DurationMs = 100000 });
        await f.Cat.SaveCatalogueAsync(pid, d);
        Assert.Equal(2, (await f.Cat.GetEpisodesAsync(s.Id)).Count);
        Assert.Equal(60000, (await f.User.GetProgressAsync(pid, Kind.Series, s.Id, "e1"))!.PositionMs);
    }
}

public class EpgRepositoryTests
{
    private const string Xml = """
        <tv><channel id="id1"><display-name>BBC One</display-name><icon src="http://i/1.png"/></channel>
        <programme start="{0}" stop="{1}" channel="id1"><title>Now Show</title></programme>
        <programme start="{1}" stop="{2}" channel="id1"><title>Next Show</title></programme></tv>
        """;

    private static string Stamp(DateTimeOffset t) => t.UtcDateTime.ToString("yyyyMMddHHmmss") + " +0000";

    private static Stream Doc(DateTimeOffset now) => new MemoryStream(Encoding.UTF8.GetBytes(string.Format(Xml, Stamp(now.AddMinutes(-30)), Stamp(now.AddMinutes(30)), Stamp(now.AddMinutes(90)))));

    [Fact]
    public async Task Import_links_channels_and_serves_now_and_next()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One HD"));
        var src = new EpgSource { ProviderId = pid, Url = "http://epg", Name = "t" };
        await f.Epg.SaveSourceAsync(src);
        var now = DateTimeOffset.UtcNow;
        var res = await f.Epg.ImportAsync(src, Doc(now), new XmltvParser.Options());
        Assert.Equal(2, res.Programmes);
        Assert.Equal(1, src.Gen);

        var sources = (await f.Epg.GetSourcesAsync(pid));
        var links = Tellie.Core.Epg.EpgMatcher.Match(await f.Cat.GetAllChannelsAsync(pid), sources.Select(s => s.Id).ToList(), await f.Epg.GetEpgChannelsAsync(sources.Select(s => s.Id)));
        await f.Epg.ReplaceAutoLinksAsync(pid, links);

        var ch = (await f.Cat.GetAllChannelsAsync(pid)).Single();
        Assert.Equal("http://i/1.png", ch.EpgLogo);
        var (n, next) = await f.Epg.NowNextAsync(ch.Id, now);
        Assert.Equal(("Now Show", "Next Show"), (n?.Title, next?.Title));
    }

    [Fact]
    public async Task A_failed_import_leaves_the_shown_guide_alone_and_a_good_one_replaces_it()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One"));
        var src = new EpgSource { ProviderId = pid, Url = "http://epg" };
        await f.Epg.SaveSourceAsync(src);
        var now = DateTimeOffset.UtcNow;
        await f.Epg.ImportAsync(src, Doc(now), new XmltvParser.Options());
        var ch = (await f.Cat.GetAllChannelsAsync(pid)).Single();
        await f.Epg.ReplaceAutoLinksAsync(pid, new[] { new Tellie.Core.Epg.EpgLink(ch.Id, src.Id, "id1", false) });

        // A broken document: valid start, then truncated.
        var broken = new MemoryStream(Encoding.UTF8.GetBytes("<tv><programme start=\"20250101000000 +0000\" channel=\"id1\"><title>X"));
        await Assert.ThrowsAnyAsync<Exception>(() => f.Epg.ImportAsync(src, broken, new XmltvParser.Options()));
        Assert.Equal(1, src.Gen);
        var (n, _) = await f.Epg.NowNextAsync(ch.Id, now);
        Assert.Equal("Now Show", n?.Title);
        await using (var c = await f.Db.OpenAsync())
            Assert.Equal(0, await c.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM programme WHERE gen<>1"));

        await f.Epg.ImportAsync(src, Doc(now), new XmltvParser.Options());
        Assert.Equal(2, src.Gen);
        await using (var c = await f.Db.OpenAsync())
            Assert.Equal(2, await c.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM programme"));
    }

    [Fact]
    public async Task A_guide_cut_short_after_real_data_keeps_what_was_read_and_says_so()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One"));
        var src = new EpgSource { ProviderId = pid, Url = "http://epg" };
        await f.Epg.SaveSourceAsync(src);
        var now = DateTimeOffset.UtcNow;
        var xml = string.Format(Xml, Stamp(now.AddMinutes(-30)), Stamp(now.AddMinutes(30)), Stamp(now.AddMinutes(90)));
        var cut = xml[..xml.LastIndexOf("</programme>", StringComparison.Ordinal)]; // drops the end of the last programme
        var res = await f.Epg.ImportAsync(src, new MemoryStream(Encoding.UTF8.GetBytes(cut)), new XmltvParser.Options());
        Assert.Equal(1, res.Programmes);
        Assert.Equal(1, src.Gen);
        Assert.StartsWith("Partial", (await f.Epg.GetSourcesAsync(pid)).Single().LastStatus);
    }

    [Fact]
    public async Task Channel_offset_shifts_programmes_and_manual_links_survive_relinking()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("Unmatched Name"));
        var src = new EpgSource { ProviderId = pid, Url = "http://epg" };
        await f.Epg.SaveSourceAsync(src);
        var now = DateTimeOffset.UtcNow;
        await f.Epg.ImportAsync(src, Doc(now), new XmltvParser.Options());
        var ch = (await f.Cat.GetAllChannelsAsync(pid)).Single();
        await f.Epg.SetManualLinkAsync(ch.Id, src.Id, "id1");
        await f.Epg.ReplaceAutoLinksAsync(pid, Array.Empty<Tellie.Core.Epg.EpgLink>());
        var plain = (await f.Epg.GetProgrammesAsync(new[] { ch.Id }, now.AddHours(-2), now.AddHours(4)))[ch.Id];
        ch.EpgOffsetMinutes = 60;
        await f.Cat.UpdateChannelAsync(ch);
        var shifted = (await f.Epg.GetProgrammesAsync(new[] { ch.Id }, now.AddHours(-2), now.AddHours(4)))[ch.Id];
        Assert.Equal(plain[0].Start + 3_600_000, shifted[0].Start);
    }

    [Fact]
    public async Task Search_by_all_keys_finds_a_programme_named_only_in_its_description()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("Sky Sports Main Event"));
        var src = new EpgSource { ProviderId = pid, Url = "http://epg" };
        await f.Epg.SaveSourceAsync(src);
        var now = DateTimeOffset.UtcNow;
        var xml = $"""
            <tv><channel id="id1"><display-name>Sky Sports Main Event</display-name></channel>
            <programme start="{Stamp(now.AddMinutes(-10))}" stop="{Stamp(now.AddMinutes(140))}" channel="id1"><title>Live EFL</title>
            <desc>West Brom play host to Sheffield United at the Hawthorns.</desc></programme></tv>
            """;
        await f.Epg.ImportAsync(src, new MemoryStream(Encoding.UTF8.GetBytes(xml)), new XmltvParser.Options());
        var ch = (await f.Cat.GetAllChannelsAsync(pid)).Single();
        await f.Epg.ReplaceAutoLinksAsync(pid, new[] { new Tellie.Core.Epg.EpgLink(ch.Id, src.Id, "id1", false) });
        var hit = (await f.Epg.SearchProgrammesContainingAllAsync(new[] { "brom", "shef" }, now.AddMinutes(-15), now.AddMinutes(90))).Single();
        Assert.Equal("Live EFL", hit.Title);
        Assert.Equal(ch.Id, hit.ChannelId);
        Assert.Empty(await f.Epg.SearchProgrammesContainingAllAsync(new[] { "brom", "leed" }, now.AddMinutes(-15), now.AddMinutes(90)));
        Assert.Empty(await f.Epg.SearchProgrammesContainingAllAsync(new[] { "100%_" }, now.AddMinutes(-15), now.AddMinutes(90)));
    }

    [Fact]
    public async Task Programme_search_finds_linked_programmes()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One"));
        var src = new EpgSource { ProviderId = pid, Url = "http://epg" };
        await f.Epg.SaveSourceAsync(src);
        var now = DateTimeOffset.UtcNow;
        await f.Epg.ImportAsync(src, Doc(now), new XmltvParser.Options());
        var ch = (await f.Cat.GetAllChannelsAsync(pid)).Single();
        await f.Epg.ReplaceAutoLinksAsync(pid, new[] { new Tellie.Core.Epg.EpgLink(ch.Id, src.Id, "id1", false) });
        var hits = await f.Epg.SearchProgrammesAsync("next sh", now.AddHours(-1), now.AddHours(6));
        Assert.Equal("Next Show", hits.Single().Title);
        Assert.Equal(ch.Id, hits.Single().ChannelId);
        Assert.Empty(await f.Epg.SearchProgrammesAsync("100%_", now, now.AddHours(6)));
    }
}

public class SearchAndUserDataTests
{
    [Fact]
    public async Task A_reminder_for_a_game_is_kept_although_no_channel_is_named()
    {
        using var f = new Fixture();
        var start = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
        await f.User.AddReminderAsync(new Reminder { ChannelId = 0, ProgrammeStart = start, Title = "Away v Home" });
        var kept = (await f.User.GetRemindersAsync()).Single();
        Assert.Equal((0L, start, "Away v Home"), (kept.ChannelId, kept.ProgrammeStart, kept.Title));
        await f.User.RemoveReminderAsync(0, start);
        Assert.Empty(await f.User.GetRemindersAsync());
    }

    [Fact]
    public async Task A_channels_reminder_goes_with_the_channel()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("A"));
        var channel = (await f.Cat.GetAllChannelsAsync(pid)).Single();
        await f.User.AddReminderAsync(new Reminder { ChannelId = channel.Id, ProgrammeStart = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds(), Title = "News" });
        using (var c = f.Db.Open()) c.Execute("DELETE FROM channel WHERE id=@Id", new { channel.Id });
        Assert.Empty(await f.User.GetRemindersAsync());
    }

    [Fact]
    public async Task Fts_finds_by_prefix_across_kinds_and_ignores_accents_and_hostile_input()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = Fixture.Data("Sky Sports Main Event", "Sky News");
        d.Kinds.Add(Kind.Movie);
        d.Movies.Add(new Movie { RemoteId = "m1", Name = "Café Society", StreamUrl = "u" });
        await f.Cat.SaveCatalogueAsync(pid, d);
        await f.Search.RebuildAsync(pid);
        Assert.Equal(2, (await f.Search.SearchAsync("sky")).Count);
        Assert.Single(await f.Search.SearchAsync("sky spo"));
        Assert.Equal(Kind.Movie, (await f.Search.SearchAsync("cafe")).Single().Kind);
        Assert.Empty(await f.Search.SearchAsync("sky", new[] { Kind.Movie }));
        foreach (var evil in new[] { "\"", "AND OR", "sky\" OR \"", "*", "(", "a:b", "-", "NEAR(" })
            await f.Search.SearchAsync(evil); // must not throw
        Assert.Null(SearchRepository.ToMatch("  \"* "));
    }

    [Fact]
    public async Task A_title_taken_off_Continue_watching_stays_off()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        Progress Row(long id, long position, bool done = false, string episode = "", Kind kind = Kind.Movie) =>
            new() { ProviderId = pid, Kind = kind, ItemId = id, Episode = episode, PositionMs = position, DurationMs = 100_000, Completed = done };
        await f.User.SaveProgressAsync(Row(1, 60_000));
        await f.User.SaveProgressAsync(Row(2, 50_000));
        await f.User.SaveProgressAsync(Row(7, 0, done: true, episode: "e1", kind: Kind.Series));
        await f.User.SaveProgressAsync(Row(7, 40_000, episode: "e2", kind: Kind.Series));
        var before = (await f.User.GetProgressAsync(pid, Kind.Movie, 1))!.UpdatedAt;
        await Task.Delay(5);

        await f.User.RemoveFromContinueWatchingAsync(pid, Kind.Movie, 1);
        await f.User.RemoveFromContinueWatchingAsync(pid, Kind.Series, 7);

        Assert.Equal(2, (await f.User.GetContinueWatchingAsync()).Single().ItemId);
        Assert.True((await f.User.GetProgressAsync(pid, Kind.Series, 7, "e1"))!.Completed); // the watched tick stays
        // Kept as a newer row, so an older place from another box or a server does not bring the title back.
        var row = (await f.User.GetProgressAsync(pid, Kind.Movie, 1))!;
        Assert.Equal(0, row.PositionMs);
        Assert.True(row.UpdatedAt > before);
    }

    [Fact]
    public async Task Favourites_recents_progress_and_groups()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("A", "B", "C"));
        var chs = await f.Cat.GetAllChannelsAsync(pid);
        Assert.True(await f.User.ToggleFavouriteAsync(pid, Kind.Live, chs[0].Id));
        Assert.False(await f.User.ToggleFavouriteAsync(pid, Kind.Live, chs[0].Id));
        await f.User.ToggleFavouriteAsync(pid, Kind.Live, chs[1].Id);
        Assert.Equal(chs[1].Id, (await f.User.GetFavouriteChannelsAsync()).Single().Id);

        await f.User.MarkWatchedAsync(chs[0]); await Task.Delay(5); await f.User.MarkWatchedAsync(chs[2]);
        Assert.Equal(new[] { chs[2].Id, chs[0].Id }, (await f.User.GetRecentChannelsAsync()).Select(c => c.Id));

        await f.User.SaveProgressAsync(new Progress { ProviderId = pid, Kind = Kind.Movie, ItemId = 1, PositionMs = 60000, DurationMs = 100000 });
        await f.User.SaveProgressAsync(new Progress { ProviderId = pid, Kind = Kind.Movie, ItemId = 2, PositionMs = 99000, DurationMs = 100000 });
        await f.User.SaveProgressAsync(new Progress { ProviderId = pid, Kind = Kind.Movie, ItemId = 3, PositionMs = 2000, DurationMs = 100000 });
        Assert.Equal(1, (await f.User.GetContinueWatchingAsync()).Single().ItemId); // 95% done and barely started are excluded

        var gid = await f.User.SaveGroupAsync(new CustomGroup { ProviderId = pid, Name = "Mine" });
        await f.User.AddToGroupAsync(gid, new[] { chs[2].Id, chs[0].Id });
        Assert.Equal(new[] { chs[2].Id, chs[0].Id }, (await f.User.GetGroupChannelsAsync(gid)).Select(c => c.Id));
        await f.User.SetGroupOrderAsync(gid, new[] { chs[0].Id, chs[2].Id });
        Assert.Equal(chs[0].Id, (await f.User.GetGroupChannelsAsync(gid)).First().Id);
        await f.User.DeleteGroupAsync(gid);
        Assert.Empty(await f.User.GroupsContainingAsync(chs[0].Id));
    }

    [Fact]
    public async Task Recordings_order_active_first_and_roundtrip()
    {
        using var f = new Fixture();
        var done = new Rec { ProviderId = 1, ChannelName = "A", Title = "done", ScheduledStart = 1000, ScheduledEnd = 2000, Status = RecStatus.Done, ActualStart = 1000 };
        var later = new Rec { ProviderId = 1, ChannelName = "A", Title = "later", ScheduledStart = 9000, ScheduledEnd = 9900 };
        var soon = new Rec { ProviderId = 1, ChannelName = "A", Title = "soon", ScheduledStart = 5000, ScheduledEnd = 5500, ProgrammeStart = 5100, ChannelId = 7 };
        foreach (var r in new[] { done, later, soon }) await f.Rec.SaveAsync(r);
        Assert.Equal(new[] { "soon", "later", "done" }, (await f.Rec.ListAsync()).Select(r => r.Title));
        Assert.Contains(5100L, await f.Rec.ScheduledProgrammeStartsAsync(7));
        soon.Status = RecStatus.Missed; await f.Rec.SaveAsync(soon);
        Assert.Equal(RecStatus.Missed, (await f.Rec.GetAsync(soon.Id))!.Status);
        Assert.Single(await f.Rec.WithStatusAsync(RecStatus.Scheduled));
    }
}

public class SyncAndBackupTests
{
    private sealed class Route : HttpMessageHandler
    {
        public Func<Uri, string?> Handler = _ => null;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = Handler(r.RequestUri!);
            return Task.FromResult(body == null ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private const string M3u = "#EXTM3U url-tvg=\"http://g.example/guide.xml\"\n#EXTINF:-1 tvg-id=\"bbc1\" group-title=\"UK\",UK: BBC One HD\nhttp://s/1.ts\n#EXTINF:-1 group-title=\"UK\",BBC One SD\nhttp://s/2.ts\n#EXTINF:-1 group-title=\"Films\",A Film\nhttp://s/movie/u/p/9.mp4\n";

    private static (PlaylistSyncService, Fixture) Make(Route route)
    {
        var f = new Fixture();
        var http = new HttpClient(route);
        var epg = new EpgService(http, f.Epg, f.Cat, f.Providers, f.Settings);
        return (new PlaylistSyncService(http, f.Providers, f.Cat, f.Search, epg, f.Settings), f);
    }

    [Fact]
    public async Task M3u_sync_loads_cleans_names_registers_guide_and_indexes_search()
    {
        var (sync, f) = Make(new Route { Handler = u => u.Host == "m.example" ? M3u : null });
        using var _ = f;
        var pid = await f.Providers.SaveAsync(new Provider { Name = "M", Type = ProviderType.M3u, Url = "http://m.example/list.m3u", NameStrip = "UK:" });
        f.Settings.Update(s => s.MergeChannels = true);
        var res = await sync.SyncAsync(pid);
        Assert.Equal((2, 1), (res.Channels, res.Movies));
        var chs = await f.Cat.GetAllChannelsAsync(pid);
        Assert.Contains(chs, c => c.Name == "BBC One HD");
        Assert.Equal(1, chs.Count(c => c.MergedInto != null)); // HD + SD merged
        var sources = await f.Epg.GetSourcesAsync(pid);
        Assert.Equal("http://g.example/guide.xml", sources.Single().Url);
        Assert.Single(await f.Search.SearchAsync("film"));
        Assert.NotNull((await f.Providers.GetAsync(pid))!.LastSync);
    }

    [Fact]
    public async Task The_channel_words_are_taken_out_of_film_series_and_episode_titles_too()
    {
        var route = new Route
        {
            Handler = u => u.Query switch
            {
                var q when q.Contains("get_series_info") => "{\"episodes\":{\"1\":[{\"id\":\"9\",\"episode_num\":1,\"season\":1,\"title\":\"EN - Big Brother\",\"container_extension\":\"mp4\"}]}}",
                var q when q.Contains("get_vod_categories") || q.Contains("get_series_categories") => "[{\"category_id\":\"1\",\"category_name\":\"All\"}]",
                var q when q.Contains("get_vod_streams") => "[{\"stream_id\":2,\"name\":\"EN - Paddington\",\"category_id\":\"1\"},{\"stream_id\":4,\"name\":\"Citizen - Kane\",\"category_id\":\"1\"}]",
                var q when q.Contains("get_series") => "[{\"series_id\":3,\"name\":\"EN - Only Fools and Horses\",\"category_id\":\"1\"}]",
                var q when q.Contains("get_live_categories") || q.Contains("get_live_streams") => "[]",
                _ => "{\"user_info\":{\"auth\":1,\"status\":\"Active\",\"max_connections\":\"1\"}}",
            },
        };
        var (sync, f) = Make(route);
        using var _ = f;
        var pid = await f.AddProvider("X");
        var p = (await f.Providers.GetAsync(pid))!;
        p.NameStrip = "UK:, EN -";
        await f.Providers.SaveAsync(p);
        await sync.SyncAsync(pid);

        var films = await f.Cat.GetMoviesAsync(null, pid, CatalogueRepository.VodSortKey.Added);
        Assert.Equal(new[] { "Citizen - Kane", "Paddington" }, films.Select(m => m.Name).OrderBy(n => n));
        var show = (await f.Cat.GetSeriesAsync(null, pid, CatalogueRepository.VodSortKey.Added)).Single();
        Assert.Equal("Only Fools and Horses", show.Name);
        Assert.Equal("Big Brother", (await sync.LoadEpisodesAsync(show)).Single().Title);
        Assert.Equal("Big Brother", (await sync.LoadEpisodesAsync(show)).Single().Title); // and from what was kept
    }

    [Fact]
    public async Task Xtream_sync_registers_the_guide_with_tokens_not_the_login()
    {
        var route = new Route
        {
            Handler = u => u.Query switch
            {
                var q when q.Contains("get_live_categories") => "[{\"category_id\":\"1\",\"category_name\":\"UK\"}]",
                var q when q.Contains("get_live_streams") => "[{\"stream_id\":1,\"name\":\"BBC One\",\"category_id\":\"1\",\"epg_channel_id\":\"bbc1\"}]",
                var q when q.Contains("get_vod_categories") || q.Contains("get_series_categories") || q.Contains("get_vod_streams") || q.Contains("get_series") => "[]",
                _ => "{\"user_info\":{\"auth\":1,\"status\":\"Active\",\"max_connections\":\"1\"}}",
            },
        };
        var (sync, f) = Make(route);
        using var _ = f;
        var pid = await f.AddProvider("X");
        await sync.SyncAsync(pid);
        var src = (await f.Epg.GetSourcesAsync(pid)).Single();
        Assert.DoesNotContain("bob", src.Url);
        Assert.DoesNotContain("pw", src.Url);
        Assert.Contains("~iptvu~", src.Url);
        Assert.Equal(1, (await f.Providers.GetAsync(pid))!.MaxConnections);
        Assert.Equal("BBC One", (await f.Cat.GetAllChannelsAsync(pid)).Single().Name);
    }

    [Fact]
    public async Task Xtream_sync_without_a_login_fails_clearly_and_wrong_login_throws()
    {
        var (sync, f) = Make(new Route { Handler = _ => "{\"user_info\":{\"auth\":0}}" });
        using var _ = f;
        var pid = await f.Providers.SaveAsync(new Provider { Name = "N", Type = ProviderType.Xtream, Url = "http://h" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => sync.SyncAsync(pid));
        var pid2 = await f.AddProvider("W");
        await Assert.ThrowsAsync<Tellie.Core.Xtream.XtreamAuthException>(() => sync.SyncAsync(pid2));
    }

    [Fact]
    public async Task Backup_roundtrip_restores_user_data_and_contains_no_secrets()
    {
        var (sync, f) = Make(new Route { Handler = u => u.Host == "m.example" ? M3u : null });
        using var _ = f;
        var pid = await f.Providers.SaveAsync(new Provider { Name = "M", Type = ProviderType.M3u, Url = "http://m.example/get.php?username=bob&password=pw123" });
        await sync.SyncAsync(pid);
        var chs = await f.Cat.GetAllChannelsAsync(pid);
        var one = chs.First(c => c.RemoteId == "bbc1");
        one.CustomName = "Beeb"; one.CustomNumber = 7; one.Hidden = true; one.ParentalLock = true;
        await f.Cat.UpdateChannelAsync(one);
        await f.User.ToggleFavouriteAsync(pid, Kind.Live, chs.First(c => c.RemoteId != "bbc1").Id);
        var gid = await f.User.SaveGroupAsync(new CustomGroup { ProviderId = pid, Name = "G" });
        await f.User.AddToGroupAsync(gid, new[] { one.Id });
        var cat = (await f.Cat.GetCategoriesAsync(pid, Kind.Live, includeHidden: true)).First();
        await f.Cat.UpdateCategoryAsync(cat.Id, pinned: true);
        await f.Cat.SetCategoryOrderAsync(new[] { cat.Id });
        await f.Cat.RenameCategoryAsync(cat.Id, "Mine");
        f.Settings.Update(s => { s.Theme = ThemeId.Teletext; s.PinHash = Pin.Hash("1234"); });

        var backup = new BackupService(f.Db, f.Providers, f.Settings);
        var json = BackupFile.Encode(await backup.BuildAsync());
        Assert.DoesNotContain("bob", json); Assert.DoesNotContain("pw123", json); Assert.DoesNotContain("pbkdf", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("v1:", json);

        // Restore into a clean database.
        var (sync2, f2) = Make(new Route { Handler = u => u.Host == "m.example" ? M3u : null });
        using var __ = f2;
        var restored = BackupFile.Decode(json);
        Assert.Equal(ThemeId.Teletext, restored.Settings.Theme);
        var bp = restored.Playlists.Single();
        Assert.True(bp.NeedsLogin);
        var backup2 = new BackupService(f2.Db, f2.Providers, f2.Settings);
        var newId = await backup2.CreateProviderAsync(bp, "bob", "pw123");
        Assert.Contains("password=pw123", (await f2.Providers.GetAsync(newId))!.Url);
        await sync2.SyncAsync(newId);
        await backup2.ApplyUserDataAsync(newId, bp);
        var after = (await f2.Cat.GetAllChannelsAsync(newId)).First(c => c.RemoteId == "bbc1");
        Assert.Equal(("Beeb", 7, true, true), (after.CustomName, after.CustomNumber, after.Hidden, after.ParentalLock));
        Assert.Single(await f2.User.GetFavouriteChannelsAsync());
        Assert.Equal("G", (await f2.User.GetGroupsAsync(newId)).Single().Name);
        Assert.True((await f2.Cat.GetCategoriesAsync(newId, Kind.Live)).First().Pinned);
        Assert.Equal("Mine", (await f2.Cat.GetCategoriesAsync(newId, Kind.Live)).First().DisplayName);
        await using var db2 = await f2.Db.OpenAsync();
        Assert.Equal(1, await db2.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM category WHERE userOrder=0"));
    }
}

public class AdultFilterTests
{
    [Theory]
    [InlineData("XXX", true)] [InlineData("Adult Movies", true)] [InlineData("18+ Premium", true)] [InlineData("For Adults", true)] [InlineData("PORN HD", true)]
    [InlineData("Erotic Cinema", true)] [InlineData("Adult Swim", false)] [InlineData("NETFLIX ADULT-SWIM", false)] [InlineData("FOR ADULTS", true)] [InlineData("Action", false)] [InlineData("Kids", false)] [InlineData("", false)]
    public void Category_names(string name, bool adult) => Assert.Equal(adult, Tellie.Data.AdultFilter.IsAdultCategory(name));

    [Theory]
    [InlineData("XXX - Natural 7 (2025)", true)] [InlineData("Some Title [XXX]", true)] [InlineData("Title (xxx)", true)] [InlineData("XXX: State of the Union", false)] [InlineData("Sex Education", false)]
    public void Titles_only_when_tagged(string name, bool adult) => Assert.Equal(adult, Tellie.Data.AdultFilter.IsAdultTitle(name));

    [Fact]
    public async Task Movies_categories_and_search_leave_adult_out_when_the_setting_is_on()
    {
        var path = Path.Combine(Path.GetTempPath(), "tellie-adult-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var db = new Tellie.Data.Database(path);
            var provider = await new Tellie.Data.ProviderRepository(db, new Tellie.Core.Security.NullProtector()).SaveAsync(new Tellie.Core.Models.Provider { Name = "P", Url = "http://h" });
            var settings = new Tellie.Core.Settings.SettingsStore(Path.Combine(Path.GetTempPath(), "tellie-adult-settings-" + Guid.NewGuid().ToString("N") + ".json"));
            var cat = new Tellie.Data.CatalogueRepository(db, settings);
            await cat.AddVodAsync(provider,
                new[] { new Tellie.Core.Models.Category { RemoteId = "1", Name = "Action", Kind = Tellie.Core.Models.Kind.Movie }, new Tellie.Core.Models.Category { RemoteId = "2", Name = "XXX Movies", Kind = Tellie.Core.Models.Kind.Movie } },
                new[] { new Tellie.Core.Models.Movie { RemoteId = "m1", Name = "Big Fight", CategoryRemoteId = "1" }, new Tellie.Core.Models.Movie { RemoteId = "m2", Name = "Night Tape", CategoryRemoteId = "2" } },
                Array.Empty<Tellie.Core.Models.Series>());
            Assert.Equal(2, (await cat.GetMoviesAsync(null, null, Tellie.Data.CatalogueRepository.VodSortKey.Az)).Count);
            Assert.Equal(2, (await cat.GetCategoriesAsync(null, Tellie.Core.Models.Kind.Movie)).Count);
            var search = new Tellie.Data.SearchRepository(db, settings);
            await search.RebuildAsync(provider);
            Assert.Equal(2, (await search.SearchAsync("Night")).Count + (await search.SearchAsync("Fight")).Count);

            settings.Update(s => s.HideAdult = true);
            Assert.Equal(new[] { "Big Fight" }, (await cat.GetMoviesAsync(null, null, Tellie.Data.CatalogueRepository.VodSortKey.Az)).Select(m => m.Name));
            Assert.Equal(new[] { "Action" }, (await cat.GetCategoriesAsync(null, Tellie.Core.Models.Kind.Movie)).Select(c => c.Name));
            Assert.Empty(await search.SearchAsync("Night"));
            Assert.Single(await search.SearchAsync("Fight"));
            // a hidden category is out of search whatever this setting says
            settings.Update(s => s.HideAdult = false);
            Assert.Equal(1, (await search.SearchAsync("Night")).Count);
            var cats = await cat.GetCategoriesAsync(null, Tellie.Core.Models.Kind.Movie, includeHidden: true);
            await cat.SetCategoriesHiddenAsync(cats.Where(c => c.Name == "XXX Movies").Select(c => c.Id).ToList(), true);
            Assert.Empty(await search.SearchAsync("Night"));
            await ContinueWatchingAsync(db, settings, provider);
        }
        finally { foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(path) + "*")) { try { File.Delete(f); } catch (IOException) { } } }
    }

    private static async Task ContinueWatchingAsync(Tellie.Data.Database db, Tellie.Core.Settings.SettingsStore settings, long provider)
    {
        var user = new Tellie.Data.UserDataRepository(db, settings);
        var cat = new Tellie.Data.CatalogueRepository(db, settings);
        var all = await cat.GetCategoriesAsync(null, Tellie.Core.Models.Kind.Movie, includeHidden: true);
        await cat.SetCategoriesHiddenAsync(all.Select(c => c.Id).ToList(), false);
        var movies = await cat.GetMoviesAsync(null, null, Tellie.Data.CatalogueRepository.VodSortKey.Az);
        foreach (var m in movies) await user.SaveProgressAsync(new Tellie.Core.Models.Progress { ProviderId = provider, Kind = Tellie.Core.Models.Kind.Movie, ItemId = m.Id, PositionMs = 600_000, DurationMs = 6_000_000 });
        settings.Update(s => s.HideAdult = false);
        Assert.Equal(2, (await user.GetContinueWatchingAsync()).Count);
        settings.Update(s => s.HideAdult = true);
        Assert.Equal(new[] { movies.Single(m => m.Name == "Big Fight").Id }, (await user.GetContinueWatchingAsync()).Select(p => p.ItemId));
        settings.Update(s => s.HideAdult = false);
        Assert.Equal(2, await user.ClearContinueWatchingAsync());
        Assert.Empty(await user.GetContinueWatchingAsync());
    }
}
