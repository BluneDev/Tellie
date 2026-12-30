using System.Net;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Data.Services;

namespace Tellie.Tests;

public class PlaylistGuideTests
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

    private const string M3u = "#EXTM3U url-tvg=\"http://g.example/guide.xml\"\n#EXTINF:-1 tvg-id=\"bbc1\" group-title=\"UK\",BBC One\nhttp://s/1.ts\n";

    private static string Guide()
    {
        static string At(int hours) => DateTime.UtcNow.AddHours(hours).ToString("yyyyMMddHHmmss") + " +0000";
        return $"<tv><channel id=\"bbc1\"><display-name>BBC One</display-name></channel><programme start=\"{At(-1)}\" stop=\"{At(1)}\" channel=\"bbc1\"><title>News</title></programme></tv>";
    }

    [Fact]
    public async Task A_playlist_that_names_a_guide_has_it_as_soon_as_it_is_loaded()
    {
        using var f = new Fixture();
        var http = new HttpClient(new Route { Handler = u => u.Host == "m.example" ? M3u : u.Host == "g.example" ? Guide() : null });
        var epg = new EpgService(http, f.Epg, f.Cat, f.Providers, f.Settings);
        var sync = new PlaylistSyncService(http, f.Providers, f.Cat, f.Search, epg, f.Settings);
        var index = new ChannelIndex(f.Cat);
        var guideChanged = false;
        index.GuideChanged += () => guideChanged = true;
        var vm = new PlaylistsViewModel(f.Providers, new ProviderCache(f.Providers), sync, index, new ParentalService(f.Settings, f.Cat),
            new StatusService(), http, new BackupService(f.Db, f.Providers, f.Settings), epg);
        var id = await f.Providers.SaveAsync(new Provider { Name = "M", Type = ProviderType.M3u, Url = "http://m.example/list.m3u" });

        await vm.SyncOne(new PlaylistItem((await f.Providers.GetAsync(id))!));

        var channel = (await f.Cat.GetAllChannelsAsync(id)).Single();
        Assert.Equal("News", (await f.Epg.NowNextAsync(channel.Id, DateTimeOffset.UtcNow)).Now?.Title);
        Assert.True(guideChanged);
    }
}
