using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tellie.Core.Settings;

public enum ThemeId
{
    CelestialGlass, CelestialQ, CelestialPlus, CelestialRetro, TvFriend, Teletext, LiquidGlass, Xcube360, Gamestation,
    Green, Red, Black, White, Purple, Slate,
}

public enum ThemeColour { Default, Purple, Teal, Green, Red, Graphite, Custom }
public enum ChannelNameWidth { Small, Medium, Large, XLarge }
public enum VideoAspect { Auto, Wide16x9, Standard4x3, Fill }
public enum LogoKind { Playlist, OpenSource, Pack, Epg }
public enum GuideKind { Playlist, User, OpenSource }
public enum VodSort { Playlist, Az, Added, Rating, Year }
public enum MergeBy { Resolution, Latency }
public enum UnlockFor { App, Hour, Always }
/// <summary>Where the time sits while a channel plays full screen.</summary>
public enum PlayerClockCorner { BottomRight, TopRight, TopLeft }

/// <summary>
/// App-wide settings, a Windows subset of the original's ~150 keys (see docs/feature-spec.md section 6).
/// Stored as JSON next to the database. Secrets (PIN, SMB, API keys) are never part of this class's backup.
/// </summary>
public sealed class AppSettings
{
    // Look
    public ThemeId Theme { get; set; } = ThemeId.Purple;
    public ThemeColour ThemeColour { get; set; } = ThemeColour.Default;
    /// <summary>Off: the purple logo with every theme, in the menus and the opening animation.</summary>
    public bool LogoMatchesTheme { get; set; } = true;
    /// <summary>The theme whose logo is shown.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ThemeId LogoTheme => LogoMatchesTheme ? Theme : ThemeId.Purple;
    public bool ThemeDark { get; set; }
    /// <summary>accent,background,text,accentText as RRGGBB, any may be empty.</summary>
    public string CustomColours { get; set; } = "";
    public int GuideRows { get; set; } = 7;
    public bool ShowChannelNumbers { get; set; } = true;
    /// <summary>Channels are numbered by their place in the list shown (1, 2, 3…), and the number keys follow that.</summary>
    public bool NumberPerCategory { get; set; }
    /// <summary>How much of the guide the channel names get.</summary>
    public ChannelNameWidth NameWidth { get; set; } = ChannelNameWidth.Medium;
    public bool MarkPlaying { get; set; }
    public bool Clock24h { get; set; } = true;
    public bool ShowClock { get; set; } = true;
    public PlayerClockCorner PlayerClockCorner { get; set; } = PlayerClockCorner.BottomRight;
    /// <summary>How big text and buttons are, as a percentage of the normal size. See <see cref="InterfaceScale"/>.</summary>
    public int InterfaceSizePercent { get; set; } = 100;
    /// <summary>The multiplier for <see cref="InterfaceSizePercent"/>, kept to a range the screens can still lay out in.</summary>
    public double InterfaceScale => Math.Clamp(InterfaceSizePercent, 50, 115) / 100.0;
    /// <summary>The Alternative UI: a menu that slides out from the left, a rounded picture and a simpler guide.</summary>
    public bool ModernLayout { get; set; }
    /// <summary>Where the small pop-out window was left, so it opens there again (null: not moved yet).</summary>
    public double? PopOutLeft { get; set; }
    public double? PopOutTop { get; set; }
    public double? PopOutWidth { get; set; }
    public double? PopOutHeight { get; set; }
    /// <summary>The Settings button moves from the top (or side) menu into the Live guide's category list, which the logo opens.</summary>
    public bool SettingsInCategoryList { get; set; }

    // Behaviour
    public bool LastChannelOnStart { get; set; } = true;

