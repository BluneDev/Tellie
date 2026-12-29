using System.Net;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Tellie.Data.Services;
using Tellie.Playback;

namespace Tellie.Tests;

/// <summary>A merged channel plays through another source when its own is dead, so it records through it too.</summary>
public class MergedRecordingTests
{
    [Fact]
    public async Task A_recording_goes_on_to_the_next_source_when_the_first_is_dead()
    {
        var (server, url) = Serve(async ctx =>
        {
            if (!ctx.Request.Url!.AbsolutePath.EndsWith("/2.ts")) { ctx.Response.StatusCode = 404; ctx.Response.Close(); return; }
            ctx.Response.ContentType = "video/mp2t"; ctx.Response.SendChunked = true;
            await ctx.Response.OutputStream.WriteAsync(new byte[188 * 2000]); // more than the recorder buffers before it writes
            await ctx.Response.OutputStream.FlushAsync();
            await Task.Delay(TimeSpan.FromSeconds(30)); // stays open, as a live stream does
        });
        using var _ = server;
        using var f = new Fixture();
        var folder = Path.Combine(Path.GetTempPath(), "tellie-merge-" + Guid.NewGuid().ToString("N"));
        f.Settings.Update(s => s.RecordFolder = folder);
        var pid = await f.AddProvider();
        var data = Fixture.Data("BBC One", "BBC One SD");
        for (var i = 0; i < data.Channels.Count; i++) data.Channels[i].StreamUrl = $"{url}{i + 1}.ts";
        await f.Cat.SaveCatalogueAsync(pid, data);
        var all = await f.Cat.GetAllChannelsAsync(pid);
        var head = all.Single(c => c.Name == "BBC One");
        await f.Cat.SetMergesAsync(pid, new[] { (all.Single(c => c.Name == "BBC One SD").Id, head.Id) });
        head = (await f.Cat.GetChannelAsync(head.Id))!;

        using var http = new HttpClient();
        var recordings = new RecordingService(f.Rec, f.Rules, f.Cat, f.Epg, new ProviderCache(f.Providers), new ChannelIndex(f.Cat), f.Settings,
            new StatusService(), http, new StreamLinks(http), new ServerRecorder(f.Rec, f.Providers, f.Cat));
        try
        {
            var made = await recordings.ScheduleAsync(RecordingPlanner.RecordNow(head, null, DateTimeOffset.UtcNow, 0));
            Tellie.Core.Models.Recording? now = null;
            for (var i = 0; i < 300 && !(now?.Bytes > 0 || now?.Status == RecStatus.Failed); i++)
            {
                await Task.Delay(100);
                now = (await f.Rec.WithStatusAsync(RecStatus.Recording, RecStatus.Failed)).SingleOrDefault(r => r.Id == made.Id);
                if (now?.Location is { } p && File.Exists(p)) now.Bytes = new FileInfo(p).Length;
            }
            Assert.Equal((RecStatus.Recording, true), (now?.Status, now?.Bytes > 0));
            await recordings.DeleteAsync(now!, deleteFile: true);
        }
        finally { server.Stop(); try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static (HttpListener, string) Serve(Func<HttpListenerContext, Task> handler)
    {
        for (var port = 18200; port < 18300; port++)
        {
            var l = new HttpListener();
            var prefix = $"http://127.0.0.1:{port}/";
            l.Prefixes.Add(prefix);
            try { l.Start(); } catch (HttpListenerException) { continue; }
            _ = Task.Run(async () =>
            {
                while (l.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = await l.GetContextAsync(); } catch { return; }
                    _ = Task.Run(async () => { try { await handler(ctx); } catch { try { ctx.Response.Abort(); } catch { } } });
                }
            });
            return (l, prefix);
        }
        throw new InvalidOperationException("no free port");
    }
}
