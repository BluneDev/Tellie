using Tellie.Core;
using Tellie.Core.Channels;
using System.Diagnostics;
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
    private readonly EpgRepository _epg;
    private readonly ILogger<PlaybackService>? _log;
    private long? _refused;           // the channel last turned down, so that zapping can step past it
    private bool _checkingRating;

    private List<Channel> _alternates = new();
    private List<(Channel Source, string Label)> _sources = new(); // a merged channel's, in the order they are offered
    private (long Channel, long Source)? _chosen;               // the source picked by hand, kept until the channel changes
    private int _altIndex;
    private int _retries;
    private bool _pictureCame;           // whether the source last asked for ever played
    private int _pictureReloads;         // of the channel on now, so a stream with no picture to give is not reloaded for ever
    private readonly Dictionary<long, DateTime> _failed = new(); // merged channels' sources that could not play, and when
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
        ParentalService parental, RecordingService recordings, SettingsStore settings, StatusService status, StreamLinks links, EpgRepository epg, ILogger<PlaybackService>? log = null,
        MediaServerSync? media = null, SyncService? boxes = null)
    {
        _boxes = boxes;
        _media = media;
        Engine = engine; _providers = providers; _channels = channels; _cat = cat; _user = user; _parental = parental;
        _recordings = recordings; _settings = settings; _status = status; _links = links; _epg = epg; _log = log;
        EngineError = engine.Initialise();
        if (EngineError == null)
        {
            engine.Volume = settings.Current.Volume;
            engine.StateChanged += s => Ui.Post(() => OnState(s));
            engine.TimeChanged += (p, l) => Ui.Post(() => OnTime(p, l));
            engine.TracksChanged += () => Ui.Post(() => { KeepSubtitles(); TracksChanged?.Invoke(); });
        }
    }

    public bool Available => EngineError == null;
    /// <summary>A film or an episode is what is playing.</summary>
    public bool IsOnDemand => Current?.Kind is PlaybackKind.Movie or PlaybackKind.Episode;
    /// <summary>A film or episode came to its end (or its stream gave up) and nothing follows it.</summary>
    public event Action? Finished;
    /// <summary>Saves the place in a film or episode now, rather than at the next tick.</summary>
    public void KeepPlace() => SaveProgress();

    private bool IsUnderWay(PlaybackKind kind, long itemId, string? episode) =>
        Current is { } np && np.Kind == kind && np.ItemId == itemId && (episode == null || np.Episode == episode)
        && State is PlayerState.Opening or PlayerState.Buffering or PlayerState.Playing or PlayerState.Paused;
    public PlayerState State => Engine.State;

    private void SetCurrent(NowPlaying? np)
    {
        SaveProgress(); // of what is being left
        _marked.Clear(); // played again, its place is kept again
        _seenAt = _seenLength = 0;
        _tracksApplied = false; _subtitleChoice = null; Current = np; NowPlayingChanged?.Invoke(np); OnPropertyChanged(nameof(Current));
    }

    // ---- Live ---------------------------------------------------------------------------------------------

    private Channel? _liveNow, _liveBefore;

    /// <summary>Whether a different live channel was watched before this one.</summary>
    public bool HasLastChannel => _liveBefore != null;

    public async Task<bool> LastChannelAsync() => _liveBefore is { } before && await PlayChannelAsync(before);

    /// <summary>The channel to open on when the app starts, or null to open on none.</summary>
    public async Task<long?> StartChannelIdAsync()
    {
        var s = _settings.Current;
        if (!s.LastChannelOnStart) return null;
        if (s.StartOnFirstFavourite && (await _user.GetFavouriteChannelsAsync()).FirstOrDefault() is { } first) return first.Id;
        return s.LastLiveChannelId;
    }

    public async Task<bool> PlayChannelAsync(Channel ch)
    {
        if (_parental.AppLocked) return false;
        if (!Available) { _status.Error(EngineError!); return false; }
        if (ch.IsDrm) { _status.Error($"\"{ch.DisplayName}\" is copy-protected (DRM). This player cannot play it."); return false; }
        var onNow = _parental.Enabled ? await OnNowAsync(ch) : null;
        if (await _parental.NeedsPinAsync(ch))
        {
            if (!_parental.RequestUnlock($"\"{ch.DisplayName}\" is locked.")) return false;
            _parental.Allow(onNow != null ? ParentalService.ProgrammeKey(ch.Id, onNow) : ParentalService.NoGuideKey(ch.Id)); // one PIN is enough
        }
        else if (!AllowNow(ch, onNow)) return false;
        _refused = null;

        _alternates = new() { ch };
        if (ch.MergeHead) _alternates.AddRange(await _cat.GetMergeSourcesAsync(ch.Id));
        _altIndex = 0; _retries = 0; _pictureReloads = 0;
        var sources = new List<(Channel, string)>();
        if (_alternates.Count > 1)
            foreach (var source in _alternates) sources.Add((source, $"{source.DisplayName} · {(await _providers.GetAsync(source.ProviderId))?.Name}"));
        _sources = sources;
        if (_alternates.Count > 1 && _settings.Current.MergeBy == MergeBy.Resolution)
            _alternates = ChannelRules.OrderSources(_alternates, _settings.Current.SmoothSources);
        if (_chosen is { } pick && pick.Channel == ch.Id) _alternates = _alternates.OrderBy(x => x.Id == pick.Source ? 0 : 1).ToList();
        else
        {
            _chosen = null;
            // A source that would not play in the last half hour is tried after the others.
            _alternates = _alternates.OrderBy(x => _failed.TryGetValue(x.Id, out var at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(30) ? 1 : 0).ToList();
        }
        return await StartLiveAsync(_alternates[0], ch);
    }

    /// <summary>The playlists' versions of the merged channel on now, for the player's Source menu; empty for any other channel.</summary>
    public IReadOnlyList<(long Id, string Label, bool Current)> Sources =>
        Current is { Kind: PlaybackKind.Live } && _altIndex < _alternates.Count
            ? _sources.Select(x => (x.Source.Id, x.Label, x.Source.Id == _alternates[_altIndex].Id)).ToList()
            : Array.Empty<(long, string, bool)>();

    /// <summary>Plays one source of the merged channel, until the channel is changed. The others stay behind it in case it fails.</summary>
    public async Task<bool> PlaySourceAsync(long sourceId)
    {
        if (Current is not { Kind: PlaybackKind.Live, Channel: { } shown } || _sources.All(x => x.Source.Id != sourceId)) return false;
        _alternates = _sources.Select(x => x.Source).OrderBy(x => x.Id == sourceId ? 0 : 1).ToList();
        _altIndex = 0; _retries = 0; _chosen = (shown.Id, sourceId);
        return await StartLiveAsync(_alternates[0], shown);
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
        _pictureCame = false;
        SetCurrent(new NowPlaying(PlaybackKind.Live, shown.DisplayName, null, ChannelLogos.For(shown), shown, null, shown.ProviderId, shown.Id));
        if (_liveNow?.Id != shown.Id) (_liveBefore, _liveNow) = (_liveNow, shown);
        Engine.Play(new PlayRequest(target.Url, true, target.UserAgent, 0, NetworkCaching(s, automatic: 1000), s.HardwareDecoding, AllowSelfSigned: provider.AllowSelfSigned)); // a channel starts after one second of buffer
        ApplyViewSettings();
        if (_alternates.Count > 1) _ = LearnSmoothnessAsync(source.Id, epoch);
        _ = WatchPictureAsync(source, shown, epoch);
        _ = _user.MarkWatchedAsync(shown);
        if (s.LastChannelOnStart) _settings.Update(x => x.LastLiveChannelId = shown.Id);
        return epoch == _epoch;
    }

    /// <summary>Once a merged channel's source has played for a while, whether it runs at 50 frames a second is remembered.</summary>
    private async Task LearnSmoothnessAsync(long sourceId, int epoch)
    {
        await Task.Delay(TimeSpan.FromSeconds(4));
        if (epoch != _epoch || !_pictureCame) return;
        var (frames, from) = (Engine.ShownFrames(), Stopwatch.GetTimestamp());
        await Task.Delay(TimeSpan.FromSeconds(5));
        if (epoch != _epoch) return;
        var fps = (Engine.ShownFrames() - frames) / Stopwatch.GetElapsedTime(from).TotalSeconds;
        if (fps < 15) return; // paused, stalled or radio
        var smooth = fps >= 40;
        if (_settings.Current.SmoothSources.Contains(sourceId) != smooth)
            _settings.Update(x => { if (smooth) x.SmoothSources.Add(sourceId); else x.SmoothSources.Remove(sourceId); });
    }

    /// <summary>
    /// A picture that stops while the sound plays, or that never comes on a stream that has one, loads the channel again
    /// (twice at most for one channel).
    /// </summary>
    private async Task WatchPictureAsync(Channel source, Channel shown, int epoch)
    {
        var watch = new PictureWatch(TimeSpan.FromSeconds(10));
        var clock = Stopwatch.StartNew();
        while (_pictureReloads < 2)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            if (epoch != _epoch) return;
            if (Engine.State != PlayerState.Playing) { watch.Reset(); continue; }
            if (!watch.Stopped(Engine.ShownFrames(), Engine.SourceAspect() != null, clock.Elapsed)) continue;
            _pictureReloads++;
            _log?.LogInformation("The picture stopped; loading {Channel} again", shown.DisplayName);
            await StartLiveAsync(source, shown);
            return;
        }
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

    private static int NetworkCaching(AppSettings s, int automatic = 1500) => s.BufferSeconds > 0 ? s.BufferSeconds * 1000 : automatic;

    private async Task<Programme?> OnNowAsync(Channel ch) => (await _epg.NowNextAsync(ch.Id, DateTimeOffset.UtcNow)).Now;

    private bool AllowProgramme(Channel ch, Programme p) => _parental.AllowRated(ParentalService.ProgrammeKey(ch.Id, p), p.AgeRating, $"\"{p.Title}\"");

    private bool AllowNow(Channel ch, Programme? p) =>
        p != null ? AllowProgramme(ch, p) : _parental.AllowRated(ParentalService.NoGuideKey(ch.Id), null, $"\"{ch.DisplayName}\"");

    /// <summary>A film or a series: its category may be locked, and it has no rating, so "lock unrated" covers it.</summary>
    public async Task<bool> AllowVodAsync(long? categoryId, string key, string title)
    {
        if (_parental.AppLocked) return false;
        if (await _parental.NeedsPinForCategoryAsync(categoryId))
        {
            if (!_parental.RequestUnlock($"\"{title}\" is in a locked category.")) return false;
            _parental.Allow(key);
        }
        return _parental.AllowRated(key, null, $"\"{title}\"");
    }

    /// <summary>True when what this channel is showing now would ask for the PIN.</summary>
    public async Task<bool> RatedNowAsync(Channel ch) => _parental.Enabled && _parental.NeedsPin(await OnNowAsync(ch), ch.Id);

    /// <summary>A recording keeps the rating of the programme it was made from.</summary>
    public async Task<bool> AllowRecordingAsync(Recording r)
    {
        if (r.ChannelId is long id && await _channels.ByIdAsync(id) is { } ch && await _parental.NeedsPinAsync(ch))
        {
            if (!_parental.RequestUnlock($"\"{ch.DisplayName}\" is locked.")) return false;
            _parental.Allow($"r:{r.Id}");
        }
        return _parental.AllowRated($"r:{r.Id}", r.AgeRating, $"\"{r.Title}\"");
    }

    /// <summary>Raised when the picture was stopped for an age rating and the PIN was not given.</summary>
    public event Action? Blocked;

    /// <summary>
    /// A programme over the age limit that starts on the channel being watched stops the picture until the PIN is given.
    /// </summary>
    public async Task CheckRatingAsync()
    {
        if (_checkingRating || !_parental.Enabled || Current is not { Kind: PlaybackKind.Live, Channel: { } ch }) return;
        _checkingRating = true;
        try
        {
            var now = await OnNowAsync(ch);
            if (Current?.Channel?.Id != ch.Id || !_parental.NeedsPin(now, ch.Id)) return;
            Stop();
            if (!await PlayChannelAsync(ch)) Blocked?.Invoke(); // it asks
        }
        finally { _checkingRating = false; }
    }

    public async Task<bool> ZapAsync(int direction)
    {
        var list = ZapList;
        if (list.Count == 0 || Current?.Channel is not Channel cur) return false;
        var from = _refused ?? cur.Id;
        var i = list.ToList().FindIndex(c => c.Id == from);
        for (var step = 1; step <= list.Count; step++)
        {
            var next = list[((i < 0 ? (direction > 0 ? -1 : 0) : i) + direction * step % list.Count + list.Count) % list.Count];
            if (next.IsDrm) continue;
            if (await PlayChannelAsync(next)) return true;
            _refused = next.Id;
            return false;
        }
        return false;
    }

    /// <summary>The number shown for a channel: its own, or while counting from 1 its place in the list being watched.</summary>
    public int? NumberOf(Channel channel)
    {
        if (!_settings.Current.NumberPerCategory) return channel.DisplayNumber;
        for (var i = 0; i < ZapList.Count; i++) if (ZapList[i].Id == channel.Id) return i + 1;
        return channel.DisplayNumber;
    }

    public async Task<bool> PlayNumberAsync(int number)
    {
        var ch = _settings.Current.NumberPerCategory && ZapList.Count > 0
            ? ZapList.ElementAtOrDefault(number - 1)
            : await _channels.ByNumberAsync(number);
        if (ch == null) { _status.Error($"No channel {number}."); return false; }
        return await PlayChannelAsync(ch);
    }

    /// <summary>Plays a guide programme: live if it is on now, otherwise from the archive when the channel has one.</summary>
    public async Task<bool> PlayProgrammeAsync(Channel ch, Programme p)
    {
        if (_parental.AppLocked) return false;
        var now = DateTimeOffset.UtcNow;
        if (p.IsOn(now) || p.StartTime > now) return await PlayChannelAsync(ch);
        if (!_settings.Current.CatchUpOn || !ch.HasCatchUp) { _status.Error($"\"{ch.DisplayName}\" has no catch-up for this programme."); return false; }
        if (ch.ArchiveDays is int days && p.StartTime < now.AddDays(-days)) { _status.Error($"That programme is older than the {days}-day archive."); return false; }
        if (await _parental.NeedsPinAsync(ch))
        {
            if (!_parental.RequestUnlock($"\"{ch.DisplayName}\" is locked.")) return false;
        }
        else if (!AllowProgramme(ch, p)) return false;
        var source = await _cat.CatchUpSourceAsync(ch); // a merged channel's catch-up may be a copy's
        var provider = await _providers.GetAsync(source.ProviderId);
        if (provider == null) return false;
        var template = CatchUp.Build(provider, source, p.StartTime, p.StopTime, now);
        if (template == null) { _status.Error("Catch-up is not set up for this channel."); return false; }
        if (!ConnectionOk(provider, ch.Id)) return false;
        var s = _settings.Current;
        var epoch = ++_epoch;
        _alternates = new();
        SetCurrent(new NowPlaying(PlaybackKind.CatchUp, p.Title, $"{ch.DisplayName} · {p.StartTime.LocalDateTime:ddd d MMM HH:mm}", ChannelLogos.For(ch), ch, p, ch.ProviderId, ch.Id));
        Engine.Play(new PlayRequest(UrlTokens.Resolve(template, provider), false, provider.UserAgent, 0, NetworkCaching(s), s.HardwareDecoding, AllowSelfSigned: provider.AllowSelfSigned));
        ApplyViewSettings();
        return epoch == _epoch;
    }

    /// <summary>The address of a catch-up programme with login tokens, for recording it.</summary>
    public async Task<string?> CatchUpTemplateAsync(Channel ch, Programme p)
    {
        var source = await _cat.CatchUpSourceAsync(ch);
        var provider = await _providers.GetAsync(source.ProviderId);
        return provider == null ? null : CatchUp.Build(provider, source, p.StartTime, p.StopTime, DateTimeOffset.UtcNow);
    }

    // ---- Movies and series ----------------------------------------------------------------------------------

    public async Task<bool> PlayMovieAsync(Movie m, bool resume = true)
    {
        if (!Available) { _status.Error(EngineError!); return false; }
        if (resume && IsUnderWay(PlaybackKind.Movie, m.Id, null)) return true; // carried on in the background: show it, do not start again
        if (string.IsNullOrEmpty(m.StreamUrl)) { _status.Error("This movie has no stream address."); return false; }
        var provider = await _providers.GetAsync(m.ProviderId);
        if (provider == null) return false;
        if (!await AllowVodAsync(m.CategoryId, $"m:{m.Id}", m.Name)) return false;
        var prog = resume ? await _user.GetProgressAsync(m.ProviderId, Kind.Movie, m.Id) : null;
        var start = prog is { Completed: false, PositionMs: > 10_000 } ? prog.PositionMs : 0;
        var s = _settings.Current;
        var epoch = ++_epoch; _alternates = new();
        if (await TargetAsync(m.StreamUrl, provider, m.Name) is not { } target) return false;
        if (epoch != _epoch) return false;
        SetCurrent(new NowPlaying(PlaybackKind.Movie, m.Name, m.Year?.ToString(), m.Poster, null, null, m.ProviderId, m.Id));
        Engine.Play(new PlayRequest(target.Url, false, target.UserAgent, start, NetworkCaching(s), s.HardwareDecoding, AudioLanguage: AudioLanguages.ForPlayer(s.VodAudioLanguage), AllowSelfSigned: provider.AllowSelfSigned));
        ApplyViewSettings();
        if (start > 0) _status.Info($"Resuming at {TimeSpan.FromMilliseconds(start):h\\:mm\\:ss}");
        return true;
    }

    public async Task<bool> PlayEpisodeAsync(Series series, IReadOnlyList<Episode> all, Episode ep, bool resume = true)
    {
        if (!Available) { _status.Error(EngineError!); return false; }
        if (resume && IsUnderWay(PlaybackKind.Episode, series.Id, ep.RemoteId)) return true;
        var provider = await _providers.GetAsync(series.ProviderId);
        if (provider == null) return false;
        if (!await AllowVodAsync(series.CategoryId, $"s:{series.Id}", series.Name)) return false; // one PIN covers the series
        var prog = resume ? await _user.GetProgressAsync(series.ProviderId, Kind.Series, series.Id, ep.RemoteId) : null;
        var start = prog is { Completed: false, PositionMs: > 10_000 } ? prog.PositionMs : 0;
        var s = _settings.Current;
        var epoch = ++_epoch; _alternates = new();
        if (await TargetAsync(ep.StreamUrl, provider, series.Name) is not { } target) return false;
        if (epoch != _epoch) return false;
        var label = $"S{ep.Season:00}E{ep.Number:00}";
        SetCurrent(new NowPlaying(PlaybackKind.Episode, string.IsNullOrWhiteSpace(ep.Title) ? $"{series.Name} {label}" : ep.Title, $"{series.Name} · {label}",
            series.Poster, null, null, series.ProviderId, series.Id, ep.RemoteId, series, all));
        Engine.Play(new PlayRequest(target.Url, false, target.UserAgent, start, NetworkCaching(s), s.HardwareDecoding, AudioLanguage: AudioLanguages.ForPlayer(s.VodAudioLanguage), AllowSelfSigned: provider.AllowSelfSigned));
        ApplyViewSettings();
        if (start > 0) _status.Info($"Resuming at {TimeSpan.FromMilliseconds(start):h\\:mm\\:ss}");
        return true;
    }

    /// <summary>A trailer file kept on a media server: played like any video, with no place remembered.</summary>
    public async Task<bool> PlayTrailerAsync(string stored, long providerId, string title)
    {
        if (!Available) { _status.Error(EngineError!); return false; }
        var provider = await _providers.GetAsync(providerId);
        if (provider == null) return false;
        var s = _settings.Current;
        var epoch = ++_epoch; _alternates = new();
        if (await TargetAsync(stored, provider, title) is not { } target) return false;
        if (epoch != _epoch) return false;
        SetCurrent(new NowPlaying(PlaybackKind.Recording, title + " (trailer)"));
        Engine.Play(new PlayRequest(target.Url, false, target.UserAgent, 0, NetworkCaching(s), s.HardwareDecoding, AudioLanguage: AudioLanguages.ForPlayer(s.VodAudioLanguage), AllowSelfSigned: provider.AllowSelfSigned));
        ApplyViewSettings();
        return true;
    }

    /// <summary>Nothing keeps sounding behind a trailer playing in the browser.</summary>
    public void QuietForTrailer()
    {
        if (Current == null) return;
        if (Engine.CanPause) Engine.Pause(); else Stop();
    }

    private HeaderRelay? _serverFile;

    /// <summary>A recording kept on a server that wants its key with every request.</summary>
    public void PlayServerFile(Uri url, IReadOnlyDictionary<string, string> headers, string title)
    {
        if (_parental.AppLocked) return;
        if (!Available) { _status.Error(EngineError!); return; }
        ++_epoch; _alternates = new();
        SetCurrent(new NowPlaying(PlaybackKind.Recording, title));
        _serverFile?.Dispose();
        _serverFile = new HeaderRelay(Tellie.Core.Dispatcharr.DispatcharrClient.NoRedirects, url, headers);
        Engine.Play(new PlayRequest(_serverFile.Url.AbsoluteUri, false, null, 0, 1500, _settings.Current.HardwareDecoding, AudioLanguage: AudioLanguages.ForPlayer(_settings.Current.VodAudioLanguage)));
        ApplyViewSettings();
    }

    public void PlayFile(string path, string title)
    {
        if (_parental.AppLocked) return;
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
        if (s == PlayerState.Playing) { _retries = 0; _pictureCame = true; ApplyTracksPreference(); }
        if (np.Kind == PlaybackKind.Live && s is PlayerState.Ended or PlayerState.Error) _ = RecoverLiveAsync(np, _epoch);
        else if (s == PlayerState.Ended && np.Kind is PlaybackKind.Movie or PlaybackKind.Episode) _ = FinishedAsync(np);
        else if (s is PlayerState.Idle or PlayerState.Error) SaveProgress();
    }

    private string? _subtitleChoice; // picked in the player for what is playing now: a track's name, or "" for Off

    /// <summary>A track, or Off, picked in the player.</summary>
    public void ChooseSubtitle(TrackInfo track)
    {
        _subtitleChoice = track.Id < 0 ? "" : track.Name;
        Engine.SetSubtitleTrack(track.Id);
    }

    public void LoadSubtitleFile(string path)
    {
        _subtitleChoice = ""; // the file is the choice: no track of the stream's takes over from it
        Engine.AddSubtitleFile(path);
    }

    private void KeepSubtitles()
    {
        if (!_tracksApplied || Current == null) return; // playing has not started: OnState chooses
        var s = _settings.Current;
        if (SubtitleChoice.ToSelect(_subtitleChoice, s.SubtitlesOn, s.SubtitleLanguage, Engine.SubtitleTracks, Engine.CurrentSubtitleTrack) is { } id)
            Engine.SetSubtitleTrack(id);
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
        if (!_pictureCame && _alternates.Count > 1 && _altIndex < _alternates.Count) _failed[_alternates[_altIndex].Id] = DateTime.UtcNow;
        if (_altIndex + 1 < _alternates.Count)
        {
            _altIndex++;
            _status.Info($"Trying another source for {np.Channel.DisplayName}…");
            await StartLiveAsync(_alternates[_altIndex], np.Channel);
            return;
        }
        // Four quick tries, then one every half minute for as long as the channel is on: it comes back by itself after the
        // Wi-Fi or the internet has been out, however long.
        if (++_retries == 5) _status.Error($"{np.Channel.DisplayName} is not available right now. Still trying…");
        else if (_retries < 5) _status.Info($"{np.Channel.DisplayName} dropped. Reconnecting ({_retries}/4)…");
        await Task.Delay(TimeSpan.FromSeconds(_retries <= 4 ? Math.Min(10, 2 * _retries) : 30));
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
            Finished?.Invoke();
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
                return;
            }
        }
        Finished?.Invoke();
    }

    private void OnTime(long pos, long len)
    {
        Time?.Invoke(pos, len);
        if (Current is not { Kind: PlaybackKind.Movie or PlaybackKind.Episode }) return;
        if (pos > 0) (_seenAt, _seenLength) = (pos, len);
        if (Environment.TickCount64 - _lastSaved > 10_000) SaveProgress(periodic: true);
    }

    private readonly MediaServerSync? _media;
    private readonly SyncService? _boxes;
    private long _lastTold;

    /// <param name="periodic">One of the saves made as it plays, not one for leaving it.</param>
    private void SaveProgress(bool periodic = false)
    {
        var np = Current;
        if (np is not { Kind: PlaybackKind.Movie or PlaybackKind.Episode }) return;
        var pos = Engine.PositionMs; var len = Engine.LengthMs;
        // Under ten seconds is never offered as a place to resume, and a stopped or failed engine reads nought:
        // neither may overwrite a place already kept.
        if (pos <= 10_000) return;
        _lastSaved = Environment.TickCount64;
        _ = SaveProgressAsync(np, pos, len, completed: len > 0 && pos >= len * 0.95, periodic);
    }

    /// <summary>A title was marked watched or unwatched on its page.</summary>
    public void MarkedByHand(long providerId, Kind kind, long itemId, string episode, bool watched)
    {
        if (watched) _marked.Add((providerId, kind, itemId, episode));
        else _marked.Remove((providerId, kind, itemId, episode));
    }

    // Marked watched while it plays on: its place is no longer kept, or the next save would take the mark off again.
    private readonly HashSet<(long, Kind, long, string)> _marked = new();

    internal Task SaveProgressAsync(NowPlaying np, long pos, long len, bool completed, bool periodic = false)
    {
        var kind = np.Kind == PlaybackKind.Movie ? Kind.Movie : Kind.Series;
        if (!completed && _marked.Contains((np.ProviderId, kind, np.ItemId, np.Episode))) return Task.CompletedTask;
        // A media server hears at once on leaving a title, and every half minute while it plays.
        if (_media != null && (!periodic || Environment.TickCount64 - _lastTold > 30_000))
        {
            _lastTold = Environment.TickCount64;
            _ = _media.ReportAsync(np.ProviderId, kind, np.ItemId, np.Episode, pos, completed);
        }
        var saved = _user.SaveProgressAsync(new Progress
        {
            ProviderId = np.ProviderId, Kind = kind, ItemId = np.ItemId, Episode = np.Episode,
            PositionMs = completed ? 0 : pos, DurationMs = len, UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Completed = completed,
        });
        // Leaving a title tells the main box at once; the waiting is for the save only, never for the network.
        return periodic || _boxes == null ? saved : ThenTellBoxesAsync(saved);
    }

    private async Task ThenTellBoxesAsync(Task saved)
    {
        await saved;
        _ = _boxes!.ShareHistoryNowAsync();
    }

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
