using System.Net;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Backup;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Core.Tmdb;
using Tellie.Core.Vod;
using Tellie.Data;

namespace Tellie.Tests;

public class TmdbTests
{
    [Theory]
    [InlineData("EN - Dune: Part Two (2024) [4K]", null, "Dune: Part Two", 2024)]
    [InlineData("|UK| Wonka 4K", null, "Wonka", null)]
    [InlineData("4K-EN - Oppenheimer - 2023", null, "Oppenheimer", 2023)]
    [InlineData("Blade Runner 2049", 2017, "Blade Runner 2049", 2017)]
    [InlineData("1917 (2019)", null, "1917", 2019)]
    [InlineData("Heat 1995", 1995, "Heat", 1995)]
    [InlineData("CSI: Miami (US)", null, "CSI: Miami", null)]
    [InlineData("FBI: Most Wanted", null, "FBI: Most Wanted", null)]
    [InlineData("(500) Days of Summer (2009)", null, "(500) Days of Summer", 2009)]
    [InlineData("It", 2017, "It", 2017)]
    public void A_playlist_name_is_read_as_a_title_and_a_year(string name, int? year, string title, int? want)
    {
        Assert.Equal((title, want), TmdbTitle.Clean(name, year));
    }

    [Fact]
    public void Only_the_same_title_is_taken_and_the_year_may_be_one_out()
    {
        var found = TmdbClient.Parse("""
            {"results":[{"id":1,"title":"The Thing","release_date":"2011-10-12","vote_average":6.2,"vote_count":10,"genre_ids":[27]},
                        {"id":2,"title":"The Thing","release_date":"1982-06-25","vote_average":8.1,"vote_count":10,"genre_ids":[27,878]},
                        {"id":3,"title":"Swamp Thing","release_date":"1982-02-19"}]}
            """);
        Assert.Equal(2, TmdbClient.Best(found, "The Thing", 1982)!.Id);
        Assert.Equal(2, TmdbClient.Best(found, "the thing!", 1983)!.Id);
        Assert.Equal(1, TmdbClient.Best(found, "The Thing", null)!.Id); // TMDB's first
        Assert.Null(TmdbClient.Best(found, "The Thing", 1999));
        Assert.Null(TmdbClient.Best(found, "Thing", 1982));
        Assert.Equal(TmdbTitle.Key("Fast & Furious"), TmdbTitle.Key("Fast and Furious"));
        Assert.Equal(TmdbTitle.Key("Amélie"), TmdbTitle.Key("Amelie"));
    }

    [Fact]
    public void Trending_keeps_tmdbs_order_and_lists_each_once()
    {
        var trending = new List<TmdbEntry> { new(1, "Second Film", "", 2024, 7, 1, []), new(2, "First Film", "", null, 7, 1, []), new(3, "Not Here", "", 2024, 7, 1, []) };
        var mine = new[] { ("EN - First Film", (int?)null), ("Second Film (2024)", null), ("Second Film (1950)", null), ("First Film 4K", null) };
        Assert.Equal(new[] { mine[1], mine[0] }, TmdbService.Trending(trending, mine, t => (t.Item1, t.Item2)));
    }

