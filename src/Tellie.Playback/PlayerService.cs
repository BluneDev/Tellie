using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;
using Microsoft.Extensions.Logging;

namespace Tellie.Playback;

public sealed record PlayRequest(
    string Url,
    bool IsLive,
    string? UserAgent = null,
    long StartMs = 0,
    int NetworkCachingMs = 1500,
    bool HardwareDecoding = true,
    bool KeepLiveConnectionAlive = true);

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
    private ReconnectingStream? _liveStream;
    private PlayRequest? _current;
    private bool _triedDirect;
    private int _generation;

    public MediaPlayer Player { get; private set; } = null!;
    /// <summary>Decoded video frames; the UI draws these.</summary>
    public VideoFrameBuffer Frames { get; } = new();
    /// <summary>Forced aspect ratio ("16:9", "4:3", "stretch") or null to follow the stream.</summary>
    public string? Aspect { get; private set; }
    public event Action? AspectChanged;
    public PlayerState State { get; private set; } = PlayerState.Idle;
    public string? LastError { get; private set; }
    public bool IsLive => _current?.IsLive ?? false;
    public string? CurrentUrl => _current?.Url;

    public event Action<PlayerState>? StateChanged;
    public event Action<int>? BufferingPercent;
    public event Action? TracksChanged;
    public event Action<long, long>? TimeChanged; // position ms, length ms (0 for live)

    public PlayerService(ILogger? log = null) { _log = log; }

    /// <summary>Loads the native library. Returns an error message instead of throwing so the app can show it.</summary>
    public string? Initialise()
    {
        try
        {
            lock (InitLock)
            {
                if (!_initialised) { LibVLCSharp.Shared.Core.Initialize(); _initialised = true; }
            }
            _vlc = new LibVLC("--no-video-title-show", "--no-snapshot-preview", "--quiet");
            Player = new MediaPlayer(_vlc) { EnableHardwareDecoding = true };
            Frames.Attach(Player);
            Player.Playing += (_, _) => Set(PlayerState.Playing);
            Player.Paused += (_, _) => Set(PlayerState.Paused);
            Player.Stopped += (_, _) => { if (State != PlayerState.Error) Set(PlayerState.Idle); };
            Player.EndReached += (_, _) => OnEnded();
            Player.EncounteredError += (_, _) => OnError();
            Player.Buffering += (_, e) => { BufferingPercent?.Invoke((int)e.Cache); if (e.Cache < 100 && State != PlayerState.Paused) Set(PlayerState.Buffering); else if (State == PlayerState.Buffering) Set(PlayerState.Playing); };
            Player.TimeChanged += (_, e) => TimeChanged?.Invoke(e.Time, Player.Length);
            Player.ESAdded += (_, _) => TracksChanged?.Invoke();
            Player.ESSelected += (_, _) => TracksChanged?.Invoke();
            return null;
        }
        catch (Exception ex)
        {
            _log?.LogError(ex, "LibVLC could not be loaded");
            return "The video engine (LibVLC) could not be loaded: " + ex.Message;
        }
    }

    private void Set(PlayerState s)
    {
        if (State == s) return;
        State = s; StateChanged?.Invoke(s);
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

    public void Play(PlayRequest request)
    {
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
        _generation++;
        _current = req;
        LastError = null;
        Set(PlayerState.Opening);
        ReleaseLiveStream();

        Media media;
        if (UsesReconnectingInput(req))
        {
            var uri = new Uri(req.Url);
            _liveStream = new ReconnectingStream(ct => OpenHttpAsync(uri, req.UserAgent, ct), log: _log);
            media = new Media(_vlc, new StreamMediaInput(_liveStream));
        }
        else
        {
            media = new Media(_vlc, new Uri(req.Url));
            if (!string.IsNullOrWhiteSpace(req.UserAgent)) media.AddOption(":http-user-agent=" + req.UserAgent);
        }
        media.AddOption($":network-caching={Math.Clamp(req.NetworkCachingMs, 300, 30000)}");
        media.AddOption(":http-reconnect");
        if (!req.IsLive && req.StartMs > 1000) media.AddOption($":start-time={req.StartMs / 1000.0:0.###}".Replace(',', '.'));
        Player.EnableHardwareDecoding = req.HardwareDecoding;
        var old = Player.Media;
        Player.Media = media;
        old?.Dispose();
        Player.Play();
    }

    private static readonly HttpClient LiveHttp = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2), AutomaticDecompression = System.Net.DecompressionMethods.None }) { Timeout = Timeout.InfiniteTimeSpan };

    private static async Task<Stream> OpenHttpAsync(Uri uri, string? userAgent, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        req.Headers.TryAddWithoutValidation("User-Agent", string.IsNullOrWhiteSpace(userAgent) ? "VLC/3.0.20 LibVLC/3.0.20" : userAgent);
        var resp = await LiveHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
    }

    private void ReleaseLiveStream() { var s = _liveStream; _liveStream = null; s?.Dispose(); }

    public void Stop()
    {
        _generation++;
        _current = null;
        if (_vlc != null) Task.Run(() => { try { Player.Stop(); } catch (Exception ex) { _log?.LogDebug(ex, "Stop failed"); } ReleaseLiveStream(); });
        Set(PlayerState.Idle);
    }

    public void Pause() { if (Player.IsPlaying) Player.SetPause(true); }
    public void Resume() { if (!Player.IsPlaying) Player.SetPause(false); }
    public void TogglePause() { if (Player.CanPause || State == PlayerState.Paused) Player.Pause(); }
    public bool CanSeek => !IsLive && Player.IsSeekable;
    public void SeekTo(long ms) { if (CanSeek) Player.Time = Math.Max(0, ms); }
    public void SeekBy(long deltaMs) { if (CanSeek) Player.Time = Math.Clamp(Player.Time + deltaMs, 0, Math.Max(0, Player.Length - 500)); }
    public long PositionMs => Player?.Time ?? 0;
    public long LengthMs => Player?.Length ?? 0;

    public int Volume { get => Player.Volume; set => Player.Volume = Math.Clamp(value, 0, 200); }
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
    public void SetAudioDelayMs(int ms) => Player.SetAudioDelay(ms * 1000L);
    public void SetSubtitleDelayMs(int ms) => Player.SetSpuDelay(ms * 1000L);
    public void SetRate(float rate) => Player.SetRate(Math.Clamp(rate, 0.25f, 4f));

    private bool _disposed;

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
        Frames.Dispose();
    }
}
