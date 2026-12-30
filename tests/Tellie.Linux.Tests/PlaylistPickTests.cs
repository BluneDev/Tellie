using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Linux;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Linux.Tests;

public class PlaylistPickTests
{
    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 150 && !done(); i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(20); }
        Dispatcher.UIThread.RunJobs();
        Assert.True(done(), "timed out");
    }

    /// <summary>A playlist with one channel and one film, both favourites; series only when asked.</summary>
    private static async Task<long> AddAsync(IServiceProvider services, string tag, bool series)
    {
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var catalogue = services.GetRequiredService<Tellie.Data.CatalogueRepository>();
        var user = services.GetRequiredService<Tellie.Data.UserDataRepository>();
        var id = await providers.SaveAsync(new Provider { Name = tag, Url = "http://h" });
        await catalogue.SaveCatalogueAsync(id, new Tellie.Data.CatalogueData
        {
            Kinds = { Kind.Live },
            Categories = { new Category { Kind = Kind.Live, RemoteId = "l", Name = "Live " + tag } },
            Channels = { new Channel { ProviderId = id, RemoteId = "c", Name = "Channel " + tag, StreamUrl = "http://h/c", CategoryRemoteId = "l" } },
        });
        var cats = new List<Category> { new() { RemoteId = "m", Name = "Films " + tag, Kind = Kind.Movie } };
        var shows = new List<Series>();
        if (series)
        {
            cats.Add(new Category { RemoteId = "s", Name = "Shows " + tag, Kind = Kind.Series });
            shows.Add(new Series { RemoteId = "s1", Name = "Show " + tag, CategoryRemoteId = "s" });
        }
        await catalogue.AddVodAsync(id, cats, new[] { new Movie { RemoteId = "m1", Name = "Film " + tag, CategoryRemoteId = "m" } }, shows);
        var channel = (await catalogue.GetAllChannelsAsync(id)).Single();
        var film = (await catalogue.GetMoviesAsync(null, id, Tellie.Data.CatalogueRepository.VodSortKey.Added)).Single();
        await user.ToggleFavouriteAsync(id, Kind.Live, channel.Id);
        await user.ToggleFavouriteAsync(id, Kind.Movie, film.Id);
        return id;
    }

    [AvaloniaFact]
    public async Task One_playlist_can_be_shown_at_a_time()
    {
        var services = LinuxServices.Build();
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var settings = services.GetRequiredService<SettingsStore>();
        var run = Guid.NewGuid().ToString("N")[..6];
        string one = "One " + run, two = "Two " + run;
        var first = await AddAsync(services, one, series: true);
        var second = await AddAsync(services, two, series: false);
        services.GetRequiredService<Tellie.App.Services.ChannelIndex>().Invalidate();
        try
        {
            var live = services.GetRequiredService<LiveTvViewModel>();
            await Until(() => live.Categories.Any(c => c.Name == "Live " + two));
            Assert.Contains(live.PlaylistOptions, o => o.Id == null && o.Chosen);

            await live.ShowPlaylistAsync(first);
            Assert.Equal(first, settings.Current.ShownPlaylistId);
            Assert.Contains(live.PlaylistOptions, o => o.Id == first && o.Chosen);
            Assert.Contains(live.Categories, c => c.Name == "Live " + one);
            Assert.DoesNotContain(live.Categories, c => c.Name == "Live " + two);
            live.SelectedCategory = live.Categories.First(c => c.Key == "all");
            await Until(() => live.Channels.Select(c => c.Name).SequenceEqual(new[] { "Channel " + one }));
            live.SelectedCategory = live.Categories.First(c => c.Key == "fav");
            await Until(() => live.Channels.Select(c => c.Name).SequenceEqual(new[] { "Channel " + one }));

            var films = ActivatorUtilities.CreateInstance<VodViewModel>(services, Kind.Movie);
            await films.ReloadAsync();
            Assert.DoesNotContain(films.Categories, c => c.Name.EndsWith(two));
            foreach (var key in new[] { "all", "fav", "recent" })
                Assert.Equal(new[] { "Film " + one }, (await films.QueryAsync(films.Categories.First(c => c.Key == key))).Select(i => i.Name));

            // The playlist picked has no series: that page shows what there is rather than nothing.
            await films.ShowPlaylistAsync(second);
            var shows = ActivatorUtilities.CreateInstance<VodViewModel>(services, Kind.Series);
            await shows.ReloadAsync();
            Assert.Contains(shows.Categories, c => c.Name == "Shows " + one);
            // And the other pages follow a choice made on this one.
            await Until(() => live.Categories.Any(c => c.Name == "Live " + two) && live.Categories.All(c => c.Name != "Live " + one));

            await live.ShowPlaylistAsync(null);
            Assert.Contains(live.Categories, c => c.Name == "Live " + one);
            Assert.Contains(live.Categories, c => c.Name == "Live " + two);
        }
        finally
        {
            settings.Update(s => s.ShownPlaylistId = null);
            await providers.DeleteAsync(first); await providers.DeleteAsync(second); // the run shares one database
        }
    }
}
