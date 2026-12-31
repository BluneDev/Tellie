using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Backup;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Core.Sports;
using Tellie.Data;
using Tellie.Data.Services;
using Microsoft.Extensions.Logging;

namespace Tellie.App.ViewModels;

public sealed class ThemeCard
{
    public ThemeId Id { get; init; }
    public string Name { get; init; } = "";
    public string Bg { get; init; } = "";
    public string Panel { get; init; } = "";
    public string Accent { get; init; } = "";
    public string Text { get; init; } = "";
}

public sealed class SelectableItem : ObservableObject
{
    private bool _on;
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Note { get; init; } = "";
    public bool IsOn { get => _on; set { if (SetProperty(ref _on, value)) Changed?.Invoke(this); } }
    public Action<SelectableItem>? Changed { get; set; }
}

public sealed partial class HiddenChannelItem : ObservableObject
{
    public Channel Channel { get; }
    public HiddenChannelItem(Channel c) { Channel = c; }
    public string Name => Channel.DisplayName;
}

/// <summary>One of the provider's categories, and whether it is shown.</summary>
public sealed class CategoryChoice
{
    public long Id { get; init; }
    public string Name { get; set; } = "";
    public int Count { get; init; }
    public bool Shown { get; set; }
    /// <summary>The PIN is wanted to watch what is in it.</summary>
    public bool Locked { get; set; }
}

/// <summary>What plays when the app opens.</summary>
public enum StartPlay { LastChannel, FirstFavourite, Nothing }

