namespace Tellie.App.Infrastructure;

public enum SettingKind { Toggle, Choice, Number }

/// <summary>One row of a settings page: what it is called and which <c>SettingsViewModel</c> property it reads and writes.</summary>
public sealed record SettingRow(SettingKind Kind, string Label, string Property, string? Note = null, int Min = 0, int Max = 0, int Step = 1, string Unit = "")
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
    private static SettingRow N(string label, string property, int min, int max, int step, string unit = "", string? note = null) => new(SettingKind.Number, label, property, note, min, max, step, unit);

    public static readonly IReadOnlyList<SettingGroup> Groups = new SettingGroup[]
    {
        new("playlists", "Playlists", Array.Empty<SettingRow>()),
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
        new("recording", "Recording", new[]
        {
            T("Recording", nameof(Tellie.App.ViewModels.SettingsViewModel.RecordingOn)),
            N("Start early by", nameof(Tellie.App.ViewModels.SettingsViewModel.StartEarlyMin), 0, 30, 1, " min"),
            N("End late by", nameof(Tellie.App.ViewModels.SettingsViewModel.EndLateMin), 0, 60, 1, " min"),
            T("Keep the computer awake while recording", nameof(Tellie.App.ViewModels.SettingsViewModel.KeepAwake)),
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
        new("app", "App", new[]
        {
            T("Ask before quitting", nameof(Tellie.App.ViewModels.SettingsViewModel.ConfirmExit)),
            T("Start maximised", nameof(Tellie.App.ViewModels.SettingsViewModel.StartMaximised)),
        }),
    };
}
