using Tellie.Core.Parsing;
using Tellie.Playback;

namespace Tellie.Tests;

public class ReconnectingStreamTests
{
    /// <summary>Distinct 188-byte "packets": byte 0 is 0x47, the rest encode the packet number, so overlaps are findable.</summary>
    private static byte[] Packets(int from, int count)
    {
        var b = new byte[count * 188];
        for (var i = 0; i < count; i++)
        {
            var o = i * 188; var n = from + i;
            b[o] = 0x47;
            for (var k = 1; k < 188; k++) b[o + k] = (byte)((n * 31 + k * 7 + (n >> 8)) & 0xFF);
            b[o + 1] = (byte)(n & 0xFF); b[o + 2] = (byte)((n >> 8) & 0xFF); b[o + 3] = (byte)((n >> 16) & 0xFF);
        }
        return b;
    }

    private static ReconnectOptions Fast(int idle = 3) => new() { Backoff = TimeSpan.FromMilliseconds(1), StallTimeout = TimeSpan.FromMilliseconds(300), MaxIdleReconnects = idle, OverlapTimeout = TimeSpan.FromMilliseconds(300), NeedleBytes = 188 * 4 };

    private static ReconnectingStream.Opener Script(params Func<Stream>[] connections)
    {
        var i = 0;
        return _ => Task.FromResult(i < connections.Length ? connections[i++]() : new MemoryStream());
    }

    private static async Task<byte[]> ReadAll(ReconnectingStream s)
    {
        var ms = new MemoryStream(); var buf = new byte[1000];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int n;
        while ((n = await s.ReadAsync(buf.AsMemory(), cts.Token)) > 0) ms.Write(buf, 0, n);
        return ms.ToArray();
    }

    private sealed class Tracked : MemoryStream
    {
        public readonly TaskCompletionSource Closed = new();
        public Tracked() : base(Packets(0, 10)) { }
        protected override void Dispose(bool disposing) { Closed.TrySetResult(); base.Dispose(disposing); }
    }

    [Fact]
    public async Task Closes_a_connection_that_arrives_after_the_channel_was_left()
    {
        // Flicking past a channel: the provider answers just as we give up on it. Some allow only one connection.
        var answer = new TaskCompletionSource<Stream>();
        var s = new ReconnectingStream(_ => answer.Task, Fast());
        var reading = s.ReadAsync(new byte[1000].AsMemory()).AsTask();
        s.Dispose();
        var connection = new Tracked();
        answer.SetResult(connection);
        Assert.Equal(0, await reading.WaitAsync(TimeSpan.FromSeconds(5)));
        await connection.Closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Continues_across_a_closed_connection_without_repeating_the_overlap()
    {
        // Connection 1 carries packets 0..19; connection 2 restarts 6 packets earlier (14..39).
        using var s = new ReconnectingStream(Script(() => new MemoryStream(Packets(0, 20)), () => new MemoryStream(Packets(14, 26))), Fast());
        var all = await ReadAll(s);
        Assert.Equal(Packets(0, 40), all);
        Assert.Equal(1, s.Reconnects > 0 ? 1 : 0);
    }

    [Fact]
    public async Task Passes_everything_on_when_the_new_connection_does_not_overlap()
    {
        using var s = new ReconnectingStream(Script(() => new MemoryStream(Packets(0, 10)), () => new MemoryStream(Packets(100, 10))), Fast());
        var all = await ReadAll(s);
        Assert.Equal(Packets(0, 10).Concat(Packets(100, 10)).ToArray(), all); // a gap is allowed, a loss of the new data is not
    }

    [Fact]
    public async Task Handles_a_new_connection_that_resumes_exactly_where_the_last_stopped()
    {
        using var s = new ReconnectingStream(Script(() => new MemoryStream(Packets(0, 10)), () => new MemoryStream(Packets(6, 10))), Fast());
        Assert.Equal(Packets(0, 16), await ReadAll(s));
    }

    private sealed class HangingStream : Stream
    {
        public override async Task<int> ReadAsync(byte[] b, int o, int c, CancellationToken ct) { await Task.Delay(Timeout.Infinite, ct); return 0; }
        public override async ValueTask<int> ReadAsync(Memory<byte> m, CancellationToken ct = default) { await Task.Delay(Timeout.Infinite, ct); return 0; }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => 0; public override long Position { get => 0; set { } }
        public override void Flush() { } public override int Read(byte[] b, int o, int c) => 0;
        public override long Seek(long o, SeekOrigin r) => 0; public override void SetLength(long v) { } public override void Write(byte[] b, int o, int c) { }
    }

    [Fact]
    public async Task A_stalled_connection_is_dropped_and_reopened()
    {
        using var s = new ReconnectingStream(Script(() => new HangingStream(), () => new MemoryStream(Packets(0, 5))), Fast());
        Assert.Equal(Packets(0, 5), await ReadAll(s));
        Assert.True(s.Reconnects >= 1);
    }

    [Fact]
    public async Task A_failing_open_is_retried_then_the_stream_ends()
    {
        var calls = 0;
        using var s = new ReconnectingStream(_ => { calls++; throw new HttpRequestException("down"); }, Fast(idle: 2));
        Assert.Empty(await ReadAll(s));
        Assert.True(calls >= 2);
    }

    [Fact]
    public async Task Disposing_while_waiting_ends_the_read_promptly()
    {
        var s = new ReconnectingStream(_ => Task.FromResult<Stream>(new HangingStream()), new ReconnectOptions { StallTimeout = TimeSpan.FromMinutes(5) });
        var read = Task.Run(() => s.Read(new byte[100], 0, 100));
        await Task.Delay(100);
        s.Dispose();
        var done = await Task.WhenAny(read, Task.Delay(5000));
        Assert.Same(read, done);
        Assert.Equal(0, await read);
    }
}

public class HlsPlaylistTests
{
    [Fact]
    public void Master_playlist_picks_the_highest_bandwidth_and_resolves_relative_urls()
    {
        var p = HlsPlaylist.Parse("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=640x360\nlow/index.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=2400000\nhigh/index.m3u8\n", new Uri("http://h.example/live/master.m3u8"));
        Assert.True(p.IsMaster);
        Assert.Equal("http://h.example/live/high/index.m3u8", p.Best!.Uri);
    }

