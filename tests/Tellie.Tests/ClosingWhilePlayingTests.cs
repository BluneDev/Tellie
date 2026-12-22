using Tellie.Playback;

namespace Tellie.Tests;

/// <summary>
/// LibVLC raises its events from inside its own code. An error that escapes a handler there cannot be caught further up and
/// ends the whole process (a Steam Deck, closing Tellie while something played). Real engine, silent generated sound.
/// </summary>
[Collection("Engine")]
public sealed class ClosingWhilePlayingTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "tellie-close-" + Guid.NewGuid().ToString("N") + ".wav");
    private readonly PlayerService _engine = new();

    public ClosingWhilePlayingTests()
    {
        Environment.SetEnvironmentVariable("TELLIE_SILENT", "1");
        using (var w = new BinaryWriter(File.Create(_file)))
        {
            const int rate = 8000;
            var data = new byte[rate * 2 * 30]; // 30 seconds of silence, 16-bit mono
            w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVEfmt "u8);
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(data.Length); w.Write(data);
        }
        Assert.Null(_engine.Initialise());
    }

    public void Dispose()
    {
        _engine.Dispose();
        Thread.Sleep(300);
        try { File.Delete(_file); } catch (IOException) { }
    }

    private static bool Until(Func<bool> done, int ms = 8000)
    {
        for (var waited = 0; waited < ms; waited += 25) { if (done()) return true; Thread.Sleep(25); }
        return done();
    }

    private void StartPlaying()
    {
        _engine.Play(new PlayRequest(new Uri(_file).AbsoluteUri, false));
        Assert.True(Until(() => _engine.State == PlayerState.Playing && _engine.PositionMs > 0), $"did not start: {_engine.State}");
    }

    [Fact]
    public void Closing_the_engine_while_it_plays_tells_nobody()
    {
        StartPlaying();
        var told = new List<string>();
        _engine.StateChanged += s => told.Add("state " + s);
        _engine.PictureChanged += () => told.Add("picture");
        _engine.TracksChanged += () => told.Add("tracks");
        _engine.TimeChanged += (_, _) => { if (_engine.Player == null) told.Add("time, after closing"); };

        _engine.Dispose();

        Assert.DoesNotContain(told, t => t.StartsWith("state Idle") || t.EndsWith("after closing"));
    }

    [Fact]
    public void A_listener_that_fails_does_not_take_the_program_down()
    {
        var calls = 0;
        _engine.StateChanged += s => { if (s != PlayerState.Opening) { Interlocked.Increment(ref calls); throw new InvalidOperationException("a screen that went wrong"); } };
        _engine.TimeChanged += (_, _) => throw new InvalidOperationException("a screen that went wrong");

        StartPlaying();

        Assert.True(calls > 0);
    }
}
