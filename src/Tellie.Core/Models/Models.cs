namespace Tellie.Core.Models;

public enum Kind { Live, Movie, Series }

/// <summary>
/// Stored as numbers: new types go at the end. Jellyfin and Emby are media servers (Movies and Series only);
/// a Stalker portal is a live, movie and series source signed in by the MAC address of a box. Dispatcharr is a server
/// whose outputs give channels and guide; its API key (kept as the password) lets it make the recordings.
/// Plex, Stremio and SMB are still deferred, see docs/PLAN.md.
/// </summary>
public enum ProviderType { Xtream, M3u, Jellyfin, Emby, Stalker, Dispatcharr }

public enum StreamFormat { Ts, Hls }

public enum SortBy { Playlist, Az, Manual, Number }

public enum RecStatus { Scheduled, Recording, Done, Stopped, Failed, Skipped, Missed }

public enum GroupPlacement { Top, Normal, Bottom }

public sealed class Provider
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public ProviderType Type { get; set; }
    /// <summary>Xtream: server base URL. M3U: the playlist URL (or file path). Stored protected.</summary>
    public string Url { get; set; } = "";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? UserAgent { get; set; }
    public StreamFormat StreamFormat { get; set; } = StreamFormat.Ts;
    /// <summary>Extra XMLTV URLs, newline separated.</summary>
    public string EpgUrls { get; set; } = "";
    public long? LastSync { get; set; }
    public string NameStrip { get; set; } = "";
    public string CategoryStrip { get; set; } = "";
    public int? MaxConnections { get; set; }
    /// <summary>Kind names (comma separated) this playlist does not load.</summary>
    public string ContentOff { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public bool MergeOn { get; set; } = true;
    /// <summary>Accept this playlist's server even when nobody signed its certificate.</summary>
    public bool AllowSelfSigned { get; set; }
    /// <summary>Categories the provider adds from now on arrive switched off.</summary>
    public bool HideNewCategories { get; set; }
    public int CatchUpOffsetMinutes { get; set; }

    public bool Loads(Kind k) => !ContentOff.Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(k.ToString());
    public IEnumerable<string> ExtraEpgUrls => EpgUrls.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public sealed class Category
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public Kind Kind { get; set; }
    public string RemoteId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? CustomName { get; set; }
    /// <summary>The viewer's own name for it, shown in place of the playlist's.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? Name : CustomName;
    public int SortOrder { get; set; }
    public bool Hidden { get; set; }
    public bool Pinned { get; set; }
    public bool ParentalLock { get; set; }
    public SortBy SortBy { get; set; } = SortBy.Playlist;
    /// <summary>Query-only: number of visible items in the category.</summary>
    public int Count { get; set; }
}

public sealed class Channel
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public long? CategoryId { get; set; }
    public string RemoteId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? CustomName { get; set; }
    public string? Logo { get; set; }
    public string? CustomLogo { get; set; }
    public string? BuiltinLogo { get; set; }
    public string? EpgLogo { get; set; }
    public int? Number { get; set; }
    public int? CustomNumber { get; set; }
    public bool Hidden { get; set; }
    public string? TvgId { get; set; }
    public string? EpgChannelId { get; set; }
    public int? EpgOffsetMinutes { get; set; }
    /// <summary>May hold the login tokens <see cref="UrlTokens"/>; resolve with <see cref="UrlTokens.Resolve"/>.</summary>
    public string StreamUrl { get; set; } = "";
    public string? DrmType { get; set; }
    public string? DrmKey { get; set; }
    public int? SortOrder { get; set; }
    public int? ArchiveDays { get; set; }
    /// <summary>M3U catch-up packed "type|template".</summary>
    public string? CatchupSource { get; set; }
    public long? MergedInto { get; set; }
    public bool MergeHead { get; set; }
    public bool ParentalLock { get; set; }

    /// <summary>Parser output only: the category's remote id, resolved to <see cref="CategoryId"/> on save.</summary>
    public string? CategoryRemoteId { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(CustomName) ? Tellie.Core.Channels.NameCase.Shown(Name) : CustomName!;
    public int? DisplayNumber => CustomNumber ?? Number;
    public string? DisplayLogo => CustomLogo ?? Logo ?? EpgLogo ?? BuiltinLogo;
    public bool HasCatchUp => (ArchiveDays ?? 0) > 0 || !string.IsNullOrEmpty(CatchupSource);
    public bool IsDrm => !string.IsNullOrEmpty(DrmType);
}

public sealed class Movie
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public long? CategoryId { get; set; }
    public string RemoteId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Poster { get; set; }
    public int? Year { get; set; }
    public double? Rating { get; set; }
    public string? StreamUrl { get; set; }
    public long AddedAt { get; set; }
    /// <summary>Hidden by you: listed only under Hidden.</summary>
    public bool Hidden { get; set; }
    public string? Backdrop { get; set; }
    public string? Plot { get; set; }
    public string? Genre { get; set; }
    public string? Director { get; set; }
    public string? Cast { get; set; }
    public int? DurationSecs { get; set; }
    public string? CategoryRemoteId { get; set; }
    /// <summary>Not stored. The provider's trailer once its film info has been read: "" for none, null for not asked.</summary>
    public string? Trailer { get; set; }
}

