using CommunityToolkit.Mvvm.ComponentModel;
using Tellie.App.Infrastructure;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Tellie.Core.Settings;
using Tellie.Core.Xtream;
using Tellie.Data;
using Tellie.Data.Services;
using Tellie.Playback;
using Microsoft.Extensions.Logging;

namespace Tellie.App.Services;

public enum PlaybackKind { None, Live, CatchUp, Movie, Episode, Recording }

public sealed record NowPlaying(
    PlaybackKind Kind, string Title, string? Subtitle = null, string? Logo = null,
    Channel? Channel = null, Programme? Programme = null,
    long ProviderId = 0, long ItemId = 0, string Episode = "", Series? Series = null, IReadOnlyList<Episode>? Episodes = null)
{
    public bool IsLive => Kind == PlaybackKind.Live;
}

/// <summary>
/// Decides what plays and how: parental checks, connection limits, login tokens, catch-up, resume points and
/// merged-channel fallbacks. The UI talks to this, never to LibVLC directly.
/// </summary>
public sealed class PlaybackService : ObservableObject, IDisposable
{
    private readonly ProviderCache _providers;
    private readonly ChannelIndex _channels;
    private readonly CatalogueRepository _cat;
    private readonly UserDataRepository _user;
    private readonly ParentalService _parental;
    private readonly RecordingService _recordings;
    private readonly SettingsStore _settings;
    private readonly StatusService _status;
    private readonly StreamLinks _links;
    private readonly ILogger<PlaybackService>? _log;

    private List<Channel> _alternates = new();
    private int _altIndex;
    private int _retries;
    private long _lastSaved;
    private long _seenAt, _seenLength;    // where the film or episode on now had got to
    private int _epoch;

    public PlayerService Engine { get; }
    public NowPlaying? Current { get; private set; }
    public string? EngineError { get; private set; }
    /// <summary>The channels the user is browsing, so up/down zaps through them.</summary>
    public IReadOnlyList<Channel> ZapList { get; set; } = Array.Empty<Channel>();

    public event Action<NowPlaying?>? NowPlayingChanged;
    public event Action<PlayerState>? StateChanged;
    public event Action<long, long>? Time;
    public event Action? TracksChanged;

    public PlaybackService(PlayerService engine, ProviderCache providers, ChannelIndex channels, CatalogueRepository cat, UserDataRepository user,
        ParentalService parental, RecordingService recordings, SettingsStore settings, StatusService status, StreamLinks links, ILogger<PlaybackService>? log = null)
    {
        Engine = engine; _providers = providers; _channels = channels; _cat = cat; _user = user; _parental = parental;
        _recordings = recordings; _settings = settings; _status = status; _links = links; _log = log;
        EngineError = engine.Initialise();
        if (EngineError == null)
        {
            engine.Volume = settings.Current.Volume;
            engine.StateChanged += s => Ui.Post(() => OnState(s));
            engine.TimeChanged += (p, l) => Ui.Post(() => OnTime(p, l));
            engine.TracksChanged += () => Ui.Post(() => { TracksChanged?.Invoke(); });
        }
    }

    public bool Available => EngineError == null;
    public PlayerState State => Engine.State;

    private void SetCurrent(NowPlaying? np)
    {
        SaveProgress(); // of what is being left
        _seenAt = _seenLength = 0;
        _tracksApplied = false; Current = np; NowPlayingChanged?.Invoke(np); OnPropertyChanged(nameof(Current));
    }

    // ---- Live ---------------------------------------------------------------------------------------------

    public async Task<bool> PlayChannelAsync(Channel ch)
    {
        if (!Available) { _status.Error(EngineError!); return false; }
        if (ch.IsDrm) { _status.Error($"\"{ch.DisplayName}\" is copy-protected (DRM). This player cannot play it."); return false; }
        if (await _parental.NeedsPinAsync(ch) && !_parental.RequestUnlock($"\"{ch.DisplayName}\" is locked.")) return false;

        _alternates = new() { ch };
        if (ch.MergeHead) _alternates.AddRange(await _cat.GetMergeSourcesAsync(ch.Id));
        _altIndex = 0; _retries = 0;
        return await StartLiveAsync(_alternates[0], ch);
    }