    [Fact]
    public void Media_playlist_numbers_segments_from_the_media_sequence()
    {
        var p = HlsPlaylist.Parse("#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXT-X-MEDIA-SEQUENCE:100\n#EXTINF:5.5,\na.ts\n#EXTINF:6.0,\nhttp://other/b.ts\n", new Uri("http://h/x/i.m3u8"));
        Assert.False(p.IsMaster);
        Assert.Equal(new long[] { 100, 101 }, p.Segments.Select(s => s.Sequence));
        Assert.Equal("http://h/x/a.ts", p.Segments[0].Uri);
        Assert.Equal(5.5, p.Segments[0].Duration);
        Assert.Equal("http://other/b.ts", p.Segments[1].Uri);
    }

    [Fact]
    public void Flags_encryption_and_separate_audio_so_recording_can_warn()
    {
        var enc = HlsPlaylist.Parse("#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"k\"\n#EXTINF:6,\na.ts\n", new Uri("http://h/i.m3u8"));
        Assert.True(enc.Encrypted);
        var none = HlsPlaylist.Parse("#EXTM3U\n#EXT-X-KEY:METHOD=NONE\n#EXTINF:6,\na.ts\n#EXT-X-ENDLIST\n", new Uri("http://h/i.m3u8"));
        Assert.False(none.Encrypted); Assert.True(none.EndList);
        var aud = HlsPlaylist.Parse("#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",URI=\"audio.m3u8\"\n#EXT-X-STREAM-INF:BANDWIDTH=1\nv.m3u8\n", new Uri("http://h/m.m3u8"));
        Assert.True(aud.HasSeparateRenditions);
    }
}

public class StreamRecorderTests
{
    private static byte[] Packets(int from, int count)
    {
        var b = new byte[count * 188];
        for (var i = 0; i < count; i++)
        {
            var o = i * 188; var n = from + i;
            b[o] = 0x47; b[o + 1] = (byte)(n & 0xFF); b[o + 2] = (byte)((n >> 8) & 0xFF);
            for (var k = 3; k < 188; k++) b[o + k] = (byte)((n * 31 + k * 7) & 0xFF);
        }
        return b;
    }

    private static (System.Net.HttpListener, string) Serve(Func<System.Net.HttpListenerContext, int, Task> handler)
    {
        for (var port = 18080; port < 18180; port++)
        {
            var l = new System.Net.HttpListener();
            var prefix = $"http://127.0.0.1:{port}/";
            l.Prefixes.Add(prefix);
            try { l.Start(); } catch (System.Net.HttpListenerException) { continue; }
            var n = 0;
            _ = Task.Run(async () =>
            {
                while (l.IsListening)
                {
                    System.Net.HttpListenerContext ctx;
                    try { ctx = await l.GetContextAsync(); } catch { return; }
                    var call = Interlocked.Increment(ref n);
                    _ = Task.Run(async () => { try { await handler(ctx, call); } catch { try { ctx.Response.Abort(); } catch { } } });
                }
            });
            return (l, prefix);
        }
        throw new InvalidOperationException("no free port");
    }

