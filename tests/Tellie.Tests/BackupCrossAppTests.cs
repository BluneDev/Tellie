using Dapper;
using Tellie.Core.Models;
using Tellie.Core.Sync;
using Tellie.Data;
using Tellie.Data.Services;
using Xunit;

namespace Tellie.Tests;

/// <summary>
/// Android knows an M3U channel by its address (it has no ids); this app may know it by its guide id. What travels between the two,
/// in a backup file or a sync, has to use the address, or favourites, groups, numbers and names are silently dropped.
/// </summary>
public class BackupCrossAppTests
{
    private static async Task<(Fixture F, long Id)> M3u()
    {
        var f = new Fixture();
        var id = await f.Providers.SaveAsync(new Provider { Name = "List", Type = ProviderType.M3u, Url = "http://h/list.m3u" });
        var d = new CatalogueData { Kinds = { Kind.Live } };
        d.Categories.Add(new Category { Kind = Kind.Live, RemoteId = "News", Name = "News" });
        d.Channels.Add(new Channel { RemoteId = "bbc1", Name = "BBC One", CategoryRemoteId = "News", StreamUrl = "http://h/live/1.ts|User-Agent=Box", TvgId = "bbc1" });
        await f.Cat.SaveCatalogueAsync(id, d);
        return (f, id);
    }