    /// <summary>The one playlist Live TV, Movies and Series list; null for all of them. An id of this PC's database.</summary>
    public long? ShownPlaylistId { get; set; }
    public long? LastLiveChannelId { get; set; }
    /// <summary>With <see cref="LastChannelOnStart"/>: open on the first favourite instead of the last channel. Saved under a
    /// newer name, so the "false" every install wrote while the last channel was the default does not keep it off.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("StartOnFavourite")]
    public bool StartOnFirstFavourite { get; set; } = true;
    /// <summary>In full screen Live TV, Back swaps between the last two channels.</summary>
    public bool BackGoesToLastChannel { get; set; }
    /// <summary>Sound language for films and series (a code from <see cref="AudioLanguages"/>); null = the file's own.</summary>
    public string? VodAudioLanguage { get; set; }
    public bool ConfirmExit { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    public bool OkFullScreen { get; set; }
    public bool VodTabs { get; set; } = true;
    public bool SportsTab { get; set; } = true;
    /// <summary>With more than one playlist, a Favourites category for each playlist beside the one for all of them.</summary>
    public bool FavouritesPerPlaylist { get; set; }
    /// <summary>The number of channels beside each category in the guide's category list.</summary>
    public bool ShowChannelCount { get; set; } = true;
    /// <summary>The line of key hints under the guide ("Hold left for categories...").</summary>
    public bool ShowNavHints { get; set; } = true;
    /// <summary>Seconds the skip buttons and Left/Right jump (5, 10, 15, 30 or 60).</summary>
    public int SkipSeconds { get; set; } = 10;
    /// <summary>The same for catch-up and for paused live TV; 0 = as for films.</summary>
    public int SkipSecondsCatchUp { get; set; }
    public int SkipSecondsLive { get; set; }
    /// <summary>Down on the last channel of the guide goes to the first (and the reverse when Up is held).</summary>
    public bool WrapChannelList { get; set; } = true;
    /// <summary>Holding Back in the guide opens the channel that is playing full screen.</summary>
    public bool HoldBackFullScreen { get; set; }
    /// <summary>A programme reminder also changes to its channel when the programme starts.</summary>
    public bool ReminderSwitchesChannel { get; set; }
    public bool StartMinimisedToTray { get; set; }
    public bool StartMaximised { get; set; } = true; // the window, not full screen
    public bool MinimiseOnPopOut { get; set; } = true;
    /// <summary>Closing the window only puts Tellie away (for reminders and recordings). Off for a new install: people expect the X to quit.</summary>
    public bool CloseToTray { get; set; }
    /// <summary>The one-time note that Tellie is still running after the window is closed has been shown.</summary>
    public bool TrayHintShown { get; set; }
    public bool StopPlaybackInTray { get; set; } = true;
    public bool ShowRecent { get; set; } = true;
    /// <summary>The Home page: the first tab, and where the app opens unless it goes back to the last channel. Off until asked
    /// for; saved under a newer name, so settings written while it was on by default do not keep it on.</summary>
    [System.Text.Json.Serialization.JsonPropertyName("HomePageOn")]
    public bool HomePage { get; set; }
    /// <summary>The Home page's rows in the order wanted (see <see cref="HomeRows"/>), and those switched off.</summary>
    public List<string> HomeRowOrder { get; set; } = new();
    public List<string> HiddenHomeRows { get; set; } = new();
    /// <summary>Tabs taken off the top menu, by key ("movies"). Tabs can no longer be renamed; old names are only carried.</summary>
    public List<string> HiddenTabs { get; set; } = new();
    public Dictionary<string, string> TabNames { get; set; } = new();
    public bool TabShown(string key) => key switch { "live" or "settings" => true, "home" => HomePage, _ => !HiddenTabs.Contains(key) };
    /// <summary>All sports, All news and so on in the guide, picked from category names.</summary>
    public bool AutoGuideCategories { get; set; } = true;
    /// <summary>Movies and Series show a row of what was added to the playlists last.</summary>
    public bool ShowRecentlyAdded { get; set; } = true;
    /// <summary>The user's own TMDB key, protected as logins are; never written to backups.</summary>
    public string? TmdbKey { get; set; }
    public bool TmdbRatings { get; set; }
    /// <summary>Genre categories on Movies and Series, from TMDB.</summary>
    public bool TmdbGenres { get; set; }
    public bool TmdbTrending { get; set; } = true;
    /// <summary>Photos and roles of a film's cast on its page, once there is a key.</summary>
    public bool TmdbCast { get; set; } = true;
    /// <summary>The row of recently watched channels over the picture while live TV plays.</summary>
    public bool PlayerRecent { get; set; } = true;

    // Guide
    public int EpgUpdateIntervalHours { get; set; } = 12;
    public bool EpgUpdateOnStart { get; set; } = true;
    public int EpgDaysToKeep { get; set; } = 7;
    public int EpgPastDays { get; set; } = 1;
    public List<GuideKind> GuideOrder { get; set; } = new() { GuideKind.Playlist, GuideKind.User, GuideKind.OpenSource };
    public List<LogoKind> LogoOrder { get; set; } = new() { LogoKind.Playlist, LogoKind.OpenSource };
    public bool BorrowSiblingGuide { get; set; } = true;
    public bool UseOpenSourceGuide { get; set; }
    public List<string> OpenSourceGuideFiles { get; set; } = new();
    public string LogoPackFolder { get; set; } = "";

    // Channels
    public bool MergeChannels { get; set; }
    public bool MergeAcross { get; set; }
    public MergeBy MergeBy { get; set; } = MergeBy.Resolution;
    /// <summary>Merged channels' sources seen to run at about 50 frames a second, learned while watching.</summary>
    public List<long> SmoothSources { get; set; } = new();
    public bool RemoveNameSymbols { get; set; }
    /// <summary>Hide tags such as "TOP -" or "UK:" at the start of film and series titles.</summary>
    public bool RemoveTitlePrefixes { get; set; }
    /// <summary>Show channel names written all in capitals in ordinary case.</summary>
    public bool CapitaliseNames { get; set; }
    public bool HideHeaderChannels { get; set; }
    public VodSort VodSort { get; set; } = VodSort.Playlist;
    public PosterSize PosterSize { get; set; } = PosterSize.Large;
    public int PlaylistUpdateHours { get; set; } = 24;

    // Playback
    public VideoAspect VideoAspect { get; set; } = VideoAspect.Auto;
    public int AudioDelayMs { get; set; }
    /// <summary>Dolby and DTS go out undecoded, for a receiver or soundbar that decodes them. Takes effect when Tellie starts.</summary>
    public bool AudioPassthrough { get; set; }
    public int BufferSeconds { get; set; }
    public bool SubtitlesOn { get; set; }
    public string? SubtitleLanguage { get; set; }
    public bool HardwareDecoding { get; set; } = true;
    public bool CatchUpOn { get; set; } = true;
    public int Volume { get; set; } = 100;
    public bool AutoplayNext { get; set; } = true;
    /// <summary>Leaving the player keeps a film or episode playing, as it does live TV.</summary>
    public bool KeepPlayingVod { get; set; } = true;
    /// <summary>"Mark watched" on films and episodes. What is watched to the end is marked without it.</summary>
    public bool MarkWatchedButtons { get; set; }
    /// <summary>On a film's or series' own page, show what is still playing in place of the cover art. It is heard either way.</summary>
    public bool TitlePageVideo { get; set; }
    /// <summary>How long pages, panels and pictures take to fade and slide.</summary>
    public AnimationSpeed AnimationSpeed { get; set; } = AnimationSpeed.Long;
    /// <summary>The animation shown while the app opens.</summary>
    public OpeningStyle OpeningStyle { get; set; } = OpeningStyle.SwitchOn;
    /// <summary>Whether a sound is heard with the opening animation, and which.</summary>
    public bool OpeningSoundOn { get; set; }
    public OpeningSound OpeningTune { get; set; } = OpeningSound.Swell;

    // Recording
    public bool RecordingOn { get; set; } = true;
    /// <summary>The Record button in the player. Off: recording from the guide still works.</summary>
    public bool RecordButtons { get; set; } = true;
    public string RecordFolder { get; set; } = "";
    public int StartEarlyMin { get; set; } = 2;
    public int EndLateMin { get; set; } = 5;
    public bool KeepAwake { get; set; } = true;

    // SportsHub
    public List<string> SportsLeagues { get; set; } = new() { "soccer/eng.1", "soccer/uefa.champions" };
    /// <summary>The order the competitions were dragged into, by key. Competitions not named here follow, followed ones first.</summary>
    public List<string> SportsLeagueOrder { get; set; } = new();
    public List<string> SportsTeams { get; set; } = new();
    /// <summary>Where each team followed from a search plays, by the team's name.</summary>
    public Dictionary<string, Sports.TeamRef> SportsTeamRefs { get; set; } = new();
    public bool SpoilerFree { get; set; }
    public bool SportsReminders { get; set; }
    // Scoreboard: scores and a small league table beside the picture, from the soccer-ball button in the player.
    public bool ScoreboardButton { get; set; } = true;
    /// <summary>Whether it is showing now; remembered so it is there next time.</summary>
    public bool ScoreboardOn { get; set; }
    /// <summary>"Right" or "Left".</summary>
    public string ScoreboardSide { get; set; } = "Right";
    /// <summary>"Top", "Middle" or "Lower": where the panel sits down the side.</summary>
    public string ScoreboardHeight { get; set; } = "Lower";
    /// <summary>"Both", "Scores" or "Table".</summary>
    public string ScoreboardShow { get; set; } = "Both";
    /// <summary>The league to show, or empty for the league of the game on this channel (else the first favourite competition).</summary>
    public string ScoreboardLeague { get; set; } = "";
    public bool ScoreboardOtherLeagues { get; set; } = true;
    public int ScoreboardRows { get; set; } = 10;
    /// <summary>The table as the games in progress would leave it, rather than the official one, which only changes when games end.</summary>
    public bool ScoreboardLiveTable { get; set; } = true;
    /// <summary>How big the panel is, as a percentage: 70 to 150, small by default.</summary>
    public int ScoreboardSizePercent { get; set; } = 85;
    public double ScoreboardScale => Math.Clamp(ScoreboardSizePercent, 70, 150) / 100.0;
    /// <summary>How solid the panel is, 20 to 100 (percent): low lets the picture show through.</summary>
    public int ScoreboardOpacity { get; set; } = 55;
    public int ScoreboardRefreshSeconds { get; set; } = 60;
    public int SportsReminderMinutes { get; set; } = 15; // before kick-off

    // Parental. PinHash / WordHash are hashes, never the PIN itself, and are not written to backups.
    public bool ParentalOn { get; set; }
    public string? PinHash { get; set; }
    public string? WordHash { get; set; }
    public int AgeLimit { get; set; } = 12;
    public bool LockUnrated { get; set; }
    /// <summary>Leave adult (XXX) categories and titles out of Movies, Series, the category lists and search.</summary>
    public bool HideAdult { get; set; }
    public bool LockSettings { get; set; }
    /// <summary>Ask for the PIN to open the app at all. Off: only what has been chosen is locked.</summary>
    public bool LockApp { get; set; }
    public UnlockFor UnlockFor { get; set; } = UnlockFor.App;

    /// <summary>Clamps values to the ranges the UI offers, so a hand-edited file cannot break the app.</summary>
    public AppSettings Clamped()
    {
        EpgUpdateIntervalHours = new[] { 0, 6, 12, 24, 48, 72 }.Contains(EpgUpdateIntervalHours) ? EpgUpdateIntervalHours : 12;
        PlaylistUpdateHours = new[] { 0, 6, 12, 24, 48, 72, 168 }.Contains(PlaylistUpdateHours) ? PlaylistUpdateHours : 24;
        EpgDaysToKeep = Math.Clamp(EpgDaysToKeep, 1, 14);
        EpgPastDays = Math.Clamp(EpgPastDays, 0, 7);
        GuideRows = Math.Clamp(GuideRows, 4, 20);
        StartEarlyMin = Math.Clamp(StartEarlyMin, 0, 30);
        EndLateMin = Math.Clamp(EndLateMin, 0, 60);
        AudioDelayMs = Math.Clamp(AudioDelayMs, -1000, 1000);
        BufferSeconds = Math.Clamp(BufferSeconds, 0, 60);
        Volume = Math.Clamp(Volume, 0, 150); // above 100 boosts quiet channels
        AgeLimit = Math.Clamp(AgeLimit, 0, 21);
        return this;
    }

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, Json), Json)!;
}

