

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.Playback;

namespace Tellie.App.ViewModels;

public sealed partial class PlayerViewModel : ObservableObject
{
    private readonly PlaybackService _play;
    private readonly EpgRepository _epg;
    private readonly SettingsStore _settings;
    private readonly RecordingService _recordings;
    private readonly StatusService _status;
    private readonly UiTimer _epgTimer = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly UiTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly Tellie.Core.Playback.SkipTally _skipped = new(() => DateTimeOffset.UtcNow, TimeSpan.FromSeconds(2.5)); // for as long as its message shows
    private string _digits = "";
    private readonly UiTimer _digitTimer = new() { Interval = TimeSpan.FromMilliseconds(1600) };

    private readonly Tellie.Core.Playback.SleepTimer _sleep = new(() => DateTimeOffset.Now);
    private readonly UiTimer _sleepTick = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly UiTimer _ratingTick = new() { Interval = TimeSpan.FromSeconds(5) }; // for a programme over the age limit starting

    /// <summary>Stops playback after this many minutes; 0 cancels.</summary>
    public void SleepIn(int minutes)
    {
        if (minutes <= 0) { _sleep.Cancel(); _sleepTick.Stop(); Flash("Sleep timer off"); return; }
        _sleep.Start(TimeSpan.FromMinutes(minutes)); _sleepTick.Start();
        Flash($"Sleep timer: {minutes} min");
    }

    /// <summary>The menu's line for the timer: how long is left, or null when none is set.</summary>
    public string? SleepLabel => _sleep.Remaining is { } left ? $"{Math.Ceiling(left.TotalMinutes):0} min left" : null;

    public bool HasDigits => _digits.Length > 0;
    public PlaybackService Playback => _play;
    public PlayerService Engine => _play.Engine;

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _subtitle = "";
    [ObservableProperty] private string _nowLine = "";
    [ObservableProperty] private string _nextLine = "";
    [ObservableProperty] private string? _logo;
    [ObservableProperty] private bool _hasContent;
    [ObservableProperty] private bool _isLive;
    [ObservableProperty] private bool _canSeek;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private bool _isBehindLive;
    [ObservableProperty] private bool _isBuffering;
    [ObservableProperty] private int _bufferPercent;
    [ObservableProperty] private long _positionMs;
    [ObservableProperty] private long _lengthMs;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isFullscreen;
    [ObservableProperty] private int _volume = 100;
    [ObservableProperty] private bool _muted;
    [ObservableProperty] private bool _isRecording;
    [ObservableProperty] private bool _canGoBack;
    /// <summary>The Stats panel's lines; empty while it is off.</summary>
    [ObservableProperty] private string _statsText = "";

    private readonly UiTimer _statsTick = new() { Interval = TimeSpan.FromSeconds(1) };
    public bool StatsOn { get; private set; }

    public void ToggleStats()
    {
        StatsOn = !StatsOn;
        if (StatsOn) { _statsTick.Start(); ReadStats(); }
        else { _statsTick.Stop(); StatsText = ""; }
    }

    private void ReadStats() => StatsText = Engine.Stats() is { Count: > 0 } lines ? string.Join("\n", lines) : "Nothing playing";

    /// <summary>Raised when the user asks to leave (back button / Escape outside fullscreen).</summary>
    public event Action? CloseRequested;
    public event Action<bool>? FullscreenChanged;