public sealed class Series
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public long? CategoryId { get; set; }
    public string RemoteId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Poster { get; set; }
    public int? Year { get; set; }
    public double? Rating { get; set; }
    public long AddedAt { get; set; }
    /// <summary>Hidden by you: listed only under Hidden.</summary>
    public bool Hidden { get; set; }
    public string? Backdrop { get; set; }
    public string? Plot { get; set; }
    public string? Genre { get; set; }
    public string? CategoryRemoteId { get; set; }
    /// <summary>Not stored; see <see cref="Movie.Trailer"/>.</summary>
    public string? Trailer { get; set; }
}

public sealed class Episode
{
    public long Id { get; set; }
    public long SeriesId { get; set; }
    public string RemoteId { get; set; } = "";
    public int Season { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string? Plot { get; set; }
    public string? Thumb { get; set; }
    public int? DurationSecs { get; set; }
    public string StreamUrl { get; set; } = "";
}

public sealed class EpgSource
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public string Url { get; set; } = "";
    public int Priority { get; set; }
    public int OffsetMinutes { get; set; }
    public long? LastFetched { get; set; }
    public string? Name { get; set; }
    public string? LastStatus { get; set; }
    /// <summary>PLAYLIST (provider or user URL) or EPGSHARE (managed open-source file).</summary>
    public string Origin { get; set; } = "PLAYLIST";
    public bool Enabled { get; set; } = true;
    /// <summary>Import generation currently shown.</summary>
    public int Gen { get; set; }
}

public sealed class EpgChannel
{
    public long SourceId { get; set; }
    public string XmltvId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string NormalisedName { get; set; } = "";
    public string? Icon { get; set; }
    /// <summary>The guide file names this channel but lists nothing for it.</summary>
    public bool NoProgrammes { get; set; }
    /// <summary>From the Pluto TV guide, which only describes Pluto TV's own streams.</summary>
    public bool PlutoOnly { get; set; }
}

public sealed class Programme
{
    public long Id { get; set; }
    public long SourceId { get; set; }
    public string XmltvId { get; set; } = "";
    /// <summary>Unix milliseconds, UTC.</summary>
    public long Start { get; set; }
    public long Stop { get; set; }
    public string Title { get; set; } = "";
    public string? Desc { get; set; }
    public string? EpisodeNum { get; set; }
    public string? Icon { get; set; }
    public int? AgeRating { get; set; }
    /// <summary>Query-only: the channel this programme was loaded for.</summary>
    public long ChannelId { get; set; }
    /// <summary>Query-only: the channel's guide offset, already applied to Start/Stop when loaded.</summary>
    public int OffsetMinutes { get; set; }

    public DateTimeOffset StartTime => DateTimeOffset.FromUnixTimeMilliseconds(Start);
    public DateTimeOffset StopTime => DateTimeOffset.FromUnixTimeMilliseconds(Stop);
    public bool IsOn(DateTimeOffset t) => Start <= t.ToUnixTimeMilliseconds() && Stop > t.ToUnixTimeMilliseconds();
}

public sealed class CustomGroup
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }
    public GroupPlacement Placement { get; set; } = GroupPlacement.Normal;
    public SortBy SortBy { get; set; } = SortBy.Playlist;
}

public sealed class Progress
{
    public long ProviderId { get; set; }
    public Kind Kind { get; set; }
    public long ItemId { get; set; }
    /// <summary>Episode remote id, "" for a movie.</summary>
    public string Episode { get; set; } = "";
    public long PositionMs { get; set; }
    public long DurationMs { get; set; }
    public long UpdatedAt { get; set; }
    public bool Completed { get; set; }
}

public sealed class Recording
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public long? ChannelId { get; set; }
    public string ChannelName { get; set; } = "";
    public string? ChannelLogo { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Unix ms, with padding.</summary>
    public long ScheduledStart { get; set; }
    public long ScheduledEnd { get; set; }
    public long? ProgrammeStart { get; set; }
    public long? ActualStart { get; set; }
    public long? ActualEnd { get; set; }
    public RecStatus Status { get; set; } = RecStatus.Scheduled;
    public string? StatusReason { get; set; }
    public string? Location { get; set; }
    public long Bytes { get; set; }
    public long PositionMs { get; set; }
    public string? StreamUrl { get; set; }
    /// <summary>Set for a recording the Dispatcharr server makes and keeps: this is only its mirror.</summary>
    public int? ServerId { get; set; }
    /// <summary>From the guide, kept here because the guide is thrown away long before the recording is.</summary>
    public int? AgeRating { get; set; }
}

public sealed class Reminder
{
    public long Id { get; set; }
    public long ChannelId { get; set; }
    public long ProgrammeStart { get; set; }
    public string Title { get; set; } = "";
}

/// <summary>Placeholder tokens for the login in stored stream URLs, substituted at play time.</summary>
public static class UrlTokens
{
    public const string User = "~iptvu~";
    public const string Pass = "~iptvp~";

    public static string Resolve(string url, string? username, string? password)
    {
        if (string.IsNullOrEmpty(url)) return url;
        return url.Replace(User, Uri.EscapeDataString(username ?? ""), StringComparison.Ordinal)
                  .Replace(Pass, Uri.EscapeDataString(password ?? ""), StringComparison.Ordinal);
    }

    public static string Resolve(string url, Provider p) => Resolve(url, p.Username, p.Password);
}
