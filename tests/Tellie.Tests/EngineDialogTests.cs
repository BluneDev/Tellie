using Tellie.Playback;

namespace Tellie.Tests;

/// <summary>
/// LibVLC reports a stream it cannot open through the dialog callbacks set for certificate questions. Callbacks handed over
/// wrongly ended the whole program on Linux at the first such stream, while Windows carried on.
/// </summary>
[Collection("Engine")]
public sealed class EngineDialogTests : IDisposable
{
    private readonly PlayerService _engine = new();

    public EngineDialogTests()
    {
        Environment.SetEnvironmentVariable("TELLIE_SILENT", "1");
        Assert.Null(_engine.Initialise());
    }

    public void Dispose()
    {
        _engine.Dispose();
        Thread.Sleep(300);
    }

    [Fact]
    public void Streams_that_cannot_be_opened_do_not_end_the_program()
    {
        for (var i = 0; i < 6; i++)
        {
            var failed = false;
            void Heard(PlayerState s) { if (s == PlayerState.Error) failed = true; }
            _engine.StateChanged += Heard;
            _engine.Play(new PlayRequest(new Uri(Path.Combine(Path.GetTempPath(), "tellie-not-there-" + i + ".ts")).AbsoluteUri, false));
            for (var waited = 0; waited < 8000 && !failed; waited += 25) Thread.Sleep(25);
            _engine.StateChanged -= Heard;
            Assert.True(failed, $"no error for stream {i}: {_engine.State}");
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    [Theory, InlineData(true), InlineData(false)]
    public void A_self_signed_stream_plays_only_for_a_playlist_that_allows_it(bool allows)
    {
        using var server = new SelfSignedServer(Silence(seconds: 20));
        _engine.Play(new PlayRequest(server.Url + "sound.wav", false, AllowSelfSigned: allows));
        for (var waited = 0; waited < 8000 && _engine.State is not (PlayerState.Playing or PlayerState.Error); waited += 25) Thread.Sleep(25);
        Assert.Equal(allows ? PlayerState.Playing : PlayerState.Error, _engine.State);
    }

    [Fact] // the opening animation: nothing is to be heard until it has finished
    public void A_stream_asked_for_while_the_engine_is_held_starts_when_it_is_let_go()
    {
        using var server = new SelfSignedServer(Silence(seconds: 20));
        _engine.Held = true;
        _engine.Play(new PlayRequest(server.Url + "sound.wav", false, AllowSelfSigned: true));
        Thread.Sleep(1500);
        Assert.Equal(PlayerState.Opening, _engine.State);
        _engine.Held = false;
        for (var waited = 0; waited < 8000 && _engine.State is not (PlayerState.Playing or PlayerState.Error); waited += 25) Thread.Sleep(25);
        Assert.Equal(PlayerState.Playing, _engine.State);
    }

    [Fact] // after the opening animation the sound comes up, rather than bursting in
    public void A_held_stream_is_brought_up_from_silence_once_it_is_playing()
    {
        using var server = new SelfSignedServer(Silence(seconds: 20));
        _engine.Held = true;
        Assert.Equal(0, _engine.Loudness);
        _engine.Play(new PlayRequest(server.Url + "sound.wav", false, AllowSelfSigned: true));
        _engine.Held = false;
        Assert.InRange(_engine.Loudness, 0, 0.2);
        var steps = new HashSet<double>();
        for (var waited = 0; waited < 10000 && _engine.Loudness < 1; waited += 10) { steps.Add(_engine.Loudness); Thread.Sleep(10); }
        Assert.Equal(1, _engine.Loudness);
        Assert.Equal(PlayerState.Playing, _engine.State); // it came up with the stream, not before it
        Assert.True(steps.Count(s => s is > 0 and < 1) >= 4, "the sound jumped: " + string.Join(" ", steps));
    }

    [Fact]
    public void Letting_go_with_nothing_asked_for_leaves_the_sound_at_full()
    {
        _engine.Held = true;
        _engine.Held = false;
        Assert.Equal(1, _engine.Loudness);
    }

    [Fact]
    public void A_stream_stopped_while_held_does_not_start_later()
    {
        using var server = new SelfSignedServer(Silence(seconds: 20));
        _engine.Held = true;
        _engine.Play(new PlayRequest(server.Url + "sound.wav", false, AllowSelfSigned: true));
        _engine.Stop();
        _engine.Held = false;
        Thread.Sleep(1500);
        Assert.Equal(PlayerState.Idle, _engine.State);
    }

    private static byte[] Silence(int seconds)
    {
        const int rate = 8000;
        var data = new byte[rate * 2 * seconds];
        var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data.Length); w.Write(data);
        w.Flush();
        return file.ToArray();
    }
}
