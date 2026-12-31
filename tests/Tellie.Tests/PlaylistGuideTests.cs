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

    /// <summary>Like DPAPI: the same text is stored differently each time, and protected text is left as it is.</summary>
    private sealed class Salted : Tellie.Core.Security.ICredentialProtector
    {
        private int _n;
        public string Protect(string plain) => plain.StartsWith("enc:") ? plain : $"enc:{++_n}:" + new string(plain.Reverse().ToArray());
        public string Unprotect(string stored) => stored.StartsWith("enc:") ? new string(stored.Split(':', 3)[2].Reverse().ToArray()) : stored;
    }

    /// <summary>Loads a list at <paramref name="address"/> whose first line names a guide with a login; returns what the guide server was asked.</summary>
    private static async Task<(Fixture F, long Id, List<string> Asked, Func<Task> Again)> WithLoginGuide(string address, string login)
    {
        var f = new Fixture();
        f.Providers = new(f.Db, new Salted());
        var list = M3u.Replace("guide.xml", "guide.php?" + login);
        var asked = new List<string>();
        var http = new HttpClient(new Route { Handler = u => { if (u.Host != "g.example") return u.Host == "m.example" ? list : null; asked.Add(u.Query); return Guide(); } });
        var epg = new EpgService(http, f.Epg, f.Cat, f.Providers, f.Settings);
        var sync = new PlaylistSyncService(http, f.Providers, f.Cat, f.Search, epg, f.Settings);
        var id = await f.Providers.SaveAsync(new Provider { Name = "M", Type = ProviderType.M3u, Url = address });
        async Task Load() { await sync.SyncAsync(id, null, default); await epg.RefreshAsync(id, force: true); }
        await Load();
        return (f, id, asked, Load);
    }

    private static async Task<string> StoredGuide(Fixture f) => (await f.Epg.GetSourcesAsync()).Single().Url;

    [Fact]
    public async Task A_guide_links_own_login_is_used_when_the_playlist_address_has_none()
    {
        var (f, _, asked, _) = await WithLoginGuide("http://m.example/list.m3u", "username=ann&password=s3cret-pw");
        using var __ = f;
        Assert.Equal("?username=ann&password=s3cret-pw", asked.Last());
        Assert.DoesNotContain("s3cret-pw", await StoredGuide(f));
    }

    [Fact]
    public async Task A_guide_link_with_another_login_than_the_playlist_keeps_it()
    {
        var (f, _, asked, _) = await WithLoginGuide("http://m.example/list.m3u?username=bob&password=list-pw", "username=ann&password=s3cret-pw");
        using var __ = f;
        Assert.Equal("?username=ann&password=s3cret-pw", asked.Last());
        Assert.DoesNotContain("s3cret-pw", await StoredGuide(f));
    }

    [Fact]
    public async Task Loading_again_keeps_the_same_guide_and_what_it_holds()
    {
        var (f, _, _, again) = await WithLoginGuide("http://m.example/list.m3u", "username=ann&password=s3cret-pw");
        using var __ = f;
        var before = (await f.Epg.GetSourcesAsync()).Single().Id;
        await again();
        Assert.Equal(before, (await f.Epg.GetSourcesAsync()).Single().Id);
    }

    [Fact]
    public async Task A_guide_link_with_the_playlists_login_follows_a_changed_password()
    {
        var (f, id, asked, _) = await WithLoginGuide("http://m.example/list.m3u?username=ann&password=old-pw", "username=ann&password=old-pw");
        using var __ = f;
        var p = (await f.Providers.GetAsync(id))!;
        p.Url = "http://m.example/list.m3u?username=ann&password=new-pw";
        await f.Providers.SaveAsync(p);
        var http = new HttpClient(new Route { Handler = u => { asked.Add(u.Query); return Guide(); } });
        await new EpgService(http, f.Epg, f.Cat, f.Providers, f.Settings).RefreshAsync(id, force: true);
        Assert.Equal("?username=ann&password=new-pw", asked.Last());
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
