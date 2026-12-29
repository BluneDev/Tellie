using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;
using Microsoft.Extensions.Logging;
using Tellie.Core.Net;

namespace Tellie.Playback;

public sealed record PlayRequest(
    string Url,
    bool IsLive,
    string? UserAgent = null,
    long StartMs = 0,
    int NetworkCachingMs = 1500,
    bool HardwareDecoding = true,
    bool KeepLiveConnectionAlive = true,
    string? AudioLanguage = null,
    bool AllowSelfSigned = false);

public sealed record TrackInfo(int Id, string Name);

public enum PlayerState { Idle, Opening, Buffering, Playing, Paused, Ended, Error }

/// <summary>
/// Thin wrapper over LibVLC. Events come from VLC threads: the UI must marshal them itself.
/// Never call Stop/Dispose from inside one of these events (LibVLC deadlocks): use Task.Run.
/// </summary>
public sealed class PlayerService : IDisposable
{
    private static readonly object InitLock = new();
    private static bool _initialised;

    private readonly ILogger? _log;
    private LibVLC? _vlc;
    private IDisposable? _dialogs;
    private LoopbackRelay? _liveStream;
    private readonly LiveDelay _delay = new();
    private PlayRequest? _current;
    private bool _triedDirect;
    private volatile bool _switching; // stopping only to start the next stream: not news for the screen
    private int _generation;
    private static readonly TimeSpan SwitchGap = TimeSpan.FromMilliseconds(500);
    private bool _streaming;   // something was asked for and not stopped since
    private int _audioDelayMs;
    private int _messages;     // engine complaints logged for this stream
    private int? _volume;      // the level asked for
    private long _soundSince;  // when this stream's clock first moved; 0 until then

    // What the video engine complains about, in the app's log: without it a blank picture leaves no trace.
    private void OnEngineLog(object? sender, LogEventArgs e)
    {
        if (e.Level < LibVLCSharp.Shared.LogLevel.Warning || Interlocked.Increment(ref _messages) > 30) return;
        var text = System.Text.RegularExpressions.Regex.Replace(e.Message ?? "", @"\w+://\S+", "<address>"); // addresses carry logins
        _log?.LogWarning("Video engine ({Module}): {Message}", e.Module, text);
    }

    public MediaPlayer Player { get; private set; } = null!;
    /// <summary>
    /// The window to draw into, straight from the graphics card. When none is set (self test), decoded frames come
    /// back through <see cref="Frames"/> instead. Set it before the first Play.
    /// </summary>
    public IntPtr OutputWindow { get; set; }
    /// <summary>True when the head attached the player to its own video control (Avalonia VideoView): the engine then sets no window handle and keeps no frame buffer.</summary>
    public bool ExternalOutput { get; set; }
    public VideoFrameBuffer Frames { get; } = new();
    private bool _framesAttached;
    /// <summary>Forced aspect ratio ("16:9", "4:3", "stretch") or null to follow the stream.</summary>
    public string? Aspect { get; private set; }
    public event Action? AspectChanged;
    public PlayerState State { get; private set; } = PlayerState.Idle;
    public string? LastError { get; private set; }
    public bool IsLive => _current?.IsLive ?? false;
    public string? CurrentUrl => _current?.Url;

    public event Action<PlayerState>? StateChanged;
    /// <summary>
    /// True once the stream now open has really started to play (its clock is running and a video output exists): from then there is a picture.
    /// False while opening, buffering its first data, between channels and when stopped. The app keeps its own background over the video
    /// window until this is true, so nothing behind Tellie shows through while there is no picture.
    /// </summary>
    public bool HasPicture { get; private set; }
    public event Action? PictureChanged;
    public event Action<int>? BufferingPercent;
    public event Action? TracksChanged;
    public event Action<long, long>? TimeChanged; // position ms, length ms (0 for live)

    /// <summary>Send Dolby and DTS sound on undecoded (to a receiver or soundbar that decodes it). Read when the engine starts.</summary>
    public static bool AudioPassthrough { get; set; }

    public PlayerService(ILogger? log = null) { _log = log; }

