using System.Text.Json;
using System.Text.Json.Serialization;
using Tellie.Core.Settings;

namespace Tellie.Core.Backup;

public sealed class BackupException : Exception
{
    public BackupException(string message) : base(message) { }
}

/// <summary>
/// Backup file, version 1. Never holds a username, password, PIN or PIN hash: restoring a playlist asks for its login again.
/// (The original app also keeps the PIN hashes; this port leaves them out. See docs/feature-spec.md section 7.)
/// </summary>
public sealed class BackupFile
{
    public const int CurrentVersion = 1;
    public int Version { get; set; } = CurrentVersion;
    public List<BPlaylist> Playlists { get; set; } = new();
    public AppSettings Settings { get; set; } = new();
    public List<BRecordingSchedule> Schedules { get; set; } = new();

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string Encode(BackupFile b)
    {
        // Secrets are removed from the settings copy, whatever the caller passed in.
        var s = b.Settings.Clone();
        s.PinHash = null; s.WordHash = null; s.LastLiveChannelId = null; s.TmdbKey = null;
        var copy = new BackupFile { Version = b.Version, Playlists = b.Playlists, Settings = s, Schedules = b.Schedules };
        return JsonSerializer.Serialize(copy, Json);
    }

    public static BackupFile Decode(string text)
    {
        JsonElement root;
        try { root = JsonDocument.Parse(text).RootElement; }
        catch (JsonException) { throw new BackupException("Not a readable backup file."); }
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var v) && !root.TryGetProperty("Version", out v) || v.ValueKind != JsonValueKind.Number)
            throw new BackupException("Not a readable backup file.");
        if (v.GetInt32() > CurrentVersion) throw new BackupException("This backup was made by a newer version of the app.");
        try { return JsonSerializer.Deserialize<BackupFile>(text, Json) ?? throw new BackupException("Not a readable backup file."); }
        catch (JsonException) { throw new BackupException("Not a readable backup file."); }
    }
}

public sealed class BPlaylist
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    /// <summary>Xtream: server address. M3U: address with its login replaced by tokens.</summary>
    public string Url { get; set; } = "";
    public string? UserAgent { get; set; }
    public string StreamFormat { get; set; } = "Ts";
    public string NameStrip { get; set; } = "";
    public string CategoryStrip { get; set; } = "";
    public string ContentOff { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool MergeOn { get; set; } = true;
    public bool AllowSelfSigned { get; set; }
    public bool HideNewCategories { get; set; }
    /// <summary>The login, only in a backup made with Include Logins; <see cref="Url"/> keeps its place-holders all the same.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Username { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Password { get; set; }
    [JsonIgnore] public bool HasLogin => Username != null || Password != null;
    public int CatchUpOffsetMinutes { get; set; }
    /// <summary>Own EPG URLs (those without the login; the playlist's own guide is rebuilt on restore).</summary>
    public List<BEpgSource> EpgSources { get; set; } = new();
    public List<BCategory> Categories { get; set; } = new();
    public List<BGroup> Groups { get; set; } = new();
    public List<BFavourite> Favourites { get; set; } = new();
    public List<BProgress> Progress { get; set; } = new();
    public List<string> HiddenChannels { get; set; } = new();
    /// <summary>Films and series hidden one by one. Null from a version that cannot hide them: sync then leaves what is hidden here.</summary>
    public List<BTitle>? HiddenTitles { get; set; }
    public List<string> LockedChannels { get; set; } = new();
    public List<BChannelEdit> ChannelEdits { get; set; } = new();
    public List<BChannelNumber> ChannelNumbers { get; set; } = new();
    public List<BChannelOrder> ChannelOrder { get; set; } = new();
    public List<BMerge> Merges { get; set; } = new();
    /// <summary>Logins are never in a backup; these are the playlists that ask for one again when restored.</summary>
    public bool NeedsLogin => Type is "Xtream" or "Stalker" or "Jellyfin" or "Emby" || UrlLoginTokens;
    [JsonIgnore] public bool UrlLoginTokens => Security.UrlLogin.HasTokens(Url);

    /// <summary>Renames every channel and title this playlist's data refers to (categories are named by their group, not an address).</summary>
    public void MapIds(Func<string, string> channel, Func<string, string> title)
    {
        string Item(string kind, string id) => kind == "Live" ? channel(id) : title(id);
        Favourites = Favourites.Select(f => f with { RemoteId = Item(f.Kind, f.RemoteId) }).ToList();
        Progress = Progress.Select(p => p with { RemoteId = title(p.RemoteId), Episode = title(p.Episode) }).ToList();
        Groups = Groups.Select(g => g with { Channels = g.Channels.Select(channel).ToList() }).ToList();
        ChannelOrder = ChannelOrder.Select(o => o with { Channels = o.Channels.Select(channel).ToList() }).ToList();
        HiddenChannels = HiddenChannels.Select(channel).ToList();
        HiddenTitles = HiddenTitles?.Select(t => t with { RemoteId = title(t.RemoteId) }).ToList();
        LockedChannels = LockedChannels.Select(channel).ToList();
        ChannelEdits = ChannelEdits.Select(e => e with { Channel = channel(e.Channel) }).ToList();
        ChannelNumbers = ChannelNumbers.Select(n => n with { Channel = channel(n.Channel) }).ToList();
        Merges = Merges.Select(m => m with { Member = channel(m.Member), Head = channel(m.Head) }).ToList();
    }
}

public sealed record BEpgSource(string Url, string? Name, int Priority, int OffsetMinutes);
/// <summary>A film or series, by the playlist's own id for it.</summary>
public sealed record BTitle(string Kind, string RemoteId);
public sealed record BCategory(string Kind, string RemoteId, bool Hidden, int SortOrder, bool Pinned, string? SortBy, bool ParentalLock, int? UserOrder = null, string? CustomName = null);
public sealed record BGroup(string Name, int SortOrder, List<string> Channels, string Placement = "Normal", string? SortBy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<BOtherChannel>? Others = null);
/// <summary>
/// A channel of another playlist in a category, at place <see cref="At"/> among all its channels. That playlist is named as
/// this same file lists it (a channel id repeats between playlists, so it cannot stand alone in <see cref="BGroup.Channels"/>).
/// </summary>
public sealed record BOtherChannel(int At, string Type, string Url, string Playlist, string Channel);
public sealed record BFavourite(string Kind, string RemoteId);
public sealed record BProgress(string Kind, string RemoteId, string Episode, long PositionMs, long DurationMs, long UpdatedAt, bool Completed);
public sealed record BChannelEdit(string Channel, string? Name, int? OffsetMinutes, string? Logo);
public sealed record BChannelNumber(string Channel, int Number);
public sealed record BChannelOrder(string Category, List<string> Channels);
public sealed record BMerge(string Member, string Head);
public sealed record BRecordingSchedule(string PlaylistName, string ChannelRemoteId, string ChannelName, string Title, long ScheduledStart, long ScheduledEnd);