    public PlayerViewModel(PlaybackService play, EpgRepository epg, SettingsStore settings, RecordingService recordings, StatusService status)
    {
        _sleepTick.Tick += (_, _) => { if (_sleep.Warn()) _status.Info("Sleep timer: TV stops in a minute"); if (!_sleep.Poll()) return; _sleepTick.Stop(); _play.Stop(); CloseRequested?.Invoke(); Flash("Sleep timer: stopped"); };
        _statsTick.Tick += (_, _) => ReadStats();
        _play = play; _epg = epg; _settings = settings; _recordings = recordings; _status = status;
        _volume = settings.Current.Volume;
        _play.NowPlayingChanged += OnNowPlaying;
        _play.StateChanged += OnState;
        _play.Time += (p, l) => { PositionMs = p; LengthMs = l; CanSeek = !IsLive && Engine.CanSeek; };
        _epgTimer.Tick += async (_, _) => await RefreshEpgAsync();
        _ratingTick.Tick += async (_, _) => await _play.CheckRatingAsync();
        _play.Blocked += () => CloseRequested?.Invoke();
        _messageTimer.Tick += (_, _) => { _messageTimer.Stop(); Message = ""; };
        _digitTimer.Tick += async (_, _) => await CommitDigitsAsync();
        _recordings.Changed += () => _ = RefreshRecordingAsync();
    }

    private void OnNowPlaying(NowPlaying? np)
    {
        HasContent = np != null;
        IsLive = np?.IsLive == true;
        Title = np?.Title ?? ""; Subtitle = np?.Subtitle ?? ""; Logo = np?.Logo;
        NowLine = ""; NextLine = ""; PositionMs = 0; LengthMs = 0; CanSeek = false;
        _ = RefreshRecordingAsync();
        if (np?.Channel != null && np.Kind == PlaybackKind.Live) { _ = RefreshEpgAsync(); _epgTimer.Start(); _ratingTick.Start(); }
        else { _epgTimer.Stop(); _ratingTick.Stop(); }
        if (np != null) Flash(np.Title);
    }

    private void OnState(PlayerState s)
    {
        IsPaused = s == PlayerState.Paused;
        IsBehindLive = Engine.IsBehindLive;
        IsBuffering = s is PlayerState.Buffering or PlayerState.Opening;
        if (s == PlayerState.Playing) CanSeek = !IsLive && Engine.CanSeek;
    }

    private async Task RefreshEpgAsync()
    {
        var ch = _play.Current?.Channel;
        if (ch == null || _play.Current?.Kind != PlaybackKind.Live) return;
        try
        {
            var (now, next) = await _epg.NowNextAsync(ch.Id, DateTimeOffset.UtcNow);
            if (_play.Current?.Channel?.Id != ch.Id) return;
            NowLine = now == null ? "" : $"{now.StartTime.LocalDateTime:HH:mm}  {now.Title}";
            NextLine = next == null ? "" : $"{next.StartTime.LocalDateTime:HH:mm}  {next.Title}";
        }
        catch { /* guide is optional */ }
    }

    public void Flash(string text)
    {
        Message = text; _messageTimer.Stop(); _messageTimer.Start();
    }

    partial void OnVolumeChanged(int value)
    {
        if (Engine.Player != null) Engine.Volume = value;
        if (_settings.Current.Volume != value) _settings.Update(s => s.Volume = value);
    }

    partial void OnMutedChanged(bool value) { if (Engine.Player != null) Engine.Muted = value; }