    private async Task<bool> StartLiveAsync(Channel source, Channel shown)
    {
        var provider = await _providers.GetAsync(source.ProviderId);
        if (provider == null) { _status.Error("That channel's playlist is gone."); return false; }
        if (!ConnectionOk(provider, shown.Id)) return false;
        var epoch = ++_epoch;
        if (await TargetAsync(source.StreamUrl, provider, shown.DisplayName) is not { } target) return false;
        if (epoch != _epoch) return false; // another channel was chosen while a portal was answering
        var s = _settings.Current;
        SetCurrent(new NowPlaying(PlaybackKind.Live, shown.DisplayName, null, ChannelLogos.For(shown), shown, null, shown.ProviderId, shown.Id));
        Engine.Play(new PlayRequest(target.Url, true, target.UserAgent, 0, NetworkCaching(s), s.HardwareDecoding));
        ApplyViewSettings();
        _ = _user.MarkWatchedAsync(shown);
        if (s.LastChannelOnStart) _settings.Update(x => x.LastLiveChannelId = shown.Id);
        return epoch == _epoch;
    }

    private bool ConnectionOk(Provider p, long channelId)
    {
        if (p.MaxConnections is > 0 and var max && !_recordings.IsRecordingChannel(channelId) && RecordingPlanner.ExceedsConnections(max, _recordings.ActiveFor(p.Id)))
        {
            // A recording is using the allowed connection(s): playing would make the provider cut one off.
            return Dialogs.Confirm("Connection limit", $"\"{p.Name}\" allows {max} connection(s) and {(_recordings.ActiveFor(p.Id) == 1 ? "a recording is" : "recordings are")} using them. Watching now may stop the recording. Watch anyway?", "Watch anyway");
        }
        return true;
    }

    /// <summary>The address to open for a saved link (a Stalker portal is asked each time); null, with the reason shown, when it cannot be had.</summary>
    private async Task<PlayTarget?> TargetAsync(string stored, Provider provider, string name)
    {
        try { return await _links.ResolveAsync(stored, provider); }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        { _status.Error($"\"{name}\": {ex.Message}"); return null; }
    }

    private static int NetworkCaching(AppSettings s) => s.BufferSeconds > 0 ? s.BufferSeconds * 1000 : 1500;

    public async Task<bool> ZapAsync(int direction)
    {
        var list = ZapList;
        if (list.Count == 0 || Current?.Channel is not Channel cur) return false;
        var i = list.ToList().FindIndex(c => c.Id == cur.Id);
        for (var step = 1; step <= list.Count; step++)
        {
            var next = list[((i < 0 ? (direction > 0 ? -1 : 0) : i) + direction * step % list.Count + list.Count) % list.Count];
            if (next.IsDrm) continue;
            return await PlayChannelAsync(next);
        }
        return false;
    }

    public async Task<bool> PlayNumberAsync(int number)
    {
        var ch = await _channels.ByNumberAsync(number);
        if (ch == null) { _status.Error($"No channel {number}."); return false; }
        return await PlayChannelAsync(ch);
    }

    /// <summary>Plays a guide programme: live if it is on now, otherwise from the archive when the channel has one.</summary>
    public async Task<bool> PlayProgrammeAsync(Channel ch, Programme p)
    {
        var now = DateTimeOffset.UtcNow;
        if (p.IsOn(now) || p.StartTime > now) return await PlayChannelAsync(ch);
        if (!_settings.Current.CatchUpOn || !ch.HasCatchUp) { _status.Error($"\"{ch.DisplayName}\" has no catch-up for this programme."); return false; }
        if (ch.ArchiveDays is int days && p.StartTime < now.AddDays(-days)) { _status.Error($"That programme is older than the {days}-day archive."); return false; }
        if (_parental.NeedsPin(p) && !_parental.RequestUnlock($"\"{p.Title}\" is rated for older viewers.")) return false;
        var provider = await _providers.GetAsync(ch.ProviderId);
        if (provider == null) return false;
        var template = CatchUp.Build(provider, ch, p.StartTime, p.StopTime, now);
        if (template == null) { _status.Error("Catch-up is not set up for this channel."); return false; }
        if (!ConnectionOk(provider, ch.Id)) return false;
        var s = _settings.Current;
        var epoch = ++_epoch;
        _alternates = new();
        SetCurrent(new NowPlaying(PlaybackKind.CatchUp, p.Title, $"{ch.DisplayName} · {p.StartTime.LocalDateTime:ddd d MMM HH:mm}", ChannelLogos.For(ch), ch, p, ch.ProviderId, ch.Id));
        Engine.Play(new PlayRequest(UrlTokens.Resolve(template, provider), false, provider.UserAgent, 0, NetworkCaching(s), s.HardwareDecoding));
        ApplyViewSettings();
        return epoch == _epoch;
    }

