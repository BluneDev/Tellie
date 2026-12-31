using Dapper;
using Tellie.Core.Backup;
using Tellie.Core.Models;
using Tellie.Core.Sync;
using Tellie.Data;
using Tellie.Data.Services;
using Xunit;

namespace Tellie.Tests;

/// <summary>
/// A category of yours may hold channels of other playlists. A channel id repeats between playlists, so a backup names the
/// playlist of each of those: listed as a bare id it would come back as another channel, and left out it would be lost.
/// </summary>
public class BackupOtherPlaylistTests
{
    private static async Task<long> Load(Fixture f, string name, string url, params (string Id, string Name)[] channels)
    {
        var id = await f.Providers.SaveAsync(new Provider { Name = name, Type = ProviderType.M3u, Url = url });
        var d = new CatalogueData { Kinds = { Kind.Live } };
        d.Categories.Add(new Category { Kind = Kind.Live, RemoteId = "News", Name = "News" });
        foreach (var (rid, n) in channels)
            d.Channels.Add(new Channel { RemoteId = rid, Name = n, CategoryRemoteId = "News", StreamUrl = $"http://h/{name}/{rid}.ts" });
        await f.Cat.SaveCatalogueAsync(id, d);
        return id;
    }

    private static async Task<long> ChannelId(Fixture f, long provider, string name)
    {
        await using var c = await f.Db.OpenAsync();
        return await c.ExecuteScalarAsync<long>("SELECT id FROM channel WHERE providerId=@provider AND name=@name", new { provider, name });
    }

    private static async Task<List<string>> Members(Fixture f, string group)
    {
        await using var c = await f.Db.OpenAsync();
        return (await c.QueryAsync<string>("""
            SELECT ch.name FROM custom_group g JOIN custom_group_channel m ON m.groupId=g.id JOIN channel ch ON ch.id=m.channelId
            WHERE g.name=@group ORDER BY m.sortOrder
            """, new { group })).ToList();
    }

    /// <summary>Both playlists use the id "1". "Mine" belongs to One and holds: Two's Sport, One's News, Two's Films.</summary>
    private static async Task<Fixture> Original()
    {
        var f = new Fixture();
        var one = await Load(f, "One", "http://h/one.m3u", ("1", "One News"));
        var two = await Load(f, "Two", "http://h/two.m3u", ("1", "Two Sport"), ("2", "Two Films"));
        var g = await f.User.SaveGroupAsync(new CustomGroup { ProviderId = one, Name = "Mine" });
        foreach (var id in new[] { await ChannelId(f, two, "Two Sport"), await ChannelId(f, one, "One News"), await ChannelId(f, two, "Two Films") })
            await f.User.AddToGroupAsync(g, new[] { id });
        return f;
    }

    private static async Task<Fixture> Restore(IReadOnlyList<BPlaylist> from, Func<int, bool>? skip = null)
    {
        var f = new Fixture();
        var backup = new BackupService(f.Db, f.Providers, f.Settings);
        var done = new List<(BPlaylist, long)>();
        for (var i = 0; i < from.Count; i++)
        {
            if (skip?.Invoke(i) == true) continue;
            var id = from[i].Name == "One"
                ? await Load(f, "One", "http://h/one.m3u", ("1", "One News"))
                : await Load(f, "Two", "http://h/two.m3u", ("1", "Two Sport"), ("2", "Two Films"));
            await backup.ApplyUserDataAsync(id, from[i]);
            done.Add((from[i], id));
        }
        await backup.ApplyOtherPlaylistsAsync(done);
        return f;
    }

    [Fact]
    public async Task Another_playlists_channel_is_not_listed_as_one_of_the_categorys_own()
    {
        using var f = await Original();
        var file = await new BackupService(f.Db, f.Providers, f.Settings).BuildAsync();
        Assert.Equal(new[] { "1" }, file.Playlists.Single(p => p.Name == "One").Groups.Single().Channels);
    }

    [Fact]
    public async Task A_restore_brings_back_other_playlists_channels_in_their_places()
    {
        using var f = await Original();
        var file = BackupFile.Decode(BackupFile.Encode(await new BackupService(f.Db, f.Providers, f.Settings).BuildAsync()));
        using var restored = await Restore(file.Playlists);
        Assert.Equal(new[] { "Two Sport", "One News", "Two Films" }, await Members(restored, "Mine"));
    }

    [Fact]
    public async Task The_file_for_Android_carries_them_too()
    {
        using var f = await Original();
        var path = Path.Combine(Path.GetTempPath(), "tellie-x-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            await new BackupService(f.Db, f.Providers, f.Settings).SaveForAndroidAsync(path);
            var got = SyncConverter.FromAndroidBackup(File.ReadAllText(path)).Playlists.Select(p => p.Playlist).ToList();
            using var restored = await Restore(got);
            Assert.Equal(new[] { "Two Sport", "One News", "Two Films" }, await Members(restored, "Mine"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task A_playlist_that_was_not_restored_costs_only_its_own_channels()
    {
        using var f = await Original();
        var file = await new BackupService(f.Db, f.Providers, f.Settings).BuildAsync();
        using var restored = await Restore(file.Playlists, skip: i => file.Playlists[i].Name == "Two");
        Assert.Equal(new[] { "One News" }, await Members(restored, "Mine"));
    }

    [Fact]
    public async Task A_login_inside_another_playlists_channel_addresses_stays_out_of_the_file()
    {
        const string url = "http://h/get.php?username=bob&password=s3cret-pw";
        const string channel = "http://h/live/bob/s3cret-pw/7.ts";
        using var f = new Fixture();
        var one = await Load(f, "One", "http://h/one.m3u", ("1", "One News"));
        var two = await Load(f, "Two", url, (channel, "Two Sport"));
        var g = await f.User.SaveGroupAsync(new CustomGroup { ProviderId = one, Name = "Mine" });
        await f.User.AddToGroupAsync(g, new[] { await ChannelId(f, two, "Two Sport") });

        var backup = new BackupService(f.Db, f.Providers, f.Settings);
        var text = BackupFile.Encode(await backup.BuildAsync());
        Assert.DoesNotContain("s3cret-pw", text);

        using var b = new Fixture();
        var bone = await Load(b, "One", "http://h/one.m3u", ("1", "One News"));
        var btwo = await Load(b, "Two", url, (channel, "Two Sport"));
        var into = new BackupService(b.Db, b.Providers, b.Settings);
        var file = BackupFile.Decode(text);
        var pairs = new List<(BPlaylist, long)> { (file.Playlists.Single(p => p.Name == "One"), bone), (file.Playlists.Single(p => p.Name == "Two"), btwo) };
        foreach (var (p, id) in pairs) await into.ApplyUserDataAsync(id, p);
        await into.ApplyOtherPlaylistsAsync(pairs);
        Assert.Equal(new[] { "Two Sport" }, await Members(b, "Mine"));
    }
}