    [RelayCommand] private void PlayPause() { if (HasContent) Engine.TogglePause(); }
    [RelayCommand] private void ToggleMute() { Muted = !Muted; Flash(Muted ? "Muted" : "Sound on"); }
    [RelayCommand] private void ToggleFullscreen() { IsFullscreen = !IsFullscreen; FullscreenChanged?.Invoke(IsFullscreen); }
    [RelayCommand]
    private void Close()
    {
        if (IsFullscreen) ToggleFullscreen(); // Back goes back: out of full screen and on to where you were
        // Live TV carries on behind the guide, and so does a film or an episode unless that is switched off. Either way the place is kept.
        if (_play.IsOnDemand)
        {
            if (_settings.Current.KeepPlayingVod && _play.State is not (PlayerState.Ended or PlayerState.Error or PlayerState.Idle)) _play.KeepPlace();
            else _play.Stop();
        }
        CloseRequested?.Invoke();
    }
    [RelayCommand] private void Stop() { _sleep.Cancel(); _sleepTick.Stop(); _play.Stop(); CloseRequested?.Invoke(); }
    public int Skip => Tellie.Core.Models.SkipSteps.For(_play.Current?.Kind switch
    {
        PlaybackKind.Live => _settings.Current.SkipSecondsLive,
        PlaybackKind.CatchUp => _settings.Current.SkipSecondsCatchUp,
        _ => 0,
    }, _settings.Current.SkipSeconds);
    [RelayCommand] private void SeekBack() { if (CanSeek) SkipBy(-Skip); else Rewind(-Skip); }
    [RelayCommand] private void SeekForward() { if (CanSeek) SkipBy(Skip); else Rewind(Skip); }
    private void SkipBy(int seconds)
    {
        Engine.SeekBy(seconds * 1000L);
        var total = _skipped.Add(seconds);
        Flash($"{(total < 0 ? "−" : "+")}{Math.Abs(total)} s");
    }
    private void Rewind(int seconds)
    {
        if (Engine.Rewind(TimeSpan.FromSeconds(seconds)) is { } behind) Flash(LiveDelay.IsLive(behind) ? "Live" : $"{behind.TotalSeconds:0} s behind live");
        IsBehindLive = Engine.IsBehindLive;
    }
    [RelayCommand] private void GoLive() => Rewind(86_400); // further forward than anything kept: stops at live
    [RelayCommand] private async Task NextChannel() { if (IsLive) await _play.ZapAsync(+1); }
    [RelayCommand] private async Task PreviousChannel() { if (IsLive) await _play.ZapAsync(-1); }
    /// <summary>Back in full screen swaps to the channel watched before, when that is switched on; false = Back leaves as usual.</summary>
    public bool FlipOnBack()
    {
        if (!IsLive || !HasContent || !_settings.Current.BackGoesToLastChannel || !_play.HasLastChannel) return false;
        _ = _play.LastChannelAsync();
        return true;
    }

    // The slider can leave any number; a turn or key press goes to the next step of five.
    [RelayCommand] private void VolumeUp() { Muted = false; Volume = Math.Min(150, (Volume / 5 + 1) * 5); Flash($"Volume {Volume}%"); }
    [RelayCommand] private void VolumeDown() { Volume = Math.Max(0, (Volume - 1) / 5 * 5); Flash($"Volume {Volume}%"); }

    private double _wheel;

    /// <summary>The mouse wheel over the picture, in notches (up is louder). A touchpad sends parts of one, which add up.</summary>
    public void Wheel(double notches)
    {
        if (!HasContent) return;
        for (_wheel += notches; _wheel >= 1; _wheel--) VolumeUp();
        for (; _wheel <= -1; _wheel++) VolumeDown();
    }

    /// <summary>Whether what is playing is being recorded, even from another entry of the same channel.</summary>
    private async Task RefreshRecordingAsync()
    {
        var ch = _play.Current?.Channel;
        var recording = ch != null && (await _recordings.RunningForAsync(ch)).Count > 0;
        if (ch == _play.Current?.Channel) IsRecording = recording; // not if the channel changed while this was looked up
    }

    [RelayCommand]
    private async Task RecordNowAsync()
    {
        if (_play.Current?.Channel is not { } ch || !IsLive) { _status.Info("Only a live channel can be recorded."); return; }
        var running = await _recordings.RunningForAsync(ch);
        if (running.Count > 0)
        {
            foreach (var id in running) _recordings.Stop(id);
            Flash("Recording stopped"); return;
        }
        if (ch.IsDrm) { _status.Error("This channel is copy-protected and cannot be recorded."); return; }
        var made = await _recordings.RecordNowAsync(ch);
        if (made.Status == Core.Models.RecStatus.Failed) _status.Error(made.StatusReason ?? "Could not record.");
        else Flash("Recording");
    }