    [Fact]
    public async Task Records_a_live_ts_stream_across_provider_disconnects_with_no_repeats()
    {
        // The server serves 30 packets per connection, each connection starting 10 packets back, like a segmenting provider.
        var (l, url) = Serve(async (ctx, call) =>
        {
            var start = (call - 1) * 20;
            var data = Packets(start, 30);
            ctx.Response.ContentType = "video/mp2t"; ctx.Response.SendChunked = true;
            await ctx.Response.OutputStream.WriteAsync(data);
            await ctx.Response.OutputStream.FlushAsync();
            ctx.Response.Close();
        });
        using var _ = l;
        var path = Path.Combine(Path.GetTempPath(), "tellie-rec-" + Guid.NewGuid().ToString("N") + ".ts");
        try
        {
            using var http = new HttpClient();
            var rec = new StreamRecorder(http);
            using var cts = new CancellationTokenSource();
            // Stop after roughly 5 connections' worth of data has been written.
            var outcome = await rec.RecordAsync(url + "live.ts", path, null, null, cts.Token, b => { if (b >= 188 * 90) cts.Cancel(); });
            var bytes = await File.ReadAllBytesAsync(path);
            Assert.True(outcome.ReachedEnd);
            Assert.True(bytes.Length >= 188 * 90, $"only {bytes.Length} bytes");
            // Every packet number appears exactly once, in order.
            var nums = Enumerable.Range(0, bytes.Length / 188).Select(i => bytes[i * 188 + 1] | bytes[i * 188 + 2] << 8).ToList();
            Assert.Equal(Enumerable.Range(0, nums.Count), nums);
            Assert.True(outcome.Reconnects >= 1);
        }
        finally { l.Stop(); File.Delete(path); }
    }

    [Fact]
    public async Task Reports_a_refusal_instead_of_an_empty_success()
    {
        var (l, url) = Serve((ctx, _) => { ctx.Response.StatusCode = 403; ctx.Response.Close(); return Task.CompletedTask; });
        using var _ = l;
        var path = Path.Combine(Path.GetTempPath(), "tellie-rec-" + Guid.NewGuid().ToString("N") + ".ts");
        try
        {
            using var http = new HttpClient();
            var rec = new StreamRecorder(http);
            var outcome = await rec.RecordAsync(url + "x.ts", path, DateTimeOffset.UtcNow.AddSeconds(20), null, CancellationToken.None);
            Assert.Equal(0, outcome.Bytes);
            Assert.False(string.IsNullOrEmpty(outcome.Problem));
        }
        finally { l.Stop(); File.Delete(path); }
    }

    [Fact]
    public async Task Records_hls_segments_once_each_and_refuses_encrypted_streams()
    {
        var served = 0;
        var (l, url) = Serve(async (ctx, _) =>
        {
            var p = ctx.Request.Url!.AbsolutePath;
            byte[] body;
            if (p == "/enc.m3u8") body = System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-TARGETDURATION:2\n#EXT-X-KEY:METHOD=AES-128,URI=\"k\"\n#EXTINF:2,\ns0.ts\n");
            else if (p == "/v.m3u8") body = System.Text.Encoding.UTF8.GetBytes("#EXTM3U\n#EXT-X-TARGETDURATION:2\n#EXT-X-MEDIA-SEQUENCE:5\n#EXTINF:2,\nseg5.ts\n#EXTINF:2,\nseg6.ts\n#EXT-X-ENDLIST\n");
            else if (p.StartsWith("/seg")) { Interlocked.Increment(ref served); body = Packets(int.Parse(p[4..^3]) * 10, 10); }
            else { ctx.Response.StatusCode = 404; ctx.Response.Close(); return; }
            await ctx.Response.OutputStream.WriteAsync(body); ctx.Response.Close();
        });
        using var _ = l;
        var path = Path.Combine(Path.GetTempPath(), "tellie-rec-" + Guid.NewGuid().ToString("N") + ".ts");
        try
        {
            using var http = new HttpClient(); var rec = new StreamRecorder(http);
            var o = await rec.RecordAsync(url + "v.m3u8", path, DateTimeOffset.UtcNow.AddSeconds(20), null, CancellationToken.None);
            Assert.Null(o.Problem);
            Assert.Equal(188 * 20, new FileInfo(path).Length);
            Assert.Equal(2, served);
            var enc = await rec.RecordAsync(url + "enc.m3u8", path, DateTimeOffset.UtcNow.AddSeconds(20), null, CancellationToken.None);
            Assert.Contains("encrypted", enc.Problem);
        }
        finally { l.Stop(); File.Delete(path); }
    }
}