/// <summary>Every setting reads from and writes to the settings file straight away, so there is no Save button to forget.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _store;
    private readonly ParentalService _parental;
    private readonly EpgService _epgSvc;
    private readonly LogoService _logos;
    private readonly BackupService _backup;
    private readonly PlaylistSyncService _sync;
    private readonly ProviderCache _providers;
    private readonly ChannelIndex _index;
    private readonly CatalogueRepository _cat;
    private readonly EpgRepository _epg;
    private readonly RecordingRepository _recRepo;
    private readonly StatusService _status;
    private readonly HttpClient _http;
    private readonly ILogger<SettingsViewModel>? _log;

    public ObservableCollection<ThemeCard> Themes { get; } = new();
    public ObservableCollection<SelectableItem> LeagueChoices { get; } = new();
    public ObservableCollection<SelectableItem> GuideFiles { get; } = new();
    public ObservableCollection<HiddenChannelItem> HiddenChannels { get; } = new();
    public List<CategoryChoice> Categories { get; private set; } = new();
    public List<CategoryChoice> MovieCategories { get; private set; } = new();
    public List<CategoryChoice> SeriesCategories { get; private set; } = new();

    public Array AspectOptions { get; } = Enum.GetValues(typeof(VideoAspect));
    public Array ColourOptions { get; } = Enum.GetValues(typeof(ThemeColour));
    public Array VodSortOptions { get; } = Enum.GetValues(typeof(VodSort));
    public Array MergeByOptions { get; } = Enum.GetValues(typeof(MergeBy));
    public Array UnlockOptions { get; } = Enum.GetValues(typeof(UnlockFor));

    [ObservableProperty] private string _guideStatus = "";
    [ObservableProperty] private bool _guideBusy;
    [ObservableProperty] private string _backupStatus = "";
    [ObservableProperty] private bool _parentalEnabled;
    [ObservableProperty] private string _teamsText = "";
    [ObservableProperty] private ThemeCard? _selectedTheme;

    public string Version => Shown(typeof(SettingsViewModel).Assembly.GetName().Version ?? new Version(0, 1));
    /// <summary>1.1 rather than 1.1.0.</summary>
    public static string Shown(Version v) => v.ToString(v.Build > 0 ? 3 : 2);
    public string DataFolder => AppPaths.Root;
    public string LogFolder => AppPaths.LogDir;

    private readonly TmdbService _tmdb;
    public SettingsViewModel(SettingsStore store, ParentalService parental, EpgService epgSvc, LogoService logos, BackupService backup, PlaylistSyncService sync, ProviderCache providers,
        ChannelIndex index, CatalogueRepository cat, EpgRepository epg, RecordingRepository recRepo, StatusService status, HttpClient http, UserDataRepository user, TmdbService tmdb, ILogger<SettingsViewModel>? log = null)
    {
        _store = store; _parental = parental; _epgSvc = epgSvc; _logos = logos; _backup = backup; _sync = sync; _providers = providers; _index = index;
        _cat = cat; _epg = epg; _recRepo = recRepo; _status = status; _http = http; _user = user; _tmdb = tmdb; _log = log;
        foreach (var t in ThemeCatalogue.All)
        {
            // A colour theme's tile shows what the screen will look like, not the base colours behind it.
            var p = ScreenPalettes.For(t.Id);
            Themes.Add(p == null
                ? new ThemeCard { Id = t.Id, Name = t.Name, Bg = t.Bg, Panel = t.Panel2, Accent = t.Accent, Text = t.Text }
                : new ThemeCard { Id = t.Id, Name = t.Name, Bg = p.Middle, Panel = Contrast.Over(p.Cell, p.Middle), Accent = p.Accent, Text = p.Text });
        }
        _selectedTheme = Themes.FirstOrDefault(t => t.Id == store.Current.Theme);
        foreach (var l in EspnClient.Leagues)
            LeagueChoices.Add(new SelectableItem { Key = l.Key, Name = l.Name, Note = l.Sport, IsOn = store.Current.SportsLeagues.Contains(l.Key), Changed = OnLeagueToggled });
        _parentalEnabled = parental.Enabled;
        _teamsText = string.Join(Environment.NewLine, store.Current.SportsTeams);
        store.Changed += _ => Ui.Post(() => { OnPropertyChanged(string.Empty); ParentalEnabled = _parental.Enabled; });
        _ = LoadHiddenAsync();
    }

    private AppSettings S => _store.Current;
    private void Set(Action<AppSettings> change, [CallerMemberName] string? name = null) { _store.Update(change); OnPropertyChanged(name); }

    // ---- Appearance ----
    partial void OnSelectedThemeChanged(ThemeCard? value) { if (value != null && value.Id != S.Theme) Set(s => s.Theme = value.Id, nameof(SelectedTheme)); }
    public ThemeColour ThemeColour { get => S.ThemeColour; set => Set(s => s.ThemeColour = value); }
    public bool ThemeDark { get => S.ThemeDark; set => Set(s => s.ThemeDark = value); }
    public bool LogoMatchesTheme { get => S.LogoMatchesTheme; set => Set(s => s.LogoMatchesTheme = value); }
    public string CustomColours { get => S.CustomColours; set => Set(s => s.CustomColours = value ?? ""); }
    public int GuideRows { get => S.GuideRows; set => Set(s => s.GuideRows = value); }
    public bool ShowChannelNumbers { get => S.ShowChannelNumbers; set => Set(s => s.ShowChannelNumbers = value); }
    public bool NumberPerCategory { get => S.NumberPerCategory; set => Set(s => s.NumberPerCategory = value); }
    public bool ModernLayout { get => S.ModernLayout; set => Set(s => s.ModernLayout = value); }
    public OpeningStyle OpeningStyle { get => S.OpeningStyle; set => Set(s => s.OpeningStyle = value); }
    public bool OpeningSoundOn { get => S.OpeningSoundOn; set => Set(s => s.OpeningSoundOn = value); }
    public OpeningSound OpeningTune { get => S.OpeningTune; set => Set(s => s.OpeningTune = value); }
    public bool SettingsInCategoryList { get => S.SettingsInCategoryList; set => Set(s => s.SettingsInCategoryList = value); }
    public int InterfaceSizePercent { get => S.InterfaceSizePercent; set => Set(s => s.InterfaceSizePercent = value); }
    public bool ShowClock { get => S.ShowClock; set => Set(s => s.ShowClock = value); }
    public PlayerClockCorner PlayerClockCorner { get => S.PlayerClockCorner; set => Set(s => s.PlayerClockCorner = value); }
    public bool Clock24h { get => S.Clock24h; set => Set(s => s.Clock24h = value); }
    public bool ShowRecent { get => S.ShowRecent; set => Set(s => s.ShowRecent = value); }
    public bool HomePage { get => S.HomePage; set => Set(s => s.HomePage = value); }
    /// <summary>The Home page's rows top to bottom, with each one's place (0 = off).</summary>
    public IReadOnlyList<(string Key, string Title, int Place)> HomeRowPlaces =>
        Core.HomeRows.Order(S.HomeRowOrder).Select((key, i) => (key, Core.HomeRows.Title(key), S.HiddenHomeRows.Contains(key) ? 0 : i + 1)).ToList();
    public void PlaceHomeRow(string key, int place) => Set(s =>
    {
        s.HiddenHomeRows.Remove(key);
        if (place == 0) s.HiddenHomeRows.Add(key);
        else s.HomeRowOrder = Core.HomeRows.Move(s.HomeRowOrder, key, place);
    });
    public bool TabShown(string key) => S.TabShown(key);
    public void ShowTab(string key, bool show) => Set(s => { s.HiddenTabs.Remove(key); if (!show) s.HiddenTabs.Add(key); });
    /// <summary>An empty name puts the usual one back.</summary>
    public bool AutoGuideCategories { get => S.AutoGuideCategories; set => Set(s => s.AutoGuideCategories = value); }
    public bool PlayerRecent { get => S.PlayerRecent; set => Set(s => s.PlayerRecent = value); }
    public bool ScoreboardButton { get => S.ScoreboardButton; set => Set(s => s.ScoreboardButton = value); }
    public string ScoreboardSide { get => S.ScoreboardSide; set => Set(s => s.ScoreboardSide = value); }
    public string ScoreboardHeight { get => S.ScoreboardHeight; set => Set(s => s.ScoreboardHeight = value); }
    public string ScoreboardShow { get => S.ScoreboardShow; set => Set(s => s.ScoreboardShow = value); }
    public string ScoreboardLeague { get => S.ScoreboardLeague; set => Set(s => s.ScoreboardLeague = value); }
    public bool ScoreboardOtherLeagues { get => S.ScoreboardOtherLeagues; set => Set(s => s.ScoreboardOtherLeagues = value); }
    public int ScoreboardSizePercent { get => S.ScoreboardSizePercent; set => Set(s => s.ScoreboardSizePercent = value); }
    public bool ScoreboardLiveTable { get => S.ScoreboardLiveTable; set => Set(s => s.ScoreboardLiveTable = value); }
    public int ScoreboardRows { get => S.ScoreboardRows; set => Set(s => s.ScoreboardRows = value); }
    public int ScoreboardOpacity { get => S.ScoreboardOpacity; set => Set(s => s.ScoreboardOpacity = value); }
    public int ScoreboardRefreshSeconds { get => S.ScoreboardRefreshSeconds; set => Set(s => s.ScoreboardRefreshSeconds = value); }
    public bool SportsTab { get => S.SportsTab; set => Set(s => s.SportsTab = value); }
    public StartPlay PlayOnStart
    {
        get => !S.LastChannelOnStart ? StartPlay.Nothing : S.StartOnFirstFavourite ? StartPlay.FirstFavourite : StartPlay.LastChannel;
        set => Set(s => { s.LastChannelOnStart = value != StartPlay.Nothing; s.StartOnFirstFavourite = value == StartPlay.FirstFavourite; });
    }
    public bool RemoveTitlePrefixes { get => S.RemoveTitlePrefixes; set => Set(s => s.RemoveTitlePrefixes = value); }
    public bool BackGoesToLastChannel { get => S.BackGoesToLastChannel; set => Set(s => s.BackGoesToLastChannel = value); }
    public string VodAudioLanguage { get => S.VodAudioLanguage ?? ""; set => Set(s => s.VodAudioLanguage = value.Length == 0 ? null : value); }
    public bool ConfirmExit { get => S.ConfirmExit; set => Set(s => s.ConfirmExit = value); }
    public bool CheckForUpdates { get => S.CheckForUpdates; set => Set(s => s.CheckForUpdates = value); }
    public bool CloseToTray { get => S.CloseToTray; set => Set(s => s.CloseToTray = value); }
    public bool StopPlaybackInTray { get => S.StopPlaybackInTray; set => Set(s => s.StopPlaybackInTray = value); }
    public bool StartMaximised { get => S.StartMaximised; set => Set(s => s.StartMaximised = value); }
    public bool MinimiseOnPopOut { get => S.MinimiseOnPopOut; set => Set(s => s.MinimiseOnPopOut = value); }
    public bool StartMinimisedToTray { get => S.StartMinimisedToTray; set => Set(s => s.StartMinimisedToTray = value); }

    // ---- Playback ----
    public VideoAspect VideoAspect { get => S.VideoAspect; set => Set(s => s.VideoAspect = value); }
    public int AudioDelayMs { get => S.AudioDelayMs; set => Set(s => s.AudioDelayMs = value); }
    public int BufferSeconds { get => S.BufferSeconds; set => Set(s => s.BufferSeconds = value); }
    public bool HardwareDecoding { get => S.HardwareDecoding; set => Set(s => s.HardwareDecoding = value); }
    public bool SubtitlesOn { get => S.SubtitlesOn; set => Set(s => s.SubtitlesOn = value); }
    public string SubtitleLanguage { get => S.SubtitleLanguage ?? ""; set => Set(s => s.SubtitleLanguage = string.IsNullOrWhiteSpace(value) ? null : value.Trim()); }
    public bool CatchUpOn { get => S.CatchUpOn; set => Set(s => s.CatchUpOn = value); }
    public bool OkFullScreen { get => S.OkFullScreen; set => Set(s => s.OkFullScreen = value); }
    public bool AutoplayNext { get => S.AutoplayNext; set => Set(s => s.AutoplayNext = value); }
    public bool KeepPlayingVod { get => S.KeepPlayingVod; set => Set(s => s.KeepPlayingVod = value); }
    public bool MarkWatchedButtons { get => S.MarkWatchedButtons; set => Set(s => s.MarkWatchedButtons = value); }
    public bool TitlePageVideo { get => S.TitlePageVideo; set => Set(s => s.TitlePageVideo = value); }

    // ---- Channels and playlists ----
    public bool MergeChannels { get => S.MergeChannels; set { Set(s => s.MergeChannels = value); _ = ReapplyMergesAsync(); } }
    public bool MergeAcross { get => S.MergeAcross; set { Set(s => s.MergeAcross = value); _ = ReapplyMergesAsync(); } }
    public MergeBy MergeBy { get => S.MergeBy; set { Set(s => s.MergeBy = value); _ = ReapplyMergesAsync(); } }
    public bool RemoveNameSymbols { get => S.RemoveNameSymbols; set => Set(s => s.RemoveNameSymbols = value); }
    public bool CapitaliseNames { get => S.CapitaliseNames; set => Set(s => s.CapitaliseNames = value); }
    public bool HideHeaderChannels { get => S.HideHeaderChannels; set => Set(s => s.HideHeaderChannels = value); }
    public VodSort VodSort { get => S.VodSort; set => Set(s => s.VodSort = value); }
    public ChannelNameWidth NameWidth { get => S.NameWidth; set => Set(s => s.NameWidth = value); }
    public PosterSize PosterSize { get => S.PosterSize; set => Set(s => s.PosterSize = value); }
    public AnimationSpeed AnimationSpeed { get => S.AnimationSpeed; set => Set(s => s.AnimationSpeed = value); }
    public int PlaylistUpdateHours { get => S.PlaylistUpdateHours; set => Set(s => s.PlaylistUpdateHours = value); }

    // ---- Guide ----
    public int EpgUpdateIntervalHours { get => S.EpgUpdateIntervalHours; set => Set(s => s.EpgUpdateIntervalHours = value); }
    public int EpgDaysToKeep { get => S.EpgDaysToKeep; set => Set(s => s.EpgDaysToKeep = value); }
    public int EpgPastDays { get => S.EpgPastDays; set => Set(s => s.EpgPastDays = value); }
    public bool EpgUpdateOnStart { get => S.EpgUpdateOnStart; set => Set(s => s.EpgUpdateOnStart = value); }
    public bool BorrowSiblingGuide { get => S.BorrowSiblingGuide; set => Set(s => s.BorrowSiblingGuide = value); }
    public bool UseOpenSourceGuide { get => S.UseOpenSourceGuide; set { Set(s => s.UseOpenSourceGuide = value); if (value && GuideFiles.Count == 0) _ = LoadGuideFilesAsync(); } }
    public string LogoPackFolder { get => S.LogoPackFolder; set => Set(s => s.LogoPackFolder = value ?? ""); }
    public bool LogosFromPlaylist { get => S.LogoOrder.Contains(LogoKind.Playlist); set => SetLogo(LogoKind.Playlist, value); }
    public bool LogosFromOpenSource { get => S.LogoOrder.Contains(LogoKind.OpenSource); set => SetLogo(LogoKind.OpenSource, value); }
    private void SetLogo(LogoKind k, bool on, [CallerMemberName] string? name = null) =>
        Set(s => { s.LogoOrder.Remove(k); if (on) s.LogoOrder.Add(k); }, name);

    // ---- Recording ----
    public bool RecordButtons { get => S.RecordButtons; set => Set(s => s.RecordButtons = value); }
    public bool RecordingOn { get => S.RecordingOn; set => Set(s => s.RecordingOn = value); }
    public string RecordFolder => string.IsNullOrWhiteSpace(S.RecordFolder) ? AppPaths.DefaultRecordings : S.RecordFolder;
    public int StartEarlyMin { get => S.StartEarlyMin; set => Set(s => s.StartEarlyMin = value); }
    public int EndLateMin { get => S.EndLateMin; set => Set(s => s.EndLateMin = value); }
    public bool KeepAwake { get => S.KeepAwake; set => Set(s => s.KeepAwake = value); }

    // ---- Parental ----
    public int AgeLimit { get => S.AgeLimit; set => Locks(s => s.AgeLimit = value, value == S.AgeLimit); }
    public bool LockUnrated { get => S.LockUnrated; set => Locks(s => s.LockUnrated = value, value == S.LockUnrated); }
    /// <summary>The PIN to open Tellie at all. Turning it on without a PIN asks for one first.</summary>
    public bool LockApp
    {
        get => S.LockApp;
        set
        {
            if (value == S.LockApp) return;
            if (value && !HasPin) SetPin();
            if ((value && !HasPin) || !_parental.AllowChanges() || (value && !_parental.HasWord && !AskBackupWord())) { OnPropertyChanged(); return; }
            Set(s => s.LockApp = value);
        }
    }

    /// <summary>A change to what is locked, after the PIN.</summary>
    private void Locks(Action<AppSettings> change, bool same, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        if (same) return;
        if (!_parental.AllowChanges()) { OnPropertyChanged(name); return; }
        Set(change, name);
    }
    /// <summary>Turning it off asks for the PIN when there is one, so a child cannot undo it.</summary>
    public bool HideAdult
    {
        get => S.HideAdult;
        set
        {
            if (!value && S.HideAdult && !_parental.AllowChanges()) { OnPropertyChanged(); return; }
            Set(s => s.HideAdult = value);
            _providers.Invalidate(); _index.Invalidate(); _index.NotifyCatalogueChanged();
        }
    }
    public bool LockSettings { get => S.LockSettings; set => Locks(s => s.LockSettings = value, value == S.LockSettings); }
    public UnlockFor UnlockFor { get => S.UnlockFor; set => Locks(s => s.UnlockFor = value, value == S.UnlockFor); }
    public bool HasPin => !string.IsNullOrEmpty(S.PinHash);

    // ---- Sports ----
    public bool SpoilerFree { get => S.SpoilerFree; set => Set(s => s.SpoilerFree = value); }
    public bool SportsReminders { get => S.SportsReminders; set => Set(s => s.SportsReminders = value); }
    public bool AudioPassthrough { get => S.AudioPassthrough; set => Set(s => s.AudioPassthrough = value); }
    public bool FavouritesPerPlaylist { get => S.FavouritesPerPlaylist; set => Set(s => s.FavouritesPerPlaylist = value); }
    public bool ShowChannelCount { get => S.ShowChannelCount; set => Set(s => s.ShowChannelCount = value); }
    public bool ShowNavHints { get => S.ShowNavHints; set => Set(s => s.ShowNavHints = value); }
    public int SkipSeconds { get => Tellie.Core.Models.SkipSteps.Clamp(S.SkipSeconds); set => Set(s => s.SkipSeconds = value); }
    public int SkipSecondsCatchUp { get => Tellie.Core.Models.SkipSteps.For(S.SkipSecondsCatchUp, S.SkipSeconds); set => Set(s => s.SkipSecondsCatchUp = value); }
    public int SkipSecondsLive { get => Tellie.Core.Models.SkipSteps.For(S.SkipSecondsLive, S.SkipSeconds); set => Set(s => s.SkipSecondsLive = value); }
    public bool ShowRecentlyAdded { get => S.ShowRecentlyAdded; set => Set(s => s.ShowRecentlyAdded = value); }
    public bool HasTmdbKey => _tmdb.HasKey;
    /// <summary>Empty takes the key away.</summary>
    public void SetTmdbKey(string key) => _tmdb.SetKey(key);
    public bool TmdbRatings { get => S.TmdbRatings; set { Set(s => s.TmdbRatings = value); _tmdb.Kick(); } }
    public bool TmdbGenres { get => S.TmdbGenres; set { Set(s => s.TmdbGenres = value); _tmdb.Kick(); } }
    public bool TmdbTrending { get => S.TmdbTrending; set => Set(s => s.TmdbTrending = value); }
    public bool TmdbCast { get => S.TmdbCast; set => Set(s => s.TmdbCast = value); }
    public bool WrapChannelList { get => S.WrapChannelList; set => Set(s => s.WrapChannelList = value); }
    public bool HoldBackFullScreen { get => S.HoldBackFullScreen; set => Set(s => s.HoldBackFullScreen = value); }
    public bool ReminderSwitchesChannel { get => S.ReminderSwitchesChannel; set => Set(s => s.ReminderSwitchesChannel = value); }
    public int SportsReminderMinutes { get => S.SportsReminderMinutes; set => Set(s => s.SportsReminderMinutes = value); }
    private void OnLeagueToggled(SelectableItem i) => _store.Update(s => { s.SportsLeagues.Remove(i.Key); if (i.IsOn) s.SportsLeagues.Add(i.Key); });
    [RelayCommand] private void SaveTeams() { var t = TeamsText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList(); _store.Update(s => s.SportsTeams = t); _status.Info("Teams saved"); }

    // ---- Commands: guide and logos ----
    [RelayCommand]
    private async Task UpdateGuide()
    {
        GuideBusy = true; GuideStatus = "Updating…";
        void On(string t) => Ui.Post(() => GuideStatus = t);
        _epgSvc.Status += On;
        try
        {
            foreach (var p in await _providers.AllAsync()) await _epgSvc.EnsureSourcesAsync(p, await ExistingPlaylistGuidesAsync(p));
            await _epgSvc.RefreshAsync(force: true);
            GuideStatus = "Guide updated " + DateTime.Now.ToString("t");
            _index.Invalidate();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException) { GuideStatus = "Could not update: " + ex.Message; }
        finally { _epgSvc.Status -= On; GuideBusy = false; }
    }

    private async Task<IEnumerable<string>> ExistingPlaylistGuidesAsync(Provider p) =>
        (await _epg.GetSourcesAsync(p.Id)).Where(s => s.Origin == "PLAYLIST").Select(s => s.Url).ToList();

    [RelayCommand]
    private async Task LoadGuideFiles()
    {
        GuideStatus = "Reading the list of open-source guides…";
        var files = await _epgSvc.ListOpenSourceFilesAsync();
        GuideFiles.Clear();
        foreach (var f in files)
            GuideFiles.Add(new SelectableItem { Key = f, Name = f.Replace("epg_ripper_", "").Replace(".xml.gz", "").Replace('_', ' '), IsOn = S.OpenSourceGuideFiles.Contains(f), Changed = OnGuideFileToggled });
        GuideStatus = files.Count == 0 ? "Could not read the list. Check your internet connection." : $"{files.Count} guides available";
    }
    private Task LoadGuideFilesAsync() => LoadGuideFiles();
    private void OnGuideFileToggled(SelectableItem i) => _store.Update(s => { s.OpenSourceGuideFiles.Remove(i.Key); if (i.IsOn) s.OpenSourceGuideFiles.Add(i.Key); });

    [RelayCommand] private void ChooseLogoFolder() { var f = Dialogs.PickFolder("Folder with channel logo images"); if (f != null) LogoPackFolder = f; }
    [RelayCommand]
    private void TestReminder()
    {
        var team = S.SportsTeams.FirstOrDefault() ?? "Your team";
        _status.Reminder($"Test reminder: {team} v Opponents starts in {S.SportsReminderMinutes} min");
    }
    [RelayCommand] private void ClearLogoCache() { _logos.ClearCache(); _status.Info("Logo cache cleared"); }

    private readonly UserDataRepository _user;

    [RelayCommand]
    private async Task ClearContinueWatching()
    {
        if (!Dialogs.Confirm("Clear Continue Watching", "Forget where you got to in every part-watched film and episode? Finished ones stay marked as watched.", "Clear")) return;
        var n = await _user.ClearContinueWatchingAsync();
        _index.NotifyCatalogueChanged(); // the Movies and Series pages read their lists again
        _status.Info(n == 0 ? "Continue watching was already empty" : "Continue watching cleared");
    }

    [RelayCommand]
    private async Task ClearGuide()
    {
        if (!Dialogs.Confirm("Clear guide", "Remove all downloaded guide data? It will be downloaded again at the next update.", "Clear")) return;
        await _epg.ClearAllAsync(); GuideStatus = "Guide cleared";
    }

    // ---- Channels ----
    private async Task LoadHiddenAsync()
    {
        HiddenChannels.Clear();
        foreach (var c in (await _index.AllAsync()).Where(c => c.Hidden).OrderBy(c => c.DisplayName)) HiddenChannels.Add(new HiddenChannelItem(c));
    }

    [RelayCommand]
    private async Task Unhide(HiddenChannelItem? h)
    {
        if (h == null) return;
        h.Channel.Hidden = false; await _cat.UpdateChannelAsync(h.Channel); HiddenChannels.Remove(h); _index.Invalidate();
    }

    [RelayCommand] private async Task RefreshHidden() { _index.Invalidate(); await LoadHiddenAsync(); }

    public async Task LoadCategoryChoicesAsync()
    {
        Categories = await ChoicesAsync(Kind.Live);
        MovieCategories = await ChoicesAsync(Kind.Movie);
        SeriesCategories = await ChoicesAsync(Kind.Series);
    }

    private async Task<List<CategoryChoice>> ChoicesAsync(Kind kind) =>
        (await _cat.GetCategoriesAsync(null, kind, includeHidden: true))
            .Where(c => c.Count > 0).OrderBy(c => c.ProviderId).ThenBy(c => c.SortOrder)
            .Select(c => new CategoryChoice { Id = c.Id, Name = c.DisplayName, Count = c.Count, Shown = !c.Hidden, Locked = c.ParentalLock }).ToList();

    public async Task RenameCategoryAsync(CategoryChoice category)
    {
        if (await CategoryRename.AskAsync(category.Id, category.Name, _cat) is not { } name) return;
        category.Name = name;
        _categoriesChanged = true;
    }

    public async Task ShowCategoriesAsync(IEnumerable<CategoryChoice> categories, bool shown)
    {
        var changed = categories.Where(c => c.Shown != shown).ToList();
        if (changed.Count == 0) return;
        foreach (var c in changed) c.Shown = shown;
        await _cat.SetCategoriesHiddenAsync(changed.Select(c => c.Id).ToList(), !shown);
        _categoriesChanged = true;
    }

    private bool _categoriesChanged;

    /// <summary>Tells the other screens once, when the list is left: reloading them all after every switch is slow.</summary>
    public void ApplyCategoryChoices()
    {
        if (!_categoriesChanged) return;
        _categoriesChanged = false;
        _index.NotifyCatalogueChanged();
    }

    private async Task ReapplyMergesAsync()
    {
        try { foreach (var p in await _providers.AllAsync()) await _sync.ApplyMergesAsync(p); _index.Invalidate(); _status.Info("Channel merging updated. Reopen Live TV to see it."); }
        catch (Exception ex) { _log?.LogWarning(ex, "Merge update failed"); }
    }

    // ---- Recording ----
    [RelayCommand] private void ChooseRecordFolder() { var f = Dialogs.PickFolder("Where should recordings be saved?", RecordFolder); if (f != null) Set(s => s.RecordFolder = f, nameof(RecordFolder)); }

    // ---- Parental ----
    [RelayCommand]
    private void SetPin()
    {
        if (HasPin && !_parental.AllowChanges()) return;
        var a = Dialogs.Prompt("New PIN", "Choose a PIN of 4 to 8 digits.", "", secret: true);
        if (a == null) return;
        if (a.Length is < 4 or > 8 || !a.All(char.IsDigit)) { Dialogs.Message("PIN", "The PIN must be 4 to 8 digits."); return; }
        var b = Dialogs.Prompt("Confirm PIN", "Enter the PIN again.", "", secret: true);
        if (b != a) { Dialogs.Message("PIN", "The two PINs did not match. Nothing was changed."); return; }
        _parental.SetPin(a); ParentalEnabled = true; OnPropertyChanged(nameof(HasPin));
        AskBackupWord();
        _status.Info("Parental controls are on");
    }

    /// <summary>The way back in when the PIN is forgotten, as on Android. False when none was given.</summary>
    private bool AskBackupWord()
    {
        var word = Dialogs.Prompt("Backup word", "Choose a word that opens Tellie if you forget the PIN.", "");
        if (string.IsNullOrWhiteSpace(word)) return _parental.HasWord;
        _parental.SetWord(word);
        return true;
    }

    [RelayCommand]
    private void RemovePin()
    {
        if (!HasPin) return;
        if (!_parental.AllowChanges()) return;
        _parental.ClearPin(); ParentalEnabled = false; OnPropertyChanged(nameof(HasPin));
        _status.Info("Parental controls are off");
    }

    [RelayCommand] private void LockNow() { _parental.Lock(); _status.Info("Locked"); _parental.LockTheApp(); }

    /// <summary>The categories with their locks, once the PIN has been given; false when it was not.</summary>
    public async Task<bool> OpenLocksAsync()
    {
        if (!_parental.AllowChanges()) return false;
        await LoadCategoryChoicesAsync();
        return true;
    }

    public async Task LockCategoryAsync(CategoryChoice category, bool locked)
    {
        if (!_parental.AllowChanges()) return;
        await _parental.SetCategoryLockAsync(category.Id, locked);
        category.Locked = locked;
        _categoriesChanged = true;
    }

    // ---- Backup ----
    /// <summary>Asked for each time: off again once a backup is saved.</summary>
    [ObservableProperty] private bool _includeLogins;

    private const string HoldsLogins = " It holds your passwords in readable form, so keep it to yourself: anyone who gets the file can use your accounts.";

    [RelayCommand]
    private async Task Export()
    {
        var path = Dialogs.SaveFile("Save backup", "Tellie backup (*.tellie-backup.json)|*.tellie-backup.json|JSON (*.json)|*.json", $"Tellie-{DateTime.Now:yyyy-MM-dd}.tellie-backup.json");
        if (path == null) return;
        try
        {
            var logins = IncludeLogins;
            await _backup.SaveToFileAsync(path, includeLogins: logins);
            IncludeLogins = false;
            BackupStatus = "Saved " + path + (logins ? ". It contains your lists, settings and logins, but not your PIN." + HoldsLogins : ". It contains your lists and settings but no logins or PIN.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { BackupStatus = "Could not save: " + ex.Message; }
    }

    [RelayCommand]
    private async Task ExportAndroid()
    {
        var path = Dialogs.SaveFile("Save backup for Android TV", "Tellie backup (*.tellie-backup.json)|*.tellie-backup.json|JSON (*.json)|*.json", $"Tellie-Android-{DateTime.Now:yyyy-MM-dd}.tellie-backup.json");
        if (path == null) return;
        try
        {
            var logins = IncludeLogins;
            var left = await _backup.SaveForAndroidAsync(path, includeLogins: logins);
            IncludeLogins = false;
            BackupStatus = "Saved " + path + ". Restore it in the Android app under Settings, Backup. It has your playlists, categories, favourites, groups and watch progress"
                + (logins ? " and logins" : ", but no logins") + ", and no settings, so the Android box keeps its own." + (logins ? HoldsLogins : "")
                + (left.Count > 0 ? " Left out, as Android cannot use them: " + string.Join(", ", left) + "." : "");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { BackupStatus = "Could not save: " + ex.Message; }
    }

    [RelayCommand]
    private async Task Import()
    {
        if (!_parental.AllowChanges()) return; // a backup could bring back looser settings
        var path = Dialogs.OpenFile("Choose a backup", "Tellie backup (*.json)|*.json|All files|*.*");
        if (path == null) return;
        BackupFile file;
        var fromAndroid = false; var notUsed = new List<string>();
        try
        {
            var text = await File.ReadAllTextAsync(path);
            if (Core.Sync.SyncConverter.IsAndroidBackup(text))
            {
                // An Android backup: its playlists come across, its settings do not (they would not fit, and must not replace these).
                var got = Core.Sync.SyncConverter.FromAndroidBackup(text);
                file = new BackupFile { Playlists = got.Playlists.Select(p => p.Playlist).ToList() };
                notUsed = got.Skipped; fromAndroid = true;
            }
            else file = BackupFile.Decode(text);
        }
        catch (Exception ex) when (ex is BackupException or IOException) { BackupStatus = "That file cannot be restored: " + ex.Message; return; }
        if (!Dialogs.Confirm("Restore backup", $"This backup has {file.Playlists.Count} playlist(s){(fromAndroid ? ", made by the Android app" : "")}. Restoring adds them{(fromAndroid ? " and leaves your settings as they are" : " and applies the settings")}. {(file.Playlists.Any(p => p.NeedsLogin && !p.HasLogin) ? "It asks for the logins that are not in the file." : "It uses the logins saved in the file.")} Continue?", "Restore")) return;

        var restored = 0;
        var done = new List<(BPlaylist, long)>();
        foreach (var b in file.Playlists)
        {
            string? user = b.Username, pass = b.Password;
            if (b.NeedsLogin && !b.HasLogin)
            {
                var portal = b.Type == "Stalker";
                user = Dialogs.Prompt($"Login for \"{b.Name}\"", portal ? "MAC address of your box (leave empty to skip this portal)" : "Username (leave empty to skip this playlist)", "");
                if (string.IsNullOrWhiteSpace(user)) continue;
                pass = portal ? "" : Dialogs.Prompt($"Login for \"{b.Name}\"", "Password", "", secret: true) ?? "";
            }
            try
            {
                BackupStatus = $"Restoring {b.Name}…";
                if (b.Type is "Jellyfin" or "Emby" && !b.HasLogin) // a saved one is the sign-in token already
                {
                    // Only the sign-in token is kept, so the typed password is traded for one here and not stored.
                    var client = StreamLinks.MediaClient(_http, b.Url, b.Type == "Emby");
                    b.Url = (await client.ResolveAsync()).Base;
                    var session = await client.SignInAsync(user!.Trim(), pass!);
                    user = session.UserId; pass = session.Token;
                }
                var id = await _backup.CreateProviderAsync(b, user, pass);
                await _sync.SyncAsync(id);
                await _backup.ApplyUserDataAsync(id, b);
                done.Add((b, id));
                restored++;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or Core.Xtream.XtreamAuthException or IOException)
            { BackupStatus = $"{b.Name} could not be loaded: {ex.Message}"; _status.Error($"{b.Name}: {ex.Message}"); }
        }
        await _backup.ApplyOtherPlaylistsAsync(done);
        if (!fromAndroid) ApplyBackupSettings(file.Settings);
        _providers.Invalidate(); _index.Invalidate(); _parental.InvalidateLocks(); _index.NotifyCatalogueChanged();
        BackupStatus = $"Restored {restored} of {file.Playlists.Count} playlist(s){(fromAndroid ? "." : " and the settings.")}" + (notUsed.Count > 0 ? $" Not used here: {string.Join(", ", notUsed)}." : "");
        _status.Info(BackupStatus);
    }

    /// <summary>Copies every setting except the ones that belong to this PC or must stay private (PIN, last channel).</summary>
    private void ApplyBackupSettings(AppSettings from)
    {
        var skip = new HashSet<string> { nameof(AppSettings.PinHash), nameof(AppSettings.WordHash), nameof(AppSettings.ParentalOn), nameof(AppSettings.LastLiveChannelId), nameof(AppSettings.ShownPlaylistId), nameof(AppSettings.RecordFolder), nameof(AppSettings.TmdbKey) };
        _store.Update(to =>
        {
            foreach (var p in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (p.CanRead && p.CanWrite && !skip.Contains(p.Name)) p.SetValue(to, p.GetValue(from));
        });
    }

    [RelayCommand] private void OpenLogs() { Directory.CreateDirectory(LogFolder); OpenFolder(LogFolder); }
    [RelayCommand] private void OpenData() { Directory.CreateDirectory(DataFolder); OpenFolder(DataFolder); }

    private void OpenFolder(string path)
    {
        try { Process.Start(OperatingSystem.IsWindows() ? new ProcessStartInfo("explorer.exe", $"\"{path}\"") : new ProcessStartInfo("xdg-open", $"\"{path}\"") { UseShellExecute = false }); }
        catch (Exception ex) { _status.Error("Could not open the folder: " + ex.Message); }
    }
}
