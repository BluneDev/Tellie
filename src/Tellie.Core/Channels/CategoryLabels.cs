using Tellie.Core.Models;

namespace Tellie.Core.Channels;

public static class CategoryLabels
{
    /// <summary>"Jellyfin: " for a Jellyfin playlist's category when the lists shown include other kinds of playlist too; otherwise nothing.</summary>
    public static string JellyfinPrefix(ProviderType of, IEnumerable<ProviderType> shown) =>
        of == ProviderType.Jellyfin && shown.Any(t => t != ProviderType.Jellyfin) ? "Jellyfin: " : "";
}
