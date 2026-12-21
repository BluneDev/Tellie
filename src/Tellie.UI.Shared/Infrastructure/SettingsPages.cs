using Tellie.App.ViewModels;

namespace Tellie.App.Infrastructure;

public enum SettingKind { Toggle, Choice, Number, Action }

/// <summary>One row of a settings page: what it is called and which <c>SettingsViewModel</c> property it reads and writes.</summary>
public sealed record SettingRow(SettingKind Kind, string Label, string Property, string? Note = null, int Min = 0, int Max = 0, int Step = 1, string Unit = "", IReadOnlyList<string>? Options = null)
{
    /// <summary>The value after one step (-1 or +1), held within the limits.</summary>
    public int Next(int value, int direction) => Math.Clamp(value + direction * Step, Min, Max);

    /// <summary>The next of a list of values, round the ends.</summary>
    public static object NextChoice(IReadOnlyList<object> values, object current, int direction)
    {
        var i = values.ToList().FindIndex(v => Equals(v, current));
        return values[((i < 0 ? 0 : i) + direction + values.Count) % values.Count];
    }
}

public sealed record SettingGroup(string Key, string Title, IReadOnlyList<SettingRow> Rows);

/// <summary>The settings groups and their rows, as data, so each head builds its screen from the same list.</summary>
public static class SettingsPages
{
    private static SettingRow T(string label, string property, string? note = null) => new(SettingKind.Toggle, label, property, note);
    private static SettingRow C(string label, string property, string? note = null) => new(SettingKind.Choice, label, property, note);
    private static SettingRow A(string label, string command, string? note = null) => new(SettingKind.Action, label, command, note);
    private static SettingRow O(string label, string property, string[] options, string? note = null) => new(SettingKind.Choice, label, property, note, Options: options);
    private static SettingRow N(string label, string property, int min, int max, int step, string unit = "", string? note = null) => new(SettingKind.Number, label, property, note, min, max, step, unit);