    /// <summary>The address of a catch-up programme with login tokens, for recording it.</summary>
    public async Task<string?> CatchUpTemplateAsync(Channel ch, Programme p)
    {
        var provider = await _providers.GetAsync(ch.ProviderId);
        return provider == null ? null : CatchUp.Build(provider, ch, p.StartTime, p.StopTime, DateTimeOffset.UtcNow);
    }

    // ---- Movies and series ----------------------------------------------------------------------------------

    public async Task<bool> PlayMovieAsync(Movie m, bool resume = true)
    {
        if (!Available) { _status.Error(EngineError!); return false; }
        if (string.IsNullOrEmpty(m.StreamUrl)) { _status.Error("This movie has no stream address."); return false; }
        var provider = await _providers.GetAsync(m.ProviderId);
        if (provider == null) return false;
        var prog = resume ? await _user.GetProgressAsync(m.ProviderId, Kind.Movie, m.Id) : null;
        var start = prog is { Completed: false, PositionMs: > 10_000 } ? prog.PositionMs : 0;
        var s = _settings.Current;
        var epoch = ++_epoch; _alternates = new();
        if (await TargetAsync(m.StreamUrl, provider, m.Name) is not { } target) return false;
        if (epoch != _epoch) return false;
        SetCurrent(new NowPlaying(PlaybackKind.Movie, m.Name, m.Year?.ToString(), m.Poster, null, null, m.ProviderId, m.Id));
        Engine.Play(new PlayRequest(target.Url, false, target.UserAgent, start, NetworkCaching(s), s.HardwareDecoding));
        ApplyViewSettings();
        if (start > 0) _status.Info($"Resuming at {TimeSpan.FromMilliseconds(start):h\\:mm\\:ss}");
        return true;
    }

    public async Task<bool> PlayEpisodeAsync(Series series, IReadOnlyList<Episode> all, Episode ep, bool resume = true)
    {
        if (!Available) { _status.Error(EngineError!); return false; }
        var provider = await _providers.GetAsync(series.ProviderId);
        if (provider == null) return false;
        var prog = resume ? await _user.GetProgressAsync(series.ProviderId, Kind.Series, series.Id, ep.RemoteId) : null;
        var start = prog is { Completed: false, PositionMs: > 10_000 } ? prog.PositionMs : 0;
        var s = _settings.Current;
        var epoch = ++_epoch; _alternates = new();
        if (await TargetAsync(ep.StreamUrl, provider, series.Name) is not { } target) return false;
        if (epoch != _epoch) return false;
        var label = $"S{ep.Season:00}E{ep.Number:00}";
        SetCurrent(new NowPlaying(PlaybackKind.Episode, string.IsNullOrWhiteSpace(ep.Title) ? $"{series.Name} {label}" : ep.Title, $"{series.Name} · {label}",
            series.Poster, null, null, series.ProviderId, series.Id, ep.RemoteId, series, all));
        Engine.Play(new PlayRequest(target.Url, false, target.UserAgent, start, NetworkCaching(s), s.HardwareDecoding));
        ApplyViewSettings();
        if (start > 0) _status.Info($"Resuming at {TimeSpan.FromMilliseconds(start):h\\:mm\\:ss}");
        return true;
    }

    public void PlayFile(string path, string title)
    {
        if (!Available) { _status.Error(EngineError!); return; }
        ++_epoch; _alternates = new();
        SetCurrent(new NowPlaying(PlaybackKind.Recording, title));
        var s = _settings.Current;
        Engine.Play(new PlayRequest(new Uri(path).AbsoluteUri, false, null, 0, 1000, s.HardwareDecoding));
        ApplyViewSettings();
    }

    // ---- State ----------------------------------------------------------------------------------------------

    private void ApplyViewSettings()
    {
        var s = _settings.Current;
        Engine.Volume = s.Volume;
        SetAspect(s.VideoAspect);
        Engine.SetAudioDelayMs(s.AudioDelayMs);
    }

    public void SetAspect(VideoAspect a) => Engine.SetAspect(a switch { VideoAspect.Wide16x9 => "16:9", VideoAspect.Standard4x3 => "4:3", VideoAspect.Fill => "stretch", _ => null });

    private void OnState(PlayerState s)
    {
        StateChanged?.Invoke(s);
        var np = Current;
        if (np == null) return;
        if (s == PlayerState.Playing) { _retries = 0; ApplyTracksPreference(); }
        if (np.Kind == PlaybackKind.Live && s is PlayerState.Ended or PlayerState.Error) _ = RecoverLiveAsync(np, _epoch);
        else if (s == PlayerState.Ended && np.Kind is PlaybackKind.Movie or PlaybackKind.Episode) _ = FinishedAsync(np);
        else if (s is PlayerState.Idle or PlayerState.Error) SaveProgress();
    }