    /// <summary>Loads the native library. Returns an error message instead of throwing so the app can show it.</summary>
    public string? Initialise()
    {
        try
        {
            lock (InitLock)
            {
                if (!_initialised) { VlcLibraries.Install(); LibVLCSharp.Shared.Core.Initialize(); _initialised = true; }
            }
            var options = new List<string> { "--no-video-title-show", "--no-snapshot-preview", "--quiet" };
            if (AudioPassthrough) options.Add("--spdif");
            // Another toolkit (Avalonia) owns the X connection; VLC must not open its own, which crashes the process (found on Ubuntu).
            if (!OperatingSystem.IsWindows()) options.Add("--no-xlib");
            // For automated checks. Muting instead would be remembered by Windows for the next time the app is opened.
            if (Environment.GetEnvironmentVariable("TELLIE_SILENT") == "1") options.Add("--no-audio");
            _vlc = new LibVLC(options.ToArray());
            // The name the desktop's sound mixer shows. The second part is what LibVLC calls itself to a server anyway.
            if (OperatingSystem.IsLinux()) { var v = _vlc.Version.Split(' ')[0]; _vlc.SetUserAgent("Tellie", $"VLC/{v} LibVLC/{v}"); }
            _vlc.Log += OnEngineLog;
            _dialogs = VlcDialogs.Answer(_vlc.NativeReference, () => _current?.AllowSelfSigned == true);
            Player = new MediaPlayer(_vlc) { EnableHardwareDecoding = true };
            Player.Playing += (_, _) => Heard(() => Set(PlayerState.Playing));
            Player.Paused += (_, _) => Heard(() => Set(PlayerState.Paused));
            Player.Stopped += (_, _) => Heard(() => { if (!_switching && State != PlayerState.Error) Set(PlayerState.Idle); });
            Player.EndReached += (_, _) => Heard(OnEnded);
            Player.EncounteredError += (_, _) => Heard(OnError);
            Player.Buffering += (_, e) => Heard(() => { BufferingPercent?.Invoke((int)e.Cache); if (e.Cache < 100 && State != PlayerState.Paused) Set(PlayerState.Buffering); else if (State == PlayerState.Buffering) Set(PlayerState.Playing); });
            Player.TimeChanged += (_, e) => Heard(() => { KeepVolume(); TimeChanged?.Invoke(e.Time, Player.Length); });
            Player.ESAdded += (_, _) => Heard(() => TracksChanged?.Invoke());
            Player.ESSelected += (_, _) => Heard(() => TracksChanged?.Invoke());
            return null;
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "LibVLC could not be loaded");
            return "The video engine (LibVLC) could not be loaded: " + ex.Message;
        }
    }

    /// <summary>
    /// LibVLC raises its events from inside its own code: an error that escapes there ends the whole program, so it is
    /// logged here instead. Closing the engine raises "stopped" too, and by then nobody is to be told: the screens are going.
    /// </summary>
    private void Heard(Action listener)
    {
        if (_disposed) return;
        try { listener(); }
        catch (Exception ex) { _log?.LogError(ex, "A player event handler failed"); }
    }

    private void Set(PlayerState s)
    {
        if (State == s) return;
        if (s == PlayerState.Paused) _delay.Paused();
        State = s; StateChanged?.Invoke(s);
        if (s is PlayerState.Opening or PlayerState.Idle or PlayerState.Error && HasPicture) { HasPicture = false; PictureChanged?.Invoke(); }
    }

    private void OnEnded()
    {
        // A live channel that "ends" is a dropped connection, not a finished programme: the UI decides whether to retry.
        Set(PlayerState.Ended);
    }

    private void OnError()
    {
        // If the custom live input failed, retry once straight through LibVLC before reporting an error.
        var req = _current;
        if (req is { IsLive: true } && _liveStream != null && !_triedDirect)
        {
            _triedDirect = true;
            _log?.LogWarning("Live playback through the reconnecting input failed; retrying directly");
            var gen = _generation;
            Task.Run(() => { if (gen == _generation) Start(req with { KeepLiveConnectionAlive = false }, retry: true); });
            return;
        }
        LastError = "This stream could not be played.";
        Set(PlayerState.Error);
    }


    /// <summary>The last stream asked for, whether or not the engine could start it.</summary>
    public PlayRequest? Requested { get; private set; }

    private bool _held;
    private (PlayRequest Request, int Generation)? _waiting;
    private int _fade;

    /// <summary>How long the sound takes to come up once <see cref="Held"/> goes off.</summary>
    public const int FadeInMs = 600;

    /// <summary>How much of the level the viewer chose is let through: nothing while held, then rising to all of it (1).</summary>
    public double Loudness { get; private set; } = 1;

    /// <summary>
    /// Nothing is heard while this is on (the opening animation): a stream asked for now is only opened when it goes off, and
    /// one already going is silenced until then; either way the sound then fades in. Silencing alone would not do, as each new
    /// stream starts a new sound output, so this has to be on before the stream is asked for.
    /// </summary>
    /// <summary>A short sound of the app's own, beside whatever is playing. Stops when disposed; null if it cannot be played.</summary>
    public IDisposable? Chime(Stream sound)
    {
        if (Initialise() != null || _vlc == null) return null;
        var input = new StreamMediaInput(sound);
        var media = new Media(_vlc, input);
        var player = new MediaPlayer(media);
        player.Play();
        return new Chiming(player, media, input);
    }

    private sealed class Chiming(MediaPlayer player, Media media, StreamMediaInput input) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) != 0) return;
            // Stopping waits for LibVLC's own threads, so not on the caller's.
            Task.Run(() => { player.Stop(); player.Dispose(); media.Dispose(); input.Dispose(); });
        }
    }

    public bool Held
    {
        get => _held;
        set
        {
            if (_held == value) return;
            _held = value;
            if (value)
            {
                _fade++;
                Loudness = 0;
                ApplyVolume();
                return;
            }
            var next = _waiting;
            _waiting = null;
            if (next is null && State is PlayerState.Idle or PlayerState.Ended or PlayerState.Error) { Loudness = 1; ApplyVolume(); return; }
            FadeIn();
            if (next is { } open) OpenAfter(TimeSpan.Zero, open.Request, open.Generation);
        }
    }

    /// <summary>Brings the sound up from nothing once the stream is really running.</summary>
    private async void FadeIn()
    {
        var fade = ++_fade;
        long? from = null;
        var asked = Environment.TickCount64;
        try
        {
            while (fade == _fade && !_disposed)
            {
                var now = Environment.TickCount64;
                // A stream that never gets going must not leave the next one silent.
                if (from == null && (State is PlayerState.Playing && Player is { Time: > 0 } || now - asked > 15000 || State is PlayerState.Error or PlayerState.Ended)) from = now;
                Loudness = from is { } start ? Math.Min(1, (now - start) / (double)FadeInMs) : 0;
                ApplyVolume(); // every time: a stream just opened has a new sound output, which starts at a level of its own
                if (Loudness >= 1) return;
                await Task.Delay(30);
            }
        }
        catch (Exception ex)
        {
            _log?.LogDebug(ex, "The sound could not be faded in");
            Loudness = 1;
        }
    }

    private int Level => (int)Math.Round((_volume ?? 100) * Loudness);

    private void ApplyVolume()
    {
        if (Player != null && !_disposed && Player.Volume != Level) Player.Volume = Level;
    }

    public void Play(PlayRequest request)
    {
        Requested = request;
        _triedDirect = false;
        Start(request, retry: false);
    }

    /// <summary>Whether this request is fed to LibVLC through <see cref="ReconnectingStream"/> instead of letting LibVLC open the address.</summary>
    public static bool UsesReconnectingInput(PlayRequest req) =>
        req.IsLive && req.KeepLiveConnectionAlive && !IsManifest(req.Url) && Uri.TryCreate(req.Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    /// <summary>HLS, DASH and Smooth Streaming addresses list further files relative to themselves, so LibVLC has to open them itself.</summary>
    private static bool IsManifest(string url)
    {
        var u = url.Split('?')[0];
        return u.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) || u.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase)
            || u.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase) || u.EndsWith(".ism/Manifest", StringComparison.OrdinalIgnoreCase);
    }

    private void Start(PlayRequest req, bool retry)
    {
        if (_vlc == null) return;
        var generation = ++_generation;
        _current = req;
        LastError = null;
        Set(PlayerState.Opening);
        ReleaseLiveStream();
        // LibVLC keeps the last stream's video output for the next one, and with hardware decoding into our buffer the
        // reused output draws solid green. Stopping first gives every stream a new one.
        _switching = true;
        try { Player.Stop(); }
        finally { _switching = false; }

        var wait = _streaming ? SwitchGap : TimeSpan.Zero;
        _streaming = true;
        OpenAfter(wait, req, generation);
    }

    /// <summary>
    /// Opens the new stream once the old one has had a moment to let go: of the picture, and of its connection at a
    /// provider that allows only one. Flicking quickly through channels only ever opens the one you stop on.
    /// </summary>
    private async void OpenAfter(TimeSpan wait, PlayRequest req, int generation)
    {
        try
        {
            if (wait > TimeSpan.Zero) await Task.Delay(wait); // carries on where it was called from
            if (generation != _generation) return;
            if (_held) _waiting = (req, generation);
            else Open(req);
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "The stream could not be opened");
            LastError = "This stream could not be played.";
            Set(PlayerState.Error);
        }
    }

    private void Open(PlayRequest req)
    {
        if (_vlc == null) return;
        _messages = 0;
        Media media;
        if (UsesReconnectingInput(req))
        {
            var uri = new Uri(req.Url);
            _liveStream = new LoopbackRelay(new ReconnectingStream(ct => OpenHttpAsync(uri, req.UserAgent, req.AllowSelfSigned, ct), log: _log));
            media = new Media(_vlc, _liveStream.Url);
        }
        else
        {
            media = new Media(_vlc, new Uri(req.Url));
            if (!string.IsNullOrWhiteSpace(req.UserAgent)) media.AddOption(":http-user-agent=" + req.UserAgent);
        }
        Show(media, req);
    }

    private void Show(Media media, PlayRequest req)
    {
        media.AddOption($":network-caching={Math.Clamp(req.NetworkCachingMs, 300, 30000)}");
        media.AddOption(":http-reconnect");
        if (!string.IsNullOrEmpty(req.AudioLanguage)) media.AddOption(":audio-language=" + req.AudioLanguage);
        if (!req.IsLive && req.StartMs > 1000) media.AddOption($":start-time={req.StartMs / 1000.0:0.###}".Replace(',', '.'));
        Player.EnableHardwareDecoding = req.HardwareDecoding;
        if (OutputWindow != IntPtr.Zero)
        {
            Player.Hwnd = OutputWindow;
            Player.EnableMouseInput = false; // the app's own window on top handles these
            Player.EnableKeyInput = false;
        }
        else if (ExternalOutput) { Player.EnableMouseInput = false; Player.EnableKeyInput = false; }
        else if (!_framesAttached) { Frames.Attach(Player); _framesAttached = true; }
        var old = Player.Media;
        Player.Media = media;
        old?.Dispose();
        _soundSince = 0;
        Player.Play();
        if (_audioDelayMs != 0) Player.SetAudioDelay(_audioDelayMs * 1000L);
    }

    // No draining: leaving a channel must close its connection at once, not after reading more of it.
    private static readonly HttpClient LiveHttp = new(LiveHandler()) { Timeout = Timeout.InfiniteTimeSpan };
    // For a playlist that allows it: a stream often moves to another server by address, so this one accepts whatever it lands on.
    private static readonly HttpClient LiveHttpAnyCertificate = new(AnyCertificate(LiveHandler())) { Timeout = Timeout.InfiniteTimeSpan };

    private static SocketsHttpHandler LiveHandler() => new() { PooledConnectionLifetime = TimeSpan.FromMinutes(2), AutomaticDecompression = System.Net.DecompressionMethods.None, MaxResponseDrainSize = 0 };

    private static SocketsHttpHandler AnyCertificate(SocketsHttpHandler handler)
    {
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) => certificate != null;
        return handler;
    }

    private static async Task<Stream> OpenHttpAsync(Uri uri, string? userAgent, bool allowSelfSigned, CancellationToken ct)
    {
        var (resp, _) = await Redirects.SendAsync(allowSelfSigned ? LiveHttpAnyCertificate : LiveHttp, uri, address =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, address);
            req.Headers.TryAddWithoutValidation("User-Agent", string.IsNullOrWhiteSpace(userAgent) ? "VLC/3.0.20 LibVLC/3.0.20" : userAgent);
            return req;
        }, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
    }

    private void ReleaseLiveStream() { var s = _liveStream; _liveStream = null; _delay.Reset(); s?.Dispose(); }

    public void Stop()
    {
        _generation++;
        _current = null;
        _streaming = false;
        if (_vlc != null) Task.Run(() => { try { Player.Stop(); } catch (Exception ex) { _log?.LogDebug(ex, "Stop failed"); } ReleaseLiveStream(); });
        Set(PlayerState.Idle);
    }

    public void Pause() { if (Player.IsPlaying) Player.SetPause(true); }
    public void Resume() { if (!Player.IsPlaying) Player.SetPause(false); }
    /// <summary>The stream in hand can be paused (a live one that cannot has nothing kept to resume from).</summary>
    public bool CanPause => _vlc != null && Player.CanPause;
    public void TogglePause() { if (Player.CanPause || State == PlayerState.Paused) Player.Pause(); }
    /// <summary>A live channel that can be paused and wound back, because what has been received is kept.</summary>
    public bool CanRewind => _liveStream != null && _vlc != null && _current != null;

    public bool IsBehindLive => CanRewind && _delay.Behind;

    /// <summary>Winds live TV back or forward. Returns how far behind live it now is, or null if it cannot be.</summary>
    public TimeSpan? Rewind(TimeSpan by)
    {
        if (!CanRewind) return null;
        var req = _current!;
        var caching = Math.Clamp(req.NetworkCachingMs, 300, 30000);
        _switching = true;
        try { Player.Stop(); } // as when changing channel: the old picture output cannot be reused
        finally { _switching = false; }
        var behind = _liveStream!.Jump(by, TimeSpan.FromMilliseconds(caching));
        _delay.Moved(behind);
        Set(PlayerState.Opening);
        var media = new Media(_vlc!, _liveStream.Url); // the same connection to the provider, read from another place
        Show(media, req);
        return behind;
    }

    public bool CanSeek => !IsLive && Player.IsSeekable;
    public void SeekTo(long ms) { if (CanSeek) Player.Time = Math.Max(0, ms); }
    public void SeekBy(long deltaMs) { if (CanSeek) Player.Time = SeekMath.Target(Player.Time, deltaMs, Player.Length); }
    public long PositionMs => Player?.Time ?? 0;
    public long LengthMs => Player?.Length ?? 0;

    public int Volume { get => Player.Volume; set { _volume = Math.Clamp(value, 0, 150); Player.Volume = Level; } }

    /// <summary>
    /// Every stream, and every rewind, opens a new sound output. It ignores a level set before it existed and starts at
    /// no more than 100%, so the level is set again over the stream's first seconds.
    /// </summary>
    private void KeepVolume()
    {
        if (_volume == null) return;
        var now = Environment.TickCount64;
        if (_soundSince == 0) _soundSince = now;
        if (now - _soundSince > 3000) return;
        // Not from inside the engine's own event.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { if (_volume != null) ApplyVolume(); }
            catch (Exception ex) { _log?.LogDebug(ex, "The volume could not be set"); }
        });
    }
    public bool Muted { get => Player.Mute; set => Player.Mute = value; }

    public IReadOnlyList<TrackInfo> AudioTracks => Convert(Player.AudioTrackDescription);
    public IReadOnlyList<TrackInfo> SubtitleTracks => Convert(Player.SpuDescription);
    public int CurrentAudioTrack => Player.AudioTrack;
    public int CurrentSubtitleTrack => Player.Spu;
    public void SetAudioTrack(int id) => Player.SetAudioTrack(id);
    public void SetSubtitleTrack(int id) => Player.SetSpu(id); // -1 turns subtitles off

    private static List<TrackInfo> Convert(TrackDescription[]? d) => d == null ? new() : d.Select(t => new TrackInfo(t.Id, t.Name ?? ("Track " + t.Id))).ToList();

    public bool AddSubtitleFile(string path) => Player.AddSlave(MediaSlaveType.Subtitle, new Uri(path).AbsoluteUri, true);

    /// <summary>Aspect ratio: null or "" = as the stream says, else "16:9", "4:3" or "stretch".</summary>
    public void SetAspect(string? ratio) { Aspect = string.IsNullOrEmpty(ratio) ? null : ratio; AspectChanged?.Invoke(); }

    /// <summary>The shape the engine draws into <see cref="OutputWindow"/>: "w:h", or null for the stream's own.</summary>
    public void SetDrawnAspect(string? ratio) => Player.AspectRatio = ratio;

    public bool Snapshot(string path) => Player.TakeSnapshot(0, path, 0, 0);

    private long _pictureCheckedAt;

    /// <summary>
    /// Sets <see cref="HasPicture"/> once LibVLC says it has displayed a picture of this stream (its own count of pictures shown),
    /// which is later than "playing": a stream plays for a moment before its first frame reaches the screen. Cheap; at most every 80 ms.
    /// </summary>
    public void CheckPicture()
    {
        if (HasPicture || _vlc == null || Player.VoutCount <= 0 || State is not (PlayerState.Playing or PlayerState.Buffering or PlayerState.Paused)) return;
        var now = Environment.TickCount64;
        if (now - _pictureCheckedAt < 80) return;
        _pictureCheckedAt = now;
        if (PictureCounts().Shown > 0) { HasPicture = true; PictureChanged?.Invoke(); }
    }

    /// <summary>Pictures shown and dropped since this stream started.</summary>
    public (int Shown, int Lost) PictureCounts()
    {
        try
        {
            using var media = Player?.Media;
            if (media == null) return (0, 0);
            var s = media.Statistics;
            return (s.DisplayedPictures, s.LostPictures);
        }
        catch (Exception ex) { _log?.LogDebug(ex, "Statistics not available"); return (0, 0); }
    }

    /// <summary>Frames put on screen since this stream started; 0 when not known.</summary>
    public int ShownFrames()
    {
        try
        {
            using var media = Player?.Media;
            return media?.Statistics.DisplayedPictures ?? 0;
        }
        catch (Exception ex) { _log?.LogDebug(ex, "Statistics not available"); return 0; }
    }

    /// <summary>What is playing, for the player's Stats panel. The bitrate is what is being read, so it is there even when the stream states none.</summary>
    public IReadOnlyList<string> Stats()
    {
        var lines = new List<string>();
        try
        {
            using var media = Player?.Media;
            if (media == null) return lines;
            foreach (var t in media.Tracks)
            {
                var codec = media.CodecDescription(t.TrackType, t.Codec);
                if (t.TrackType == TrackType.Video && t.Data.Video is { Width: > 0 } v)
                    lines.Add($"Video {v.Width}x{v.Height} {codec}" + (v.FrameRateNum > 0 && v.FrameRateDen > 0 ? $" {(double)v.FrameRateNum / v.FrameRateDen:0.##} fps" : ""));
                else if (t.TrackType == TrackType.Audio)
                    lines.Add($"Audio {codec} {t.Data.Audio.Channels} ch {t.Data.Audio.Rate} Hz");
                if (t.Bitrate > 0) lines.Add($"{(t.TrackType == TrackType.Video ? "Video" : "Audio")} bitrate {t.Bitrate / 1_000_000.0:0.0} Mbit/s");
            }
            var s = media.Statistics;
            // VLC counts the input rate in thousands of bytes a second.
            lines.Add($"Measured bitrate {s.InputBitrate * 8:0.0} Mbit/s");
            lines.Add($"Frames shown {s.DisplayedPictures}, dropped {s.LostPictures}");
        }
        catch (Exception ex) { _log?.LogDebug(ex, "Statistics not available"); }
        return lines;
    }

    /// <summary>Width over height of the playing picture, allowing for non-square pixels. Null until known.</summary>
    public double? SourceAspect()
    {
        try
        {
            using var media = Player?.Media;
            if (media == null) return null;
            foreach (var t in media.Tracks)
            {
                if (t.TrackType != TrackType.Video) continue;
                var v = t.Data.Video;
                if (v.Width == 0 || v.Height == 0) continue;
                var sar = v.SarNum > 0 && v.SarDen > 0 ? (double)v.SarNum / v.SarDen : 1;
                return v.Width * sar / v.Height;
            }
        }
        catch (Exception ex) { _log?.LogDebug(ex, "Track information not available"); }
        return null;
    }

    /// <summary>Audio delay in milliseconds (positive delays the sound).</summary>
    public void SetAudioDelayMs(int ms) { _audioDelayMs = ms; Player.SetAudioDelay(ms * 1000L); }
    public void SetSubtitleDelayMs(int ms) => Player.SetSpuDelay(ms * 1000L);
    public void SetRate(float rate) => Player.SetRate(Math.Clamp(rate, 0.25f, 4f));

    private volatile bool _disposed;

    public void Dispose()
    {
        // Idempotent: both the DI container and the playback service dispose this, and native LibVLC crashes if stopped twice.
        if (_disposed) return;
        _disposed = true;
        _generation++;
        var player = Player; var vlc = _vlc;
        Player = null!; _vlc = null;
        ReleaseLiveStream();
        if (player != null)
        {
            try { if (player.Media != null) player.Stop(); } catch { }
            try { player.Media?.Dispose(); player.Dispose(); } catch { }
        }
        try { vlc?.Dispose(); } catch { }
        _dialogs?.Dispose(); // after the engine, which holds its address
        Frames.Dispose();
    }
}
