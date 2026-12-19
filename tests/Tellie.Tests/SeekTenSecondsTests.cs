using Tellie.Playback;

namespace Tellie.Tests;

/// <summary>
/// Back and forward 10 seconds, on the real engine (LibVLC) playing a generated 60-second sound file, with the sound switched off
/// and no window: a few hundred kilobytes, nothing streamed.
/// </summary>
[Collection("Engine")]
public sealed class SeekTenSecondsTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "tellie-seek-" + Guid.NewGuid().ToString("N") + ".wav");
    private readonly PlayerService _engine = new();

    public SeekTenSecondsTests()
    {
        Environment.SetEnvironmentVariable("TELLIE_SILENT", "1");
        WriteWav(_file, seconds: 60);
        Assert.Null(_engine.Initialise());
    }

    public void Dispose()
    {
        try { _engine.Stop(); } catch { }
        Thread.Sleep(300);
        try { File.Delete(_file); } catch { }
    }

    private static void WriteWav(string path, int seconds)
    {
        const int rate = 8000;
        var data = new byte[rate * 2 * seconds]; // silence, 16-bit mono
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data.Length); w.Write(data);
    }

    private static bool Until(Func<bool> done, int ms = 8000)
    {
        for (var waited = 0; waited < ms; waited += 25) { if (done()) return true; Thread.Sleep(25); }
        return done();
    }

    private void StartPlaying(long startMs = 0)
    {
        _engine.Play(new PlayRequest(new Uri(_file).AbsoluteUri, false, StartMs: startMs));
        Assert.True(Until(() => _engine.State == PlayerState.Playing && _engine.LengthMs > 50_000 && _engine.PositionMs > 0), $"did not start: {_engine.State}, {_engine.PositionMs}/{_engine.LengthMs}");
        Assert.True(_engine.CanSeek, "a file should be seekable");
    }

    /// <summary>Where the picture is, once the engine has caught up with a jump to about <paramref name="expectedMs"/>.</summary>
    private long Settled(long expectedMs)
    {
        Until(() => Math.Abs(_engine.PositionMs - expectedMs) < 3000, 4000);
        return _engine.PositionMs;
    }

    [Fact]
    public void One_press_of_forward_moves_ten_seconds_on()
    {
        StartPlaying();
        _engine.SeekBy(20_000); // get away from the start
        var from = Settled(20_000);
        _engine.SeekBy(10_000);
        var to = Settled(from + 10_000);
        Assert.InRange(to - from, 8_500, 12_500);
    }

    [Fact]
    public void One_press_of_back_moves_ten_seconds_back()
    {
        StartPlaying();
        _engine.SeekBy(30_000);
        var from = Settled(30_000);
        _engine.SeekBy(-10_000);
        var to = Settled(from - 10_000);
        Assert.InRange(from - to, 8_500, 12_500);
    }

    [Fact]
    public void Three_quick_presses_of_forward_move_thirty_seconds_not_ten()
    {
        StartPlaying();
        _engine.SeekBy(5_000);
        var from = Settled(5_000);
        for (var i = 0; i < 3; i++) { _engine.SeekBy(10_000); Thread.Sleep(30); } // a finger on the key, or the remote held
        var to = Settled(from + 30_000);
        Assert.InRange(to - from, 28_000, 33_000);
    }

    [Fact]
    public void Three_quick_presses_of_back_move_thirty_seconds_not_ten()
    {
        StartPlaying();
        _engine.SeekBy(45_000);
        var from = Settled(45_000);
        for (var i = 0; i < 3; i++) { _engine.SeekBy(-10_000); Thread.Sleep(30); }
        var to = Settled(from - 30_000);
        Assert.InRange(from - to, 28_000, 33_000);
    }

    [Fact]
    public void Back_near_the_start_stops_at_the_start_and_forward_near_the_end_goes_no_further_than_the_end()
    {
        StartPlaying();
        _engine.SeekBy(-10_000);
        Assert.InRange(Settled(0), 0, 4_000);
        _engine.SeekTo(55_000);
        Settled(55_000);
        _engine.SeekBy(10_000); // past the end: to the end (the film then finishes), never back to the start
        Thread.Sleep(150);
        Assert.True(_engine.State == PlayerState.Idle || _engine.State == PlayerState.Ended || _engine.PositionMs > 55_000,
            $"went to {_engine.PositionMs} ms in state {_engine.State}");
    }

    // ---- Over a connection: a jump takes a moment, and the engine says where it was until it has made it. ----

    private sealed class SlowServer : IDisposable
    {
        private readonly System.Net.HttpListener _listener = new();
        private readonly byte[] _body;
        public string Url { get; }

        public SlowServer(string file, int delayMs)
        {
            _body = File.ReadAllBytes(file);
            var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); probe.Start();
            var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            Url = $"http://localhost:{port}/film.wav";
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    System.Net.HttpListenerContext c;
                    try { c = await _listener.GetContextAsync(); } catch { return; }
                    _ = Task.Run(() => Answer(c, delayMs));
                }
            });
        }

        private void Answer(System.Net.HttpListenerContext c, int delayMs)
        {
            try
            {
                long from = 0;
                var range = c.Request.Headers["Range"];
                if (range is { Length: > 6 } && long.TryParse(range[6..].Split('-')[0], out var f)) from = f;
                if (from > 0) Thread.Sleep(delayMs); // a jump makes a new request, which the provider is slow to answer
                c.Response.Headers["Accept-Ranges"] = "bytes";
                c.Response.ContentType = "audio/wav";
                if (range != null)
                {
                    c.Response.StatusCode = 206;
                    c.Response.Headers["Content-Range"] = $"bytes {from}-{_body.Length - 1}/{_body.Length}";
                }
                c.Response.ContentLength64 = _body.Length - from;
                c.Response.OutputStream.Write(_body, (int)from, _body.Length - (int)from);
                c.Response.Close();
            }
            catch { /* the player went away */ }
        }

        public void Dispose() { try { _listener.Stop(); _listener.Close(); } catch { } }
    }

    [Fact]
    public void Quick_presses_of_forward_add_up_even_when_each_jump_is_slow_to_arrive()
    {
        using var server = new SlowServer(_file, delayMs: 1500);
        _engine.Play(new PlayRequest(server.Url, false));
        Assert.True(Until(() => _engine.State == PlayerState.Playing && _engine.LengthMs > 50_000 && _engine.PositionMs > 0, 15000), $"did not start: {_engine.State}");
        Assert.True(Until(() => _engine.CanSeek, 5000), "not seekable over HTTP");
        var from = _engine.PositionMs;
        for (var i = 0; i < 3; i++) { _engine.SeekBy(10_000); Thread.Sleep(200); } // three presses inside the first jump's wait
        Until(() => _engine.PositionMs > from + 20_000, 12000);
        Assert.InRange(_engine.PositionMs - from, 28_000, 36_000);
    }

    [Fact]
    public void Quick_presses_of_back_add_up_even_when_each_jump_is_slow_to_arrive()
    {
        using var server = new SlowServer(_file, delayMs: 1500);
        _engine.Play(new PlayRequest(server.Url, false, StartMs: 50_000));
        Assert.True(Until(() => _engine.State == PlayerState.Playing && _engine.LengthMs > 50_000 && _engine.PositionMs > 40_000, 20000), $"did not start: {_engine.State} {_engine.PositionMs}");
        Assert.True(Until(() => _engine.CanSeek, 5000), "not seekable over HTTP");
        var from = _engine.PositionMs;
        for (var i = 0; i < 3; i++) { _engine.SeekBy(-10_000); Thread.Sleep(200); }
        Until(() => _engine.PositionMs < from - 20_000, 12000);
        Assert.InRange(from - _engine.PositionMs, 26_000, 34_000);
    }

    [Fact]
    public void A_press_while_the_length_is_not_known_does_not_throw_the_picture_back_to_the_start()
    {
        Assert.Equal(40_000, SeekMath.Target(from: 30_000, delta: 10_000, length: 0));
        Assert.Equal(40_000, SeekMath.Target(from: 30_000, delta: 10_000, length: -1));
        Assert.Equal(0, SeekMath.Target(from: 4_000, delta: -10_000, length: 60_000));
        Assert.Equal(59_500, SeekMath.Target(from: 55_000, delta: 10_000, length: 60_000));
    }
}