    private bool _tracksApplied;
    private void ApplyTracksPreference()
    {
        if (_tracksApplied) return;
        _tracksApplied = true;
        var s = _settings.Current;
        if (!s.SubtitlesOn) { Engine.SetSubtitleTrack(-1); return; }
        var subs = Engine.SubtitleTracks.Where(t => t.Id >= 0).ToList();
        var pick = subs.FirstOrDefault(t => !string.IsNullOrEmpty(s.SubtitleLanguage) && t.Name.Contains(s.SubtitleLanguage!, StringComparison.OrdinalIgnoreCase)) ?? subs.FirstOrDefault();
        if (pick != null) Engine.SetSubtitleTrack(pick.Id);
    }

    private async Task RecoverLiveAsync(NowPlaying np, int epoch)
    {
        // A live stream that stops is almost always a dropped connection: try the next source, then the same one again.
        if (epoch != _epoch || np.Channel == null) return;
        if (_altIndex + 1 < _alternates.Count)
        {
            _altIndex++;
            _status.Info($"Trying another source for {np.Channel.DisplayName}…");
            await StartLiveAsync(_alternates[_altIndex], np.Channel);
            return;
        }
        if (++_retries > 4) { _status.Error($"{np.Channel.DisplayName} is not available right now."); return; }
        _status.Info($"{np.Channel.DisplayName} dropped. Reconnecting ({_retries}/4)…");
        await Task.Delay(TimeSpan.FromSeconds(Math.Min(10, 2 * _retries)));
        if (epoch != _epoch) return;
        _altIndex = 0;
        await StartLiveAsync(_alternates.Count > 0 ? _alternates[0] : np.Channel, np.Channel);
    }

    private async Task FinishedAsync(NowPlaying np)
    {
        var len = _seenLength > 0 ? _seenLength : Engine.LengthMs;
        // One that "ends" well short of its length is a stream that dropped, not a film that was watched.
        if (len > 0 && _seenAt > 0 && _seenAt < len * 0.9)
        {
            await SaveProgressAsync(np, _seenAt, len, completed: false);
            _status.Error("The stream stopped early. Play it again to carry on from where it got to.");
            return;
        }
        await SaveProgressAsync(np, len, len, completed: true);
        if (np.Kind == PlaybackKind.Episode && _settings.Current.AutoplayNext && np.Series != null && np.Episodes != null)
        {
            var list = np.Episodes.OrderBy(e => e.Season).ThenBy(e => e.Number).ToList();
            var i = list.FindIndex(e => e.RemoteId == np.Episode);
            if (i >= 0 && i + 1 < list.Count)
            {
                _status.Info($"Next: {list[i + 1].Title}");
                await PlayEpisodeAsync(np.Series, np.Episodes, list[i + 1], resume: false);
            }
        }
    }

    private void OnTime(long pos, long len)
    {
        Time?.Invoke(pos, len);
        if (Current is not { Kind: PlaybackKind.Movie or PlaybackKind.Episode }) return;
        if (pos > 0) (_seenAt, _seenLength) = (pos, len);
        if (Environment.TickCount64 - _lastSaved > 10_000) SaveProgress();
    }

    private void SaveProgress()
    {
        var np = Current;
        if (np is not { Kind: PlaybackKind.Movie or PlaybackKind.Episode }) return;
        var pos = Engine.PositionMs; var len = Engine.LengthMs;
        // Under ten seconds is never offered as a place to resume, and a stopped or failed engine reads nought:
        // neither may overwrite a place already kept.
        if (pos <= 10_000) return;
        _lastSaved = Environment.TickCount64;
        _ = SaveProgressAsync(np, pos, len, completed: len > 0 && pos >= len * 0.95);
    }

    private Task SaveProgressAsync(NowPlaying np, long pos, long len, bool completed) =>
        _user.SaveProgressAsync(new Progress
        {
            ProviderId = np.ProviderId, Kind = np.Kind == PlaybackKind.Movie ? Kind.Movie : Kind.Series, ItemId = np.ItemId, Episode = np.Episode,
            PositionMs = completed ? 0 : pos, DurationMs = len, UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Completed = completed,
        });

    public void Stop()
    {
        SaveProgress();
        ++_epoch; _tracksApplied = false;
        Engine.Stop();
        SetCurrent(null);
    }

    public void ResetTrackPreference() => _tracksApplied = false;

    public void Dispose() { SaveProgress(); Engine.Dispose(); }
}
