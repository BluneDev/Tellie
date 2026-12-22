using System.Text;
using System.Text.Json;

namespace Tellie.Core.Sync;

// What has been watched, traded between a follower and its master (Android: data/sync/SyncHistory.kt). Only ever sent sealed.

public sealed record WRecent(string Channel, long WatchedAt);

/// <summary>One playlist's watch history. It is named by type, address and a hash of the login, so no login crosses.</summary>
public sealed class WHistoryPlaylist
{
    public string Type { get; set; } = "";
    public string Url { get; set; } = "";
    public string Login { get; set; } = "";
    public string Name { get; set; } = "";
    public List<WProgress> Progress { get; set; } = new();
    public List<WRecent> Recent { get; set; } = new();
}

public sealed class WHistory
{
    /// <summary>In a request: the <see cref="Now"/> of the master's last answer, so it only sends what is newer.</summary>
    public long Since { get; set; }
    /// <summary>In an answer: the master's clock.</summary>
    public long Now { get; set; }
    public List<WHistoryPlaylist> Playlists { get; set; } = new();

    public string Encode() => JsonSerializer.Serialize(this, WSnapshot.Json);
    public static WHistory Decode(string text) => JsonSerializer.Deserialize<WHistory>(text, WSnapshot.Json) ?? throw new JsonException("Not watch history.");

    public static string LoginHash(string? user) => string.IsNullOrEmpty(user) ? "" : SyncProtocol.Sha256Hex(Encoding.UTF8.GetBytes(user));

    /// <summary>The master answers with a little more than asked: what another follower watched can reach it some minutes late.</summary>
    public const long Overlap = 10 * 60_000;
    /// <summary>No history is bigger than this; anything longer is refused unread.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;
}
