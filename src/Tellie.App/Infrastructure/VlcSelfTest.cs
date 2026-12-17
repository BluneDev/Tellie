using System.Net;
using Tellie.Playback;

namespace Tellie.App.Infrastructure;

/// <summary>
/// Diagnostic: <c>Tellie.exe --vlc-test &lt;audio-or-video-file&gt; &lt;result.txt&gt;</c> loads LibVLC and plays the file twice
/// (directly, then as a "live" HTTP stream through the reconnecting input), writing what happened to the result file.
/// </summary>
public static class VlcSelfTest
{
    public static bool TryParse(string[] args, out string file, out string result)
    {
        file = result = "";
        var i = Array.IndexOf(args, "--vlc-test");
        if (i < 0 || i + 2 >= args.Length) return false;
        file = args[i + 1]; result = args[i + 2];
        return true;
    }

    public static async Task RunAsync(PlayerService player, string file, string resultPath)
    {
        var log = new List<string>();
        void L(string s) { log.Add($"{DateTime.Now:HH:mm:ss.fff} {s}"); }
        try
        {
            var err = player.Initialise();
            L(err == null ? "LibVLC loaded" : "LibVLC FAILED: " + err);
            if (err == null)
            {
                player.Volume = 0;
                L("direct file: " + await TryPlayAsync(player, new PlayRequest(new Uri(file).AbsoluteUri, IsLive: false)));
                player.Stop(); await Task.Delay(500);

                var port = 18990 + Random.Shared.Next(0, 8);
                var prefix = $"http://127.0.0.1:{port}/";
                using var listener = new HttpListener(); listener.Prefixes.Add(prefix); listener.Start();
                var bytes = await File.ReadAllBytesAsync(file);
                _ = Task.Run(async () =>
                {
                    while (listener.IsListening)
                    {
                        HttpListenerContext ctx;
                        try { ctx = await listener.GetContextAsync(); } catch { break; }
                        try { ctx.Response.ContentType = "audio/wav"; ctx.Response.ContentLength64 = bytes.Length; await ctx.Response.OutputStream.WriteAsync(bytes); ctx.Response.Close(); } catch { }
                    }
                });
                L("live http (reconnecting input): " + await TryPlayAsync(player, new PlayRequest(prefix + "live.wav", IsLive: true)));
                L($"reconnect stream state after test: {player.State}");
                player.Stop(); await Task.Delay(500);
                listener.Stop();
            }
        }
        catch (Exception ex) { L("EXCEPTION " + ex); }
        await File.WriteAllLinesAsync(resultPath, log);
    }

    private static async Task<string> TryPlayAsync(PlayerService p, PlayRequest req)
    {
        var states = new List<string>();
        void On(PlayerState s) => states.Add(s.ToString());
        p.StateChanged += On;
        try
        {
            p.Play(req);
            long first = -1, last = -1;
            for (var i = 0; i < 80; i++)
            {
                await Task.Delay(100);
                if (p.State == PlayerState.Playing)
                {
                    var t = p.PositionMs;
                    if (first < 0 && t > 0) first = t;
                    last = t;
                    if (first >= 0 && last - first > 700) return $"PLAYING, position advanced {first}->{last} ms. states: {string.Join(">", states)}";
                }
                if (p.State == PlayerState.Error) return $"ERROR {p.LastError}. states: {string.Join(">", states)}";
            }
            return $"TIMEOUT state={p.State} position={p.PositionMs} states: {string.Join(">", states)}";
        }
        finally { p.StateChanged -= On; }
    }
}
