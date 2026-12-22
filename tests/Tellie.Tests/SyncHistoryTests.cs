using Tellie.Core.Sync;
using Tellie.Data;

namespace Tellie.Tests;

/// <summary>Watch history between a follower and its master.</summary>
public class SyncHistoryTests
{
    private static WHistory With(string remoteId, long position, long at) => new()
    {
        Playlists = { new WHistoryPlaylist { Type = "XTREAM", Url = "http://h", Progress = { new WProgress("MOVIE", remoteId, "", position, 1000, at, false) } } },
    };

    [Fact]
    public async Task It_crosses_sealed_and_the_answer_comes_back()
    {
        var keys = new Dictionary<string, byte[]> { ["box"] = SyncProtocol.NewKey() };
        WHistory? got = null;
        using var server = new SyncServer(id => keys.GetValueOrDefault(id), (_, _, _) => { }, _ => Task.FromResult(""),
            history: (h, _) => { got = h; var mine = With("9", 5, 6); mine.Now = 77; return Task.FromResult(mine); });
        server.Start();
        var client = new SyncClient(new HttpClient());
        var url = new Uri($"http://127.0.0.1:{server.Port}/");

        var theirs = With("1", 2, 3); theirs.Since = 4;
        // Long enough that it cannot arrive along with the request head.
        theirs.Playlists[0].Recent.AddRange(Enumerable.Range(0, 2000).Select(i => new WRecent("channel " + i, i)));
        var back = await client.HistoryAsync(url, "box", keys["box"], theirs);

        Assert.Equal(4, got!.Since);
        Assert.Equal(2000, got.Playlists[0].Recent.Count);
        Assert.Equal(77, back!.Now);
        Assert.Equal("9", back.Playlists[0].Progress[0].RemoteId);
        await Assert.ThrowsAsync<SyncException>(() => client.HistoryAsync(url, "stranger", keys["box"], theirs));
        await Assert.ThrowsAsync<SyncException>(() => client.HistoryAsync(url, "box", SyncProtocol.NewKey(), theirs));
    }

    [Fact]
    public async Task A_master_too_old_to_know_history_is_not_an_error()
    {
        var key = SyncProtocol.NewKey();
        using var server = new SyncServer(_ => key, (_, _, _) => { }, _ => Task.FromResult(""));
        server.Start();
        Assert.Null(await new SyncClient(new HttpClient()).HistoryAsync(new Uri($"http://127.0.0.1:{server.Port}/"), "box", key, With("1", 2, 3)));
    }

    [Fact]
    public async Task The_newer_position_is_the_one_kept()
    {
        using var f = new Fixture();
        var id = await f.AddProvider();
        var data = new CatalogueData { Kinds = { Tellie.Core.Models.Kind.Movie } };
        data.Movies.Add(new Tellie.Core.Models.Movie { RemoteId = "m1", Name = "A film", StreamUrl = "http://h/m1" });
        await f.Cat.SaveCatalogueAsync(id, data);
        var user = new UserDataRepository(f.Db);
        static Tellie.Core.Backup.BProgress At(long position, long at) => new("Movie", "m1", "", position, 1000, at, false);

        Assert.True(await user.MergeHistoryAsync(id, new[] { At(100, 50) }, []));
        Assert.False(await user.MergeHistoryAsync(id, new[] { At(900, 40) }, [])); // older
        Assert.False(await user.MergeHistoryAsync(id, new[] { At(900, 50) }, [])); // the same entry again
        Assert.Equal(100, (await user.ProgressSinceAsync(id, 0)).Single().PositionMs);
        Assert.True(await user.MergeHistoryAsync(id, new[] { At(200, 60) }, []));
        Assert.Equal(200, (await user.ProgressSinceAsync(id, 0)).Single().PositionMs);
        Assert.Empty(await user.ProgressSinceAsync(id, 60));
    }
}
