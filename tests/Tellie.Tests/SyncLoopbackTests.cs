using Tellie.Core.Security;
using Tellie.Core.Sync;
using Xunit;

namespace Tellie.Tests;

public class SyncLoopbackTests
{
    private sealed class Rig : IDisposable
    {
        public readonly Dictionary<string, byte[]> Keys = new();
        public readonly SyncServer Server;
        public readonly SyncClient Client = new(new HttpClient());
        public string Json = new WSnapshot { KeepSettings = true }.Encode();
        public Uri Url => new($"http://127.0.0.1:{Server.Port}/");
        public Rig()
        {
            Server = new SyncServer(id => Keys.GetValueOrDefault(id), (id, key, _) => Keys[id] = key, _ => Task.FromResult(Json));
            Server.Start();
        }
        public void Dispose() => Server.Dispose();
    }

    [Fact]
    public async Task A_follower_pairs_with_the_code_then_pulls_and_gets_not_modified_the_second_time()
    {
        using var rig = new Rig();
        await rig.Client.HelloAsync(rig.Url, "Lounge TV");
        Assert.NotNull(rig.Server.Pairing);
        Assert.Equal("Lounge TV", rig.Server.Pairing!.FollowerName);

        var (id, key) = await rig.Client.PairAsync(rig.Url, rig.Server.Pairing.Code, "Lounge TV");
        Assert.Equal(24, id.Length);
        Assert.Equal(key, rig.Keys[id]);

        var (snap, hash) = await rig.Client.PullAsync(rig.Url, id, key, null);
        Assert.NotNull(snap); Assert.True(snap!.KeepSettings); Assert.NotNull(hash);

        var (again, hash2) = await rig.Client.PullAsync(rig.Url, id, key, hash);
        Assert.Null(again); Assert.Equal(hash, hash2);

        rig.Json = new WSnapshot { KeepSettings = false }.Encode();
        var (changed, _) = await rig.Client.PullAsync(rig.Url, id, key, hash);
        Assert.NotNull(changed); Assert.False(changed!.KeepSettings);
    }

    [Fact]
    public async Task A_wrong_code_is_refused_and_five_wrong_ones_close_the_pairing()
    {
        using var rig = new Rig();
        await rig.Client.HelloAsync(rig.Url, "TV");
        var right = rig.Server.Pairing!.Code;
        var wrong = right == "000000" ? "111111" : "000000";
        for (var i = 0; i < SyncProtocol.PairTries; i++) await Assert.ThrowsAsync<SyncException>(() => rig.Client.PairAsync(rig.Url, wrong, "TV"));
        await Assert.ThrowsAsync<SyncException>(() => rig.Client.PairAsync(rig.Url, right, "TV"));
        Assert.Empty(rig.Keys);
    }

    [Fact]
    public async Task An_unknown_follower_cannot_pull_and_a_wrong_key_cannot_read()
    {
        using var rig = new Rig();
        await Assert.ThrowsAsync<SyncException>(() => rig.Client.PullAsync(rig.Url, "0123456789abcdef01234567", SyncProtocol.NewKey(), null));
        await rig.Client.HelloAsync(rig.Url, "TV");
        var (id, _) = await rig.Client.PairAsync(rig.Url, rig.Server.Pairing!.Code, "TV");
        await Assert.ThrowsAsync<SyncException>(() => rig.Client.PullAsync(rig.Url, id, SyncProtocol.NewKey(), null));
    }

    [Fact]
    public async Task Pairing_without_hello_is_refused()
    {
        using var rig = new Rig();
        await Assert.ThrowsAsync<SyncException>(() => rig.Client.PairAsync(rig.Url, "123456", "TV"));
    }

    [Fact]
    public void The_saved_state_is_protected_and_comes_back()
    {
        var path = Path.Combine(Path.GetTempPath(), "tellie-sync-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var f = new SyncStateFile(path, new Reverse());
            f.Update(s => { s.Role = SyncRole.Master; s.Followers.Add(new PairedFollower { Id = "a", Name = "TV", Key = "k" }); });
            Assert.DoesNotContain("\"Key\"", File.ReadAllText(path));
            var s2 = new SyncStateFile(path, new Reverse()).Load();
            Assert.Equal(SyncRole.Master, s2.Role); Assert.Equal("k", s2.Followers[0].Key);
            File.WriteAllText(path, "garbage");
            Assert.Equal(SyncRole.Off, new SyncStateFile(path, new Reverse()).Load().Role);
        }
        finally { File.Delete(path); }
    }

    private sealed class Reverse : ICredentialProtector
    {
        public string Protect(string plain) => new string(plain.Reverse().ToArray());
        public string Unprotect(string stored) => new string(stored.Reverse().ToArray());
    }
}
