using Tellie.Core.Models;
using Tellie.Data;

namespace Tellie.Tests;

/// <summary>A merged channel has catch-up when any copy merged into it has it, and plays that copy's.</summary>
public class MergedCatchUpTests
{
    private static async Task<(Fixture F, Channel Head, Channel Short, Channel Long)> Merged()
    {
        var f = new Fixture();
        var id = await f.Providers.SaveAsync(new Provider { Name = "List", Type = ProviderType.M3u, Url = "http://h/list.m3u" });
        var d = new CatalogueData { Kinds = { Kind.Live } };
        d.Categories.Add(new Category { Kind = Kind.Live, RemoteId = "News", Name = "News" });
        d.Channels.Add(new Channel { RemoteId = "hd", Name = "One HD", CategoryRemoteId = "News", StreamUrl = "http://h/hd.ts" });
        d.Channels.Add(new Channel { RemoteId = "sd", Name = "One", CategoryRemoteId = "News", StreamUrl = "http://h/sd.ts", ArchiveDays = 2, CatchupSource = "shift|" });
        d.Channels.Add(new Channel { RemoteId = "raw", Name = "One RAW", CategoryRemoteId = "News", StreamUrl = "http://h/raw.ts", ArchiveDays = 5, CatchupSource = "shift|" });
        await f.Cat.SaveCatalogueAsync(id, d);
        var all = await f.Cat.GetAllChannelsAsync(id);
        Channel Of(string remote) => all.Single(c => c.RemoteId == remote);
        await f.Cat.SetMergesAsync(id, new[] { (Of("sd").Id, Of("hd").Id), (Of("raw").Id, Of("hd").Id) });
        return (f, Of("hd"), Of("sd"), Of("raw"));
    }

    [Fact]
    public async Task Every_list_shows_the_merged_channel_with_catch_up()
    {
        var (f, head, _, _) = await Merged();
        using var fixture = f;
        await f.User.ToggleFavouriteAsync(head.ProviderId, Kind.Live, head.Id);
        await f.User.MarkWatchedAsync(head);
        var category = (await f.Cat.GetChannelsAsync(head.CategoryId!.Value)).Single();
        var every = (await f.Cat.GetAllChannelsAsync()).Single(c => c.Id == head.Id);
        var one = (await f.Cat.GetChannelAsync(head.Id))!;
        var favourite = (await f.User.GetFavouriteChannelsAsync()).Single();
        var recent = (await f.User.GetRecentChannelsAsync(10)).Single();
        Assert.All(new[] { category, every, one, favourite, recent }, c => { Assert.True(c.HasCatchUp); Assert.Equal(5, c.ArchiveDays); });
    }

    [Fact]
    public async Task Catch_up_plays_the_copy_with_the_longest_archive()
    {
        var (f, head, sd, raw) = await Merged();
        using var fixture = f;
        Assert.Equal(raw.Id, (await f.Cat.CatchUpSourceAsync((await f.Cat.GetChannelAsync(head.Id))!)).Id);
        Assert.Equal(sd.Id, (await f.Cat.CatchUpSourceAsync(sd)).Id); // its own, when it has one
    }
}
