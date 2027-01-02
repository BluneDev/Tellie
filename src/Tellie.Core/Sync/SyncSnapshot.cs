using System.Text.Json;
using System.Text.Json.Serialization;
using Tellie.Core.Backup;

namespace Tellie.Core.Sync;

// The wire shapes of the Android app's backup (data/backup/Backup.kt) and sync snapshot (data/sync/SyncSnapshot.kt):
// camelCase keys, enum values in capitals, and every key present (a nullable one without a default is required there).

public sealed record WEpgSource(string? Url, string? Name, int Priority, int OffsetMinutes);
public sealed record WCategory(string Kind, string RemoteId, bool Hidden, int SortOrder, bool Pinned, string? SortBy, bool ParentalLock, int? UserOrder = null, string? CustomName = null);
public sealed record WGroup(string Name, int SortOrder, List<string> Channels, string Placement, string? SortBy,
    // Android's list may be missing but not null.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<BOtherChannel>? Others = null);
public sealed record WFavourite(string Kind, string RemoteId);
public sealed record WProgress(string Kind, string RemoteId, string Episode, long PositionMs, long DurationMs, long UpdatedAt, bool Completed);
public sealed record WChannelOrder(string Category, List<string> Channels);
public sealed record WChannelNumber(string Channel, int Number);
public sealed record WChannelEdit(string Channel, string? Name, int? OffsetMinutes, string? Logo);
public sealed record WMerge(string Member, string Head);
public sealed record WGuideLink(string Channel, string Source, string XmltvId);

public sealed class WPlaylist
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public string Url { get; set; } = "";
    public string? UserAgent { get; set; }
    public string StreamFormat { get; set; } = "TS";
    public string NameStrip { get; set; } = "";
    public List<WEpgSource> EpgSources { get; set; } = new();
    public List<WCategory> Categories { get; set; } = new();
    public List<WGroup> Groups { get; set; } = new();
    public List<WFavourite> Favourites { get; set; } = new();
    public string CategoryStrip { get; set; } = "";
    public List<WProgress> Progress { get; set; } = new();
    public List<WChannelOrder> ChannelOrder { get; set; } = new();
    public string ContentOff { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public List<WChannelNumber> ChannelNumbers { get; set; } = new();
    public List<string> LockedChannels { get; set; } = new();
    public List<string> HiddenChannels { get; set; } = new();
    public List<WFavourite>? HiddenTitles { get; set; }
    public List<WChannelEdit> ChannelEdits { get; set; } = new();
    public List<WMerge> Merges { get; set; } = new();
    public bool MergeOn { get; set; } = true;
    public int CatchUpOffsetMinutes { get; set; }
    public List<WGuideLink> GuideLinks { get; set; } = new();
    public bool HideNewCategories { get; set; }
    /// <summary>In a backup file made with Include Logins only: sync seals logins on their own.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Username { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Password { get; set; }
}

/// <summary>Android's <c>Backup</c>. <see cref="Settings"/> is an empty object from here: an Android box keeps its own.</summary>
public sealed class WBackup
{
    public int Version { get; set; } = 1;
    public List<WPlaylist> Playlists { get; set; } = new();
    public JsonElement Settings { get; set; } = JsonDocument.Parse("{}").RootElement.Clone();
    /// <summary>True from Windows: restoring leaves the Android box's own settings alone.</summary>
    public bool KeepSettings { get; set; }
}

public sealed record WLogin(string Username, string Password);

/// <summary>What a master sends a follower. Only ever sent sealed.</summary>
public sealed class WSnapshot
{
    public WBackup Backup { get; set; } = new();
    public List<WLogin?> Logins { get; set; } = new();
    public int? Active { get; set; }
    /// <summary>True from Windows: the follower keeps its own settings.</summary>
    public bool KeepSettings { get; set; }

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string Encode() => JsonSerializer.Serialize(this, Json);
    public static WSnapshot Decode(string text) => JsonSerializer.Deserialize<WSnapshot>(text, Json) ?? throw new BackupException("Not a readable snapshot.");
}

/// <summary>A playlist a follower received, with the login the master sent for it.</summary>
public sealed record ReceivedPlaylist(BPlaylist Playlist, string? Username, string? Password);

public sealed record ReceivedSnapshot(List<ReceivedPlaylist> Playlists, List<string> Skipped);

/// <summary>Turns Tellie's backup model into the Android one and back. Playlists only: settings never cross.</summary>
public static class SyncConverter
{
    private static readonly HashSet<string> WindowsToAndroid = new(StringComparer.OrdinalIgnoreCase) { "Xtream", "M3u", "Stalker", "Dispatcharr" };
    private static readonly HashSet<string> AndroidToWindows = new(StringComparer.OrdinalIgnoreCase) { "XTREAM", "M3U", "STALKER", "DISPATCHARR" };

    private static string Up(string? s) => (s ?? "").ToUpperInvariant();
    private static string? UpN(string? s) => s == null ? null : s.ToUpperInvariant();
    private static string Pascal(string? s) => string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + s[1..].ToLowerInvariant();
    private static string? PascalN(string? s) => s == null ? null : Pascal(s);
    private static string List(string? csv, Func<string, string> f) => string.Join(',', (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(f));

    /// <summary>
    /// [logins] line up with <c>file.Playlists</c>. A type the Android app cannot take (Jellyfin, Emby) is left out; its name goes
    /// in <paramref name="skipped"/>. Recording schedules stay on the PC.
    /// </summary>
    public static WSnapshot ToAndroid(BackupFile file, IReadOnlyList<(string? User, string? Pass)> logins, List<string>? skipped = null)
    {
        var snap = new WSnapshot { KeepSettings = true };
        for (var i = 0; i < file.Playlists.Count; i++)
        {
            var b = file.Playlists[i];
            if (!WindowsToAndroid.Contains(b.Type)) { skipped?.Add(b.Name); continue; }
            snap.Backup.Playlists.Add(new WPlaylist
            {
                Name = b.Name, Type = Up(b.Type), Url = b.Url, UserAgent = b.UserAgent, StreamFormat = Up(b.StreamFormat), NameStrip = b.NameStrip,
                CategoryStrip = b.CategoryStrip, ContentOff = List(b.ContentOff, Up), Enabled = b.Enabled, MergeOn = b.MergeOn, CatchUpOffsetMinutes = b.CatchUpOffsetMinutes, HideNewCategories = b.HideNewCategories,
                Username = b.Username, Password = b.Password,
                EpgSources = b.EpgSources.Select(e => new WEpgSource(e.Url, e.Name, e.Priority, e.OffsetMinutes)).ToList(),
                Categories = b.Categories.Select(c => new WCategory(Up(c.Kind), c.RemoteId, c.Hidden, c.SortOrder, c.Pinned, UpN(c.SortBy), c.ParentalLock, c.UserOrder, c.CustomName)).ToList(),
                Groups = b.Groups.Select(g => new WGroup(g.Name, g.SortOrder, g.Channels, Up(g.Placement), UpN(g.SortBy), g.Others?.Select(o => o with { Type = Up(o.Type) }).ToList())).ToList(),
                Favourites = b.Favourites.Select(f => new WFavourite(Up(f.Kind), f.RemoteId)).ToList(),
                Progress = b.Progress.Select(p => new WProgress(Up(p.Kind), p.RemoteId, p.Episode, p.PositionMs, p.DurationMs, p.UpdatedAt, p.Completed)).ToList(),
                ChannelOrder = b.ChannelOrder.Select(o => new WChannelOrder(o.Category, o.Channels)).ToList(),
                ChannelNumbers = b.ChannelNumbers.Select(n => new WChannelNumber(n.Channel, n.Number)).ToList(),
                LockedChannels = b.LockedChannels, HiddenChannels = b.HiddenChannels,
                HiddenTitles = b.HiddenTitles?.Select(t => new WFavourite(Up(t.Kind), t.RemoteId)).ToList(),
                ChannelEdits = b.ChannelEdits.Select(e => new WChannelEdit(e.Channel, e.Name, e.OffsetMinutes, e.Logo)).ToList(),
                Merges = b.Merges.Select(m => new WMerge(m.Member, m.Head)).ToList(),
            });
            var (user, pass) = i < logins.Count ? logins[i] : (null, null);
            // A Dispatcharr playlist has no user name: its login is the API key alone.
            var keyOnly = string.Equals(b.Type, "Dispatcharr", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(pass);
            snap.Logins.Add(string.IsNullOrEmpty(user) && !keyOnly ? null : new WLogin(user ?? "", pass ?? ""));
        }
        return snap;
    }

    private static readonly JsonSerializerOptions FileJson = new(WSnapshot.Json) { WriteIndented = true };

    /// <summary>A file the Android app restores: its own backup shape, playlists only, no logins and no settings (it keeps its own).</summary>
    public static string ToAndroidBackupJson(BackupFile file, List<string>? skipped = null)
    {
        var backup = ToAndroid(file, Array.Empty<(string?, string?)>(), skipped).Backup;
        backup.KeepSettings = true;
        return JsonSerializer.Serialize(backup, FileJson);
    }

    /// <summary>True for a backup file made by the Android app: its playlist types are in capitals ("XTREAM"), Tellie for Windows writes "Xtream".</summary>
    public static bool IsAndroidBackup(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("playlists", out var list) || list.ValueKind != JsonValueKind.Array) return false;
            return list.EnumerateArray().Any(p => p.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } s && s == s.ToUpperInvariant() && s.Any(char.IsLetter));
        }
        catch (JsonException) { return false; }
    }

    /// <summary>The playlists of an Android backup file, as Windows ones, with the names of those Windows cannot use. Its settings are not read: they would not fit and must not replace these.</summary>
    public static ReceivedSnapshot FromAndroidBackup(string text)
    {
        WBackup backup;
        try { backup = JsonSerializer.Deserialize<WBackup>(text, WSnapshot.Json) ?? throw new BackupException("Not a readable backup file."); }
        catch (JsonException) { throw new BackupException("Not a readable backup file."); }
        if (backup.Version > 1) throw new BackupException("This backup was made by a newer version of the app.");
        return FromAndroid(new WSnapshot { Backup = backup });
    }

    /// <summary>Playlists of an Android master that Tellie for Windows can use. Plex, Stremio, SMB, Jellyfin and Emby are named in Skipped.</summary>
    public static ReceivedSnapshot FromAndroid(WSnapshot s)
    {
        var got = new List<ReceivedPlaylist>();
        var skipped = new List<string>();
        for (var i = 0; i < s.Backup.Playlists.Count; i++)
        {
            var w = s.Backup.Playlists[i];
            if (!AndroidToWindows.Contains(w.Type)) { skipped.Add(w.Name); continue; }
            var b = new BPlaylist
            {
                Name = w.Name, Type = Pascal(w.Type), Url = w.Url, UserAgent = w.UserAgent, StreamFormat = Pascal(w.StreamFormat), NameStrip = w.NameStrip,
                CategoryStrip = w.CategoryStrip, ContentOff = List(w.ContentOff, Pascal), Enabled = w.Enabled, MergeOn = w.MergeOn, CatchUpOffsetMinutes = w.CatchUpOffsetMinutes, HideNewCategories = w.HideNewCategories,
                Username = w.Username, Password = w.Password,
                // A source with no address is the playlist's own guide, which Tellie rebuilds from the login.
                EpgSources = w.EpgSources.Where(e => !string.IsNullOrEmpty(e.Url)).Select(e => new BEpgSource(e.Url!, e.Name, e.Priority, e.OffsetMinutes)).ToList(),
                // An Android box keeps your order in SortOrder itself; a Windows one says which categories you ordered.
                Categories = w.Categories.Select(c => new BCategory(Pascal(c.Kind), c.RemoteId, c.Hidden, c.SortOrder, c.Pinned, PascalN(c.SortBy), c.ParentalLock,
                    c.UserOrder ?? (s.KeepSettings ? null : c.SortOrder), c.CustomName)).ToList(),
                Groups = w.Groups.Select(g => new BGroup(g.Name, g.SortOrder, g.Channels, Pascal(g.Placement), PascalN(g.SortBy), g.Others?.Select(o => o with { Type = Pascal(o.Type) }).ToList())).ToList(),
                Favourites = w.Favourites.Select(f => new BFavourite(Pascal(f.Kind), f.RemoteId)).ToList(),
                Progress = w.Progress.Select(p => new BProgress(Pascal(p.Kind), p.RemoteId, p.Episode, p.PositionMs, p.DurationMs, p.UpdatedAt, p.Completed)).ToList(),
                ChannelOrder = w.ChannelOrder.Select(o => new BChannelOrder(o.Category, o.Channels)).ToList(),
                ChannelNumbers = w.ChannelNumbers.Select(n => new BChannelNumber(n.Channel, n.Number)).ToList(),
                LockedChannels = w.LockedChannels, HiddenChannels = w.HiddenChannels,
                HiddenTitles = w.HiddenTitles?.Select(t => new BTitle(Pascal(t.Kind), t.RemoteId)).ToList(),
                ChannelEdits = w.ChannelEdits.Select(e => new BChannelEdit(e.Channel, e.Name, e.OffsetMinutes, e.Logo)).ToList(),
                Merges = w.Merges.Select(m => new BMerge(m.Member, m.Head)).ToList(),
            };
            var login = i < s.Logins.Count ? s.Logins[i] : null;
            got.Add(new ReceivedPlaylist(b, login?.Username, login?.Password));
        }
        return new ReceivedSnapshot(got, skipped);
    }
}
