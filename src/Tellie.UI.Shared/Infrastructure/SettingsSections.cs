using Tellie.App.Controls;

namespace Tellie.App.Infrastructure;

/// <summary>A panel on the Settings page: the box it sits in, its name, a line saying what is in it, and its picture.</summary>
public sealed record SettingsSection(string Box, string Key, string Title, string Summary, string Icon);

/// <summary>The panels Settings opens on, in order, for Windows and Linux. Those of one box stand together.</summary>
public static class SettingsSections
{
    public static readonly IReadOnlyList<SettingsSection> All = new SettingsSection[]
    {
        new("Content", "playlists", "Playlists", "Add and update", "M3,5 h13 v2 H3 z M3,10 h13 v2 H3 z M3,15 h9 v2 H3 z M15,13 l6,4 -6,4 z"),
        new("Content", "channels", "Channels & Categories", "Show, hide, logos", "M3,3 h8 v8 H3 z M13,3 h8 v8 h-8 z M3,13 h8 v8 H3 z M13,13 h8 v8 h-8 z"),
        new("Content", "tmdb", "TMDB", "Ratings, cast, trending", "M12,2 l3,6.5 7,0.8 -5.2,4.8 1.4,7 L12,17.6 5.8,21.1 7.2,14.1 2,9.3 9,8.5 z"),
        new("Content", "backup", "Backup", "Save and restore", "M5,19 h14 v2 H5 z M9,3 h6 v7 h4 l-7,7 -7,-7 h4 z"),
        new("Content", "sync", "Sync", "Between your devices", "M12,4 V1 L8,5 l4,4 V6 a6,6 0 0 1 5.2,9 l1.5,1.5 A8,8 0 0 0 12,4 z M12,18 a6,6 0 0 1 -5.2,-9 L5.3,7.5 A8,8 0 0 0 12,20 v3 l4,-4 -4,-4 z"),
        new("Watching", "live", "Live TV", "What plays, and how", Icons.Live),
        new("Watching", "guide", "TV Guide", "Listings and reminders", "F0 M3,4 h18 v17 H3 z M5,9 v10 h14 V9 z M6,11 h7 v2 H6 z M10,15 h8 v2 h-8 z"),
        new("Watching", "vod", "Movies & Series", "Posters and playback", Icons.Movies),
        new("Watching", "sports", "SportsHub", "Scores and teams", Icons.Sports),
        new("Watching", "picture", "Picture & Sound", "Shape, audio, subtitles", Icons.Volume),
        new("Watching", "recording", "Recording", "Folder and timing", Icons.Recordings),
        new("General", "appearance", "Appearance", "Theme, size, clock", "F0 M12,3 a9,9 0 1 0 0.001,0 z M12,5 a7,7 0 0 1 0,14 z"),
        new("General", "remote", "Keyboard & Mouse", "Keys and shortcuts", "F0 M2,6 h20 v12 H2 z M4,8 v8 h16 V8 z M6,9 h2 v2 H6 z M11,9 h2 v2 h-2 z M16,9 h2 v2 h-2 z M8,13 h8 v2 H8 z"),
        new("General", "parental", "Parental Controls", "PIN and locks", "F0 M6,10 V8 a6,6 0 0 1 12,0 v2 h1 v11 H5 V10 z M8,10 h8 V8 a4,4 0 0 0 -8,0 z"),
        new("General", "app", "App", "Start, close, update", Icons.Settings),
        new("General", "about", "About", "Version and logs", "F0 M12,2 a10,10 0 1 0 0.001,0 z M11,10 h2 v7 h-2 z M11,7 h2 v2 h-2 z"),
    };
}
