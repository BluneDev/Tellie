using Tellie.Core.Backup;
using Tellie.Core.Models;
using Tellie.Core.Sync;
using Tellie.Data.Services;

namespace Tellie.Tests;

/// <summary>A backup holds the playlists' logins only when they are asked for.</summary>
public class BackupLoginTests
{
    private static async Task<(BackupService, Fixture)> Make()
    {
        var f = new Fixture();
        await f.Providers.SaveAsync(new Provider { Name = "X", Type = ProviderType.Xtream, Url = "http://x.example", Username = "ann", Password = "secret-x" });
        await f.Providers.SaveAsync(new Provider { Name = "M", Type = ProviderType.M3u, Url = "http://m.example/get.php?username=bob&password=secret-m&type=m3u" });
        return (new BackupService(f.Db, f.Providers, f.Settings), f);
    }

    private static string NewPath() => Path.Combine(Path.GetTempPath(), "tellie-b-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public async Task Logins_are_in_a_backup_only_when_asked_for_and_restore_without_typing()
    {
        var (backup, f) = await Make();
        using var _ = f;
        var path = NewPath();
        await backup.SaveToFileAsync(path);
        var plain = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("secret-", plain);
        Assert.DoesNotContain("\"Password\"", plain);
        Assert.All(BackupFile.Decode(plain).Playlists, p => Assert.False(p.HasLogin));

        await backup.SaveToFileAsync(path, includeLogins: true);
        var file = BackupFile.Decode(await File.ReadAllTextAsync(path));
        Assert.All(file.Playlists, p => Assert.True(p.HasLogin));
        Assert.DoesNotContain("secret-m", file.Playlists.Single(p => p.Name == "M").Url); // the address keeps its place-holders

        using var g = new Fixture();
        var there = new BackupService(g.Db, g.Providers, g.Settings);
        foreach (var b in file.Playlists) await there.CreateProviderAsync(b, b.Username, b.Password);
        var made = await g.Providers.ListAsync();
        var x = made.Single(p => p.Name == "X");
        Assert.Equal(("ann", "secret-x"), (x.Username, x.Password));
        Assert.Equal("http://m.example/get.php?username=bob&password=secret-m&type=m3u", made.Single(p => p.Name == "M").Url);
    }

    [Fact]
    public async Task A_backup_for_Android_carries_logins_only_when_asked_for_and_gives_them_back()
    {
        var (backup, f) = await Make();
        using var _ = f;
        var path = NewPath();
        await backup.SaveForAndroidAsync(path);
        var plain = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("secret-", plain);
        Assert.DoesNotContain("\"password\"", plain);

        await backup.SaveForAndroidAsync(path, includeLogins: true);
        var back = SyncConverter.FromAndroidBackup(await File.ReadAllTextAsync(path)).Playlists.Select(p => p.Playlist).ToList();
        Assert.Equal(("ann", "secret-x"), (back.Single(p => p.Name == "X").Username, back.Single(p => p.Name == "X").Password));
        Assert.Equal(("bob", "secret-m"), (back.Single(p => p.Name == "M").Username, back.Single(p => p.Name == "M").Password));
    }
}