    [Fact]
    public async Task A_channel_listed_in_two_categories_has_Androids_id_in_both()
    {
        var f = new Fixture();
        using var _ = f;
        var id = await f.Providers.SaveAsync(new Provider { Name = "List", Type = ProviderType.M3u, Url = "http://h/list.m3u" });
        var list = await Tellie.Core.Parsing.M3uParser.ParseAsync(
            "#EXTM3U\n#EXTINF:-1 tvg-id=\"bbc1\" group-title=\"UK\",BBC One\nhttp://h/live/1.ts\n#EXTINF:-1 tvg-id=\"bbc1\" group-title=\"Mine\",BBC One\nhttp://h/live/1.ts\n");
        var d = new CatalogueData { Kinds = { Kind.Live } };
        d.Categories.AddRange(list.Categories);
        d.Channels.AddRange(list.Channels);
        await f.Cat.SaveCatalogueAsync(id, d);
        await using (var c = await f.Db.OpenAsync())
            await c.ExecuteAsync("INSERT INTO favourite(providerId,kind,itemId,addedAt,sortOrder) SELECT @id,0,id,id,id FROM channel WHERE providerId=@id", new { id });

        var backup = new BackupService(f.Db, f.Providers, f.Settings);
        var path = Path.Combine(Path.GetTempPath(), "tellie-x-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await backup.SaveForAndroidAsync(path);
            var got = SyncConverter.FromAndroidBackup(File.ReadAllText(path)).Playlists[0].Playlist;
            Assert.Equal(new[] { "http://h/live/1.ts", "http://h/live/1.ts#in=Mine" }, got.Favourites.Select(x => x.RemoteId).Order(StringComparer.Ordinal));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task A_file_for_Android_names_M3U_channels_by_their_address()
    {
        var (f, id) = await M3u();
        using var _ = f;
        await using (var c = await f.Db.OpenAsync())
        {
            await c.ExecuteAsync("UPDATE channel SET customNumber=101, hidden=1 WHERE providerId=@id", new { id });
            await c.ExecuteAsync("INSERT INTO favourite(providerId,kind,itemId,addedAt,sortOrder) SELECT @id,0,id,1,0 FROM channel WHERE providerId=@id", new { id });
        }
        var path = Path.Combine(Path.GetTempPath(), "tellie-x-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var backup = new BackupService(f.Db, f.Providers, f.Settings);
            await backup.SaveForAndroidAsync(path);
            var got = SyncConverter.FromAndroidBackup(File.ReadAllText(path)).Playlists[0].Playlist;
            Assert.Equal("http://h/live/1.ts", got.Favourites.Single().RemoteId);
            Assert.Equal("http://h/live/1.ts", got.ChannelNumbers.Single().Channel);
            Assert.Equal("http://h/live/1.ts", got.HiddenChannels.Single());
            // This app's own backup keeps its own ids.
            Assert.Equal("bbc1", (await backup.BuildAsync()).Playlists[0].Favourites.Single().RemoteId);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task A_channel_named_by_its_address_is_found_again()
    {
        var (f, id) = await M3u();
        using var _ = f;
        var from = new Tellie.Core.Backup.BPlaylist
        {
            Name = "List", Type = "M3u", Url = "http://h/list.m3u",
            Favourites = { new("Live", "http://h/live/1.ts") },
            Groups = { new("Mine", 0, new() { "http://h/live/1.ts" }) },
            HiddenChannels = { "http://h/live/1.ts" }, LockedChannels = { "http://h/live/1.ts" },
            ChannelNumbers = { new("http://h/live/1.ts", 101) },
            ChannelEdits = { new("http://h/live/1.ts", "One", null, null) },
        };
        await new BackupService(f.Db, f.Providers, f.Settings).ApplyUserDataAsync(id, from);
        await using var c = await f.Db.OpenAsync();
        var ch = await c.QuerySingleAsync<(long Hidden, long Lock, long Number, string Name)>(
            "SELECT hidden AS Hidden, parentalLock AS Lock, customNumber AS Number, customName AS Name FROM channel WHERE providerId=@id", new { id });
        Assert.Equal((1L, 1L, 101L, "One"), ch);
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM favourite WHERE providerId=@id", new { id }));
        Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM custom_group_channel"));
    }

    [Fact]
    public async Task Neither_kind_of_backup_holds_the_login_that_is_inside_M3U_addresses()
    {
        const string list = "http://h/get.php?username=bob&password=s3cret-pw";
        static async Task<long> Load(Fixture f)
        {
            var id = await f.Providers.SaveAsync(new Provider { Name = "List", Type = ProviderType.M3u, Url = list });
            var d = new CatalogueData { Kinds = { Kind.Live, Kind.Movie } };
            d.Categories.Add(new Category { Kind = Kind.Live, RemoteId = "News", Name = "News" });
            d.Categories.Add(new Category { Kind = Kind.Movie, RemoteId = "Films", Name = "Films" });
            d.Channels.Add(new Channel { RemoteId = "http://h/live/bob/s3cret-pw/1.ts", Name = "BBC One", CategoryRemoteId = "News", StreamUrl = "http://h/live/bob/s3cret-pw/1.ts" });
            d.Movies.Add(new Movie { RemoteId = "http://h/play?username=bob&password=s3cret-pw&id=7", Name = "A Film", CategoryRemoteId = "Films", StreamUrl = "http://h/play?id=7" });
            await f.Cat.SaveCatalogueAsync(id, d);
            return id;
        }
        using var a = new Fixture();
        var id = await Load(a);
        await using (var c = await a.Db.OpenAsync())
        {
            await c.ExecuteAsync("INSERT INTO favourite(providerId,kind,itemId,addedAt,sortOrder) SELECT @id,0,id,1,0 FROM channel WHERE providerId=@id", new { id });
            await c.ExecuteAsync("INSERT INTO favourite(providerId,kind,itemId,addedAt,sortOrder) SELECT @id,1,id,1,1 FROM movie WHERE providerId=@id", new { id });
            await c.ExecuteAsync("UPDATE channel SET hidden=1 WHERE providerId=@id", new { id });
        }
        var path = Path.Combine(Path.GetTempPath(), "tellie-x-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var backup = new BackupService(a.Db, a.Providers, a.Settings);
            foreach (var android in new[] { false, true })
            {
                if (android) await backup.SaveForAndroidAsync(path); else await backup.SaveToFileAsync(path);
                var text = File.ReadAllText(path);
                Assert.DoesNotContain("s3cret-pw", text);
                var got = android ? SyncConverter.FromAndroidBackup(text).Playlists[0].Playlist : Tellie.Core.Backup.BackupFile.Decode(text).Playlists[0];
                using var b = new Fixture();
                var bid = await Load(b);
                await new BackupService(b.Db, b.Providers, b.Settings).ApplyUserDataAsync(bid, got);
                await using var c = await b.Db.OpenAsync();
                Assert.Equal(2, await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM favourite WHERE providerId=@bid", new { bid }));
                Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT hidden FROM channel WHERE providerId=@bid", new { bid }));
            }
        }
        finally { File.Delete(path); }
    }
}