    [RelayCommand]
    private void Snapshot()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Snapshots);
            var path = Path.Combine(AppPaths.Snapshots, $"Tellie {DateTime.Now:yyyy-MM-dd HH-mm-ss}.png");
            if (VideoSnapshot.Take?.Invoke(path) == true) { Flash("Picture saved"); _status.Info("Picture saved to " + path); }
        }
        catch (Exception ex) { _status.Error("Could not save the picture: " + ex.Message); }
    }

    public void SeekTo(long ms) { if (CanSeek) Engine.SeekTo(ms); }

    public void CycleAspect() => SetAspect((VideoAspect)(((int)_settings.Current.VideoAspect + 1) % Enum.GetValues<VideoAspect>().Length));

    public void SetAspect(VideoAspect aspect)
    {
        _settings.Update(s => s.VideoAspect = aspect);
        _play.SetAspect(aspect);
        Flash(AspectName(aspect));
    }

    public static string AspectName(VideoAspect a) => a switch { VideoAspect.Auto => "Fit to window", VideoAspect.Wide16x9 => "16:9", VideoAspect.Standard4x3 => "4:3", _ => "Stretch" };

    public void ChangeAudioDelay(int deltaMs)
    {
        var v = Math.Clamp(_settings.Current.AudioDelayMs + deltaMs, -5000, 5000);
        _settings.Update(s => s.AudioDelayMs = v);
        Engine.SetAudioDelayMs(v);
        Flash($"Audio delay {v} ms");
    }

    /// <summary>Keyboard handling shared by the main window and the overlay window. Returns true when the key was used.</summary>
    public bool HandleKey(UiKey key, UiModifiers mods)
    {
        if (key >= UiKey.D0 && key <= UiKey.D9 || key >= UiKey.NumPad0 && key <= UiKey.NumPad9)
        {
            if (!HasContent && !_settings.Current.ShowChannelNumbers) return false;
            var d = key >= UiKey.NumPad0 ? key - UiKey.NumPad0 : key - UiKey.D0;
            if (_digits.Length < 5) _digits += d.ToString();
            Message = "Channel " + _digits; _messageTimer.Stop();
            _digitTimer.Stop(); _digitTimer.Start();
            return true;
        }
        if (key == UiKey.Enter && _digits.Length > 0) { _ = CommitDigitsAsync(); return true; }
        if (!HasContent) return false;
        switch (key)
        {
            case UiKey.Space: case UiKey.MediaPlayPause: PlayPause(); return true;
            case UiKey.Left: if (IsLive) return false; SeekBack(); return true;
            case UiKey.Right: if (IsLive) return false; SeekForward(); return true;
            case UiKey.Up: if (IsLive) { _ = NextChannel(); } else VolumeUp(); return true;
            case UiKey.Down: if (IsLive) { _ = PreviousChannel(); } else VolumeDown(); return true;
            case UiKey.PageUp: if (IsLive) { _ = NextChannel(); return true; } return false;
            case UiKey.PageDown: if (IsLive) { _ = PreviousChannel(); return true; } return false;
            case UiKey.M: ToggleMute(); return true;
            case UiKey.F: case UiKey.F11: ToggleFullscreen(); return true;
            case UiKey.Escape: if (IsFullscreen) { ToggleFullscreen(); return true; } return false;
            case UiKey.A: CycleAspect(); return true;
            case UiKey.S when mods == UiModifiers.Control: Snapshot(); return true;
            case UiKey.OemOpenBrackets: ChangeAudioDelay(-50); return true;
            case UiKey.OemCloseBrackets: ChangeAudioDelay(+50); return true;
            case UiKey.R when mods == UiModifiers.Control: _ = RecordNowAsync(); return true;
        }
        return false;
    }

    private async Task CommitDigitsAsync()
    {
        _digitTimer.Stop();
        var text = _digits; _digits = "";
        if (int.TryParse(text, out var n)) { Message = ""; await _play.PlayNumberAsync(n); }
        else Message = "";
    }
}