    private sealed class Tmdb : HttpMessageHandler
    {
        public readonly List<string> Asked = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Asked.Add(r.RequestUri!.Query + "|" + r.Headers.Authorization);
            if (r.RequestUri.Query.Contains("api_key=wrong")) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            if (r.RequestUri.AbsolutePath.EndsWith("/credits"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"cast":[{"name":"Ann Shore","order":0}]}""") });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("""{"results":[{"id":5,"title":"Heat","release_date":"1995-12-15","vote_average":8.3,"vote_count":900,"genre_ids":[80]}]}""") });
        }
    }

    [Fact]
    public async Task Nothing_is_asked_without_a_key_and_a_looked_up_title_is_remembered()
    {
        using var f = new Fixture();
        var net = new Tmdb();
        TmdbService Make() => new(new HttpClient(net), new TmdbRepository(f.Db), f.Settings, f.Protector, new StatusService());
        var tmdb = Make();
        f.Settings.Update(s => s.TmdbRatings = true);
        await tmdb.LookUpAsync(Kind.Movie, "Heat (1995)", null);
        Assert.Empty(net.Asked);

        tmdb.SetKey(" abc ");
        Assert.NotEqual("abc", f.Settings.Current.TmdbKey); // protected, not as typed
        await tmdb.LookUpAsync(Kind.Movie, "Heat (1995)", null);
        await tmdb.LookUpAsync(Kind.Movie, "EN - Heat 4K", 1995);
        Assert.Contains("api_key=abc", Assert.Single(net.Asked));
        Assert.Equal(8.3, tmdb.Score(Kind.Movie, "Heat", 1995));
        Assert.Equal(new[] { 80 }, tmdb.Genres(Kind.Movie, "Heat", 1995));
        Assert.Null(tmdb.Score(Kind.Series, "Heat", 1995));

        var again = Make(); // the next start
        await again.LoadAsync();
        Assert.Equal(8.3, again.Score(Kind.Movie, "Heat", 1995));
        f.Settings.Update(s => s.TmdbRatings = false);
        Assert.Null(again.Score(Kind.Movie, "Heat", 1995));
    }

    [Fact]
    public async Task The_long_token_goes_in_a_header()
    {
        var net = new Tmdb();
        var token = new string('t', 200);
        await new TmdbClient(new HttpClient(net), token).SearchAsync(false, "Heat");
        Assert.DoesNotContain(token, net.Asked[0].Split('|')[0]);
        Assert.EndsWith("Bearer " + token, net.Asked[0]);
    }

    [Fact]
    public void The_key_is_never_written_to_a_backup()
    {
        var text = BackupFile.Encode(new BackupFile { Settings = new AppSettings { TmdbKey = "a-protected-key" } });
        Assert.DoesNotContain("a-protected-key", text);
    }

    [Fact]
    public void Credits_come_in_their_billing_order_twelve_at_most()
    {
        var many = string.Join(",", Enumerable.Range(0, 20).Reverse().Select(i => $$"""{"name":"Actor {{i}}","order":{{i}},"character":"Role {{i}}","profile_path":"/p{{i}}.jpg"}"""));
        var cast = TmdbClient.ParseCredits($$"""{"id":5,"cast":[{{many}}]}""");
        Assert.Equal(12, cast.Count);
        Assert.Equal(new CastMember("Actor 0", "Role 0", "https://image.tmdb.org/t/p/w185/p0.jpg"), cast[0]);
        Assert.Equal("Actor 11", cast[11].Name);
    }

    [Fact]
    public void A_person_without_a_picture_or_a_role_has_neither()
    {
        var cast = TmdbClient.ParseCredits("""{"cast":[{"name":"Ann Shore","character":" ","profile_path":null},{"name":" "}]}""");
        Assert.Equal(new CastMember("Ann Shore"), Assert.Single(cast));
    }

    [Fact]
    public async Task Cast_is_asked_for_the_film_that_matches_and_only_with_a_key()
    {
        using var f = new Fixture();
        var net = new Tmdb();
        var tmdb = new TmdbService(new HttpClient(net), new TmdbRepository(f.Db), f.Settings, f.Protector, new StatusService());
        Assert.Empty(await tmdb.CastAsync("Heat (1995)", null));
        Assert.Empty(net.Asked);

        tmdb.SetKey("abc"); // ratings and genres stay off: the cast does not need them
        Assert.Equal("Ann Shore", Assert.Single(await tmdb.CastAsync("Heat (1995)", null)).Name);
        Assert.Equal("Ann Shore", Assert.Single(await tmdb.CastAsync("EN - Heat 4K", 1995)).Name);
        Assert.Equal(2, net.Asked.Count); // one search, one credits, then remembered

        Assert.Empty(await tmdb.CastAsync("Heat", 1960)); // another year's film is not this one
        Assert.Empty(await tmdb.CastAsync("Heat (XXX)", 1995));
        var before = net.Asked.Count;
        f.Settings.Update(s => s.TmdbCast = false);
        Assert.Empty(await tmdb.CastAsync("Heat (1995)", null));
        Assert.Equal(before, net.Asked.Count);
    }

    [Fact]
    public async Task A_refused_key_or_no_network_just_gives_no_cast()
    {
        using var f = new Fixture();
        var tmdb = new TmdbService(new HttpClient(new Tmdb()), new TmdbRepository(f.Db), f.Settings, f.Protector, new StatusService());
        tmdb.SetKey("wrong");
        Assert.Empty(await tmdb.CastAsync("Heat (1995)", null));
        var offline = new TmdbService(new HttpClient(new Offline()), new TmdbRepository(f.Db), f.Settings, f.Protector, new StatusService());
        offline.SetKey("abc");
        Assert.Empty(await offline.CastAsync("Heat (1995)", null));
    }

    private sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => throw new HttpRequestException("offline");
    }

    [Fact]
    public async Task A_film_in_a_hidden_or_locked_category_may_not_be_sent()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        var d = new CatalogueData { Kinds = { Kind.Movie } };
        foreach (var n in new[] { "Open", "Shut" })
        {
            d.Categories.Add(new Category { Kind = Kind.Movie, RemoteId = n, Name = n });
            d.Movies.Add(new Movie { RemoteId = n, Name = n + " film", CategoryRemoteId = n, StreamUrl = "http://h/" + n });
        }
        await f.Cat.SaveCatalogueAsync(pid, d);
        await f.Cat.UpdateCategoryAsync((await f.Cat.GetCategoriesAsync(pid, Kind.Movie)).Single(c => c.Name == "Shut").Id, parentalLock: true);
        var films = await f.Cat.GetMoviesAsync(null, pid, CatalogueRepository.VodSortKey.Az);
        var repo = new TmdbRepository(f.Db);
        Assert.True(await repo.MayBeSentAsync(Kind.Movie, films.Single(m => m.Name == "Open film").Id));
        Assert.False(await repo.MayBeSentAsync(Kind.Movie, films.Single(m => m.Name == "Shut film").Id));
    }
}