public enum AnimationSpeed { Short, Medium, Long, VeryLong }

/// <summary>The Android app's choices, under its names, so a backup made there reads here.</summary>
public enum OpeningStyle
{
    [System.Text.Json.Serialization.JsonStringEnumMemberName("SWITCH_ON")] SwitchOn,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("BROADCAST")] Broadcast,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("COMET")] Comet,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("NEON")] Neon,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("SPARK")] Spark,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("MOSAIC")] Mosaic,
}

/// <summary>The sounds for the opening animation, under the Android app's names.</summary>
public enum OpeningSound
{
    [System.Text.Json.Serialization.JsonStringEnumMemberName("SWELL")] Swell,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("MARIMBA")] Marimba,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("SPARKLE")] Sparkle,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("WHOOSH")] Whoosh,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("SWITCH_ON")] SwitchOn,
    [System.Text.Json.Serialization.JsonStringEnumMemberName("OLD_TV")] OldTv,
}

public static class AnimationTimes
{
    public static int Of(AnimationSpeed speed) => speed switch
    {
        AnimationSpeed.Short => 420, AnimationSpeed.Medium => 560, AnimationSpeed.VeryLong => 1000, _ => 750,
    };
}

/// <summary>Reads and writes settings.json atomically.</summary>
public sealed class SettingsStore
{
    private readonly string _path;
    private readonly object _gate = new();
    public AppSettings Current { get; private set; } = new();
    public event Action<AppSettings>? Changed;

    public SettingsStore(string path)
    {
        _path = path;
        Load();
        Channels.NameCase.On = Current.CapitaliseNames;
        Channels.VodTitles.Tidy = Current.RemoveTitlePrefixes;
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_path))
                Current = (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), AppSettings.Json) ?? new()).Clamped();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // A corrupt file is kept for inspection and replaced by defaults.
            try { File.Move(_path, _path + ".bad", overwrite: true); } catch (IOException) { }
            Current = new AppSettings();
        }
    }

    public void Update(Action<AppSettings> change)
    {
        lock (_gate)
        {
            var next = Current.Clone();
            change(next);
            Current = next.Clamped();
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, AppSettings.Json));
            File.Move(tmp, _path, overwrite: true);
        }
        Channels.NameCase.On = Current.CapitaliseNames;
        Channels.VodTitles.Tidy = Current.RemoveTitlePrefixes;
        Changed?.Invoke(Current);
    }
}
