using Tellie.Core.Models;
using Tellie.Data;
using Tellie.Data.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Tellie.App.Infrastructure;

/// <summary>Developer aid: "--demo playlist.m3u [guide.xml]" adds a local test playlist so screens can be checked without a provider.</summary>
public static class DemoSeed
{
    public static void Run(IServiceProvider sp, string[] args)
    {
        var i = Array.IndexOf(args, "--demo");
        if (i < 0 || i + 1 >= args.Length) return;
        var m3u = args[i + 1];
        var guide = i + 2 < args.Length && !args[i + 2].StartsWith("--") ? args[i + 2] : null;
        // On a pool thread: blocking the UI thread on async code would deadlock under the dispatcher context.
        Task.Run(async () =>
        {
            var repo = sp.GetRequiredService<ProviderRepository>();
            if ((await repo.ListAsync()).Count > 0) return;
            var id = await repo.SaveAsync(new Provider { Name = "Demo playlist", Type = ProviderType.M3u, Url = m3u, EpgUrls = guide ?? "" });
            await sp.GetRequiredService<PlaylistSyncService>().SyncAsync(id);
            if (guide != null) await sp.GetRequiredService<EpgService>().RefreshAsync(id, force: true);
            // "--demo-vod N": N films and N/5 series spread over a dozen categories each, to check browsing a large catalogue.
            var v = Array.IndexOf(args, "--demo-vod");
            if (v >= 0 && v + 1 < args.Length && int.TryParse(args[v + 1], out var n) && n > 0)
            {
                var cats = new List<Category>(); var movies = new List<Movie>(); var shows = new List<Series>();
                var genres = new[] { "Action", "Comedy", "Drama", "Horror", "Sci-Fi", "Family", "Documentary", "Thriller", "Romance", "Animation", "Western", "Crime" };
                for (var g = 0; g < genres.Length; g++)
                {
                    cats.Add(new Category { RemoteId = "m" + g, Name = genres[g], Kind = Kind.Movie });
                    cats.Add(new Category { RemoteId = "s" + g, Name = genres[g] + " series", Kind = Kind.Series });
                }
                for (var i = 0; i < n; i++) movies.Add(new Movie { RemoteId = "m" + i, Name = "Film " + i + " " + genres[i % 12], CategoryRemoteId = "m" + (i % 12), Plot = "A sample film.", Poster = null });
                for (var i = 0; i < n / 5; i++) shows.Add(new Series { RemoteId = "s" + i, Name = "Show " + i + " " + genres[i % 12], CategoryRemoteId = "s" + (i % 12), Plot = "A sample series." });
                await sp.GetRequiredService<CatalogueRepository>().AddVodAsync(id, cats, movies, shows);
            }
            // "--demo-rec": a running recording of what is on the second channel now, so the guide's recording look can be checked.
            if (args.Contains("--demo-rec"))
            {
                var ch = (await sp.GetRequiredService<CatalogueRepository>().GetAllChannelsAsync(id)).Skip(1).FirstOrDefault();
                if (ch != null && (await sp.GetRequiredService<EpgRepository>().NowNextAsync(ch.Id, DateTimeOffset.UtcNow)).Now is { } now)
                    await sp.GetRequiredService<RecordingRepository>().SaveAsync(new Recording { ProviderId = id, ChannelId = ch.Id, ChannelName = ch.Name, Title = now.Title, ProgrammeStart = now.Start,
                        ScheduledStart = now.Start, ScheduledEnd = now.Stop, ActualStart = now.Start, Status = RecStatus.Recording, Bytes = 1_000_000 });
            }
        }).GetAwaiter().GetResult();
    }
}
