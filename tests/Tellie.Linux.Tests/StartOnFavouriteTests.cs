using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Linux;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.App.ViewModels;
using Xunit;

namespace Tellie.Linux.Tests;

public class StartOnFavouriteTests
{
    [AvaloniaFact]
    public async Task Opening_on_a_favourite_shows_the_favourites_category()
    {
        var services = LinuxServices.Build();
        var providers = services.GetRequiredService<Tellie.Data.ProviderRepository>();
        var catalogue = services.GetRequiredService<Tellie.Data.CatalogueRepository>();
        var user = services.GetRequiredService<Tellie.Data.UserDataRepository>();
        var settings = services.GetRequiredService<SettingsStore>();
        var id = await providers.SaveAsync(new Provider { Name = "Favourite start " + Guid.NewGuid().ToString("N")[..6], Url = "http://h" });
        await catalogue.SaveCatalogueAsync(id, new Tellie.Data.CatalogueData
            { Kinds = { Kind.Live }, Channels = Enumerable.Range(1, 2).Select(i => new Channel { ProviderId = id, RemoteId = "f" + i, Name = "Start " + i, StreamUrl = "http://h/" + i }).ToList() });
        var channels = (await services.GetRequiredService<Tellie.App.Services.ChannelIndex>().AllAsync()).Where(c => c.ProviderId == id).ToList();
        await user.ToggleFavouriteAsync(id, Kind.Live, channels[1].Id);
        try
        {
            settings.Update(s => { s.LastLiveChannelId = channels[0].Id; s.LastChannelOnStart = true; s.StartOnFirstFavourite = true; });
            var live = services.GetRequiredService<LiveTvViewModel>();
            for (var i = 0; i < 100 && live.SelectedCategory?.Key != "fav"; i++) { Dispatcher.UIThread.RunJobs(); await Task.Delay(20); }
            Assert.Equal("fav", live.SelectedCategory?.Key);
        }
        finally
        {
            services.GetRequiredService<Tellie.App.Services.PlaybackService>().Stop();
            await user.ToggleFavouriteAsync(id, Kind.Live, channels[1].Id); // the run shares one database
            settings.Update(s => s.LastLiveChannelId = null);
        }
    }
}