    public static readonly IReadOnlyList<SettingGroup> Groups = new SettingGroup[]
    {
        new("playlists", "Playlists", Array.Empty<SettingRow>()),
        new("channels", "Channels", new[]
        {
            T("Logos from the playlist", nameof(SettingsViewModel.LogosFromPlaylist), "Use the picture your provider sends"),
            T("Open-source logos", nameof(SettingsViewModel.LogosFromOpenSource), "A free logo set where a channel matches"),
            A("Your logo folder…", nameof(SettingsViewModel.ChooseLogoFolderCommand), "Images named like your channels"),
            A("Clear the logo cache", nameof(SettingsViewModel.ClearLogoCacheCommand), "Fetch the pictures again"),
            T("Merge across playlists", nameof(SettingsViewModel.MergeAcross), "Treat the same channel in two playlists as one"),
            C("Which copy plays first", nameof(SettingsViewModel.MergeBy), "When a channel has several copies"),
        }),
        new("live", "Live TV", new[]
        {
            T("Channel numbers", nameof(Tellie.App.ViewModels.SettingsViewModel.ShowChannelNumbers)),
            T("Channel counts in the category list", nameof(Tellie.App.ViewModels.SettingsViewModel.ShowChannelCount)),
            T("Key hints on screen", nameof(Tellie.App.ViewModels.SettingsViewModel.ShowNavHints)),
            T("Wrap round the channel list", nameof(Tellie.App.ViewModels.SettingsViewModel.WrapChannelList)),
            T("Recently watched category", nameof(Tellie.App.ViewModels.SettingsViewModel.ShowRecent)),
            T("Separate favourites for each playlist", nameof(Tellie.App.ViewModels.SettingsViewModel.FavouritesPerPlaylist)),
            T("OK opens the channel full screen", nameof(Tellie.App.ViewModels.SettingsViewModel.OkFullScreen)),
            T("Play the last channel on start", nameof(Tellie.App.ViewModels.SettingsViewModel.LastChannelOnStart)),
            T("Catch-up", nameof(Tellie.App.ViewModels.SettingsViewModel.CatchUpOn)),
            T("Merge duplicate channels", nameof(Tellie.App.ViewModels.SettingsViewModel.MergeChannels)),
            T("Remove symbols from channel names", nameof(Tellie.App.ViewModels.SettingsViewModel.RemoveNameSymbols)),
            T("Hide header channels", nameof(Tellie.App.ViewModels.SettingsViewModel.HideHeaderChannels)),
        }),
        new("guide", "TV Guide", new[]
        {
            N("Update the playlists every", nameof(Tellie.App.ViewModels.SettingsViewModel.PlaylistUpdateHours), 1, 168, 1, " h"),
            N("Update the guide every", nameof(Tellie.App.ViewModels.SettingsViewModel.EpgUpdateIntervalHours), 1, 168, 1, " h"),
            N("Days of guide to keep", nameof(Tellie.App.ViewModels.SettingsViewModel.EpgDaysToKeep), 1, 14, 1, " days"),
            N("Days of past guide", nameof(Tellie.App.ViewModels.SettingsViewModel.EpgPastDays), 0, 14, 1, " days"),
            T("Update the guide when Tellie starts", nameof(Tellie.App.ViewModels.SettingsViewModel.EpgUpdateOnStart)),
            T("Borrow a sibling channel's guide", nameof(Tellie.App.ViewModels.SettingsViewModel.BorrowSiblingGuide)),
            T("A reminder switches to the channel", nameof(Tellie.App.ViewModels.SettingsViewModel.ReminderSwitchesChannel)),
        }),
        new("vod", "Movies & Series", new[]
        {
            T("Play the next episode automatically", nameof(Tellie.App.ViewModels.SettingsViewModel.AutoplayNext)),
            C("Sort by", nameof(Tellie.App.ViewModels.SettingsViewModel.VodSort)),
            C("Poster size", nameof(Tellie.App.ViewModels.SettingsViewModel.PosterSize)),
            T("Recently added row", nameof(Tellie.App.ViewModels.SettingsViewModel.ShowRecentlyAdded)),
            T("Subtitles on", nameof(Tellie.App.ViewModels.SettingsViewModel.SubtitlesOn)),
        }),
        new("sports", "SportsHub", new[]
        {
            T("Show the SportsHub tab", nameof(SettingsViewModel.SportsTab)),
            T("Spoiler-free", nameof(SettingsViewModel.SpoilerFree), "Hide scores until you ask"),
            T("Game reminders", nameof(SettingsViewModel.SportsReminders), "Remind me before my teams play"),
            N("Remind me", nameof(SettingsViewModel.SportsReminderMinutes), 5, 60, 5, " min before"),
            A("Send a test reminder", nameof(SettingsViewModel.TestReminderCommand), "Shows one now, so you know what to look for"),
        }),
        new("recording", "Recording", new[]
        {
            T("Recording", nameof(Tellie.App.ViewModels.SettingsViewModel.RecordingOn)),
            N("Start early by", nameof(Tellie.App.ViewModels.SettingsViewModel.StartEarlyMin), 0, 30, 1, " min"),
            N("End late by", nameof(Tellie.App.ViewModels.SettingsViewModel.EndLateMin), 0, 60, 1, " min"),
            T("Keep the computer awake while recording", nameof(Tellie.App.ViewModels.SettingsViewModel.KeepAwake)),
            A("Recordings folder…", nameof(SettingsViewModel.ChooseRecordFolderCommand)),
        }),
        new("picture", "Picture & Sound", new[]
        {
            C("Picture shape", nameof(Tellie.App.ViewModels.SettingsViewModel.VideoAspect)),
            N("Audio delay", nameof(Tellie.App.ViewModels.SettingsViewModel.AudioDelayMs), -2000, 2000, 50, " ms"),
            N("Buffer", nameof(Tellie.App.ViewModels.SettingsViewModel.BufferSeconds), 0, 30, 1, " s", "0 uses the default"),
            T("Hardware decoding", nameof(Tellie.App.ViewModels.SettingsViewModel.HardwareDecoding)),
            T("Dolby and DTS passthrough", nameof(Tellie.App.ViewModels.SettingsViewModel.AudioPassthrough)),
            N("Skip step", nameof(Tellie.App.ViewModels.SettingsViewModel.SkipSeconds), 5, 120, 5, " s"),
        }),
        new("appearance", "Appearance", new[]
        {
            C("Accent colour", nameof(Tellie.App.ViewModels.SettingsViewModel.ThemeColour)),
            T("Dark version", nameof(Tellie.App.ViewModels.SettingsViewModel.ThemeDark)),
            T("Clock", nameof(Tellie.App.ViewModels.SettingsViewModel.ShowClock)),
            T("24-hour clock", nameof(Tellie.App.ViewModels.SettingsViewModel.Clock24h)),
            N("Interface size", nameof(Tellie.App.ViewModels.SettingsViewModel.InterfaceSizePercent), 70, 150, 5, "%"),
        }),
        new("parental", "Parental Controls", new[]
        {
            A("Set or change the PIN", nameof(SettingsViewModel.SetPinCommand), "A PIN of 4 to 8 digits; it is never put in a backup"),
            A("Turn the PIN off", nameof(SettingsViewModel.RemovePinCommand)),
            A("Lock now", nameof(SettingsViewModel.LockNowCommand), "Ask for the PIN again straight away"),
            C("Stay unlocked", nameof(SettingsViewModel.UnlockFor), "After entering the PIN"),
            N("Age limit", nameof(SettingsViewModel.AgeLimit), 0, 21, 1, "", "Programmes rated at or above this need the PIN; 0 is off"),
            T("Lock unrated programmes", nameof(SettingsViewModel.LockUnrated)),
            T("Lock settings", nameof(SettingsViewModel.LockSettings), "Ask for the PIN to open this screen"),
            T("Hide adult content", nameof(SettingsViewModel.HideAdult), "Goes by names, so a few may slip through"),
            A("Clear Continue watching", nameof(SettingsViewModel.ClearContinueWatchingCommand)),
        }),
        new("app", "App", new[]
        {
            T("Ask before quitting", nameof(Tellie.App.ViewModels.SettingsViewModel.ConfirmExit)),
            T("Start maximised", nameof(Tellie.App.ViewModels.SettingsViewModel.StartMaximised)),
        }),
        new("backup", "Backup", new[]
        {
            A("Save a backup", nameof(SettingsViewModel.ExportCommand), "Playlists (no logins), categories, favourites, progress and settings. Never your PIN"),
            A("Save a backup for Android TV", nameof(SettingsViewModel.ExportAndroidCommand), "The format the Android app restores"),
            A("Restore from a backup", nameof(SettingsViewModel.ImportCommand), "You type the logins again"),
        }),
    };
}
