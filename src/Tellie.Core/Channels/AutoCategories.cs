using Tellie.Core.Recording;

namespace Tellie.Core.Channels;

/// <summary>Guide categories made from the words in channel and group names: every sports or news channel of every playlist in one place.</summary>
public static class AutoCategories
{
    /// <summary>Each category and the words that put a channel in it. A word ending in * also matches longer ones.</summary>
    private static readonly (string Name, string[] Words)[] Groups =
    {
        ("Sports", new[] { "sport*", "football", "soccer", "cricket", "golf", "tennis", "racing", "rugby", "boxing", "f1", "nfl", "nba", "espn" }),
        ("Movies", new[] { "movie*", "cinema", "film", "films" }),
        ("News", new[] { "news" }),
        ("Kids", new[] { "kids", "children", "junior", "cartoon*", "nickelodeon", "nick", "cbeebies", "disney" }),
        ("Documentaries", new[] { "documentar*", "discovery", "history", "nature" }),
        ("Music", new[] { "music", "mtv" }),
    };

    public static IReadOnlyList<string> Names { get; } = Groups.Select(g => g.Name).ToArray();

    /// <summary>Whether a channel belongs in <paramref name="group"/>, by its own name or the name of the playlist category it is in.</summary>
    public static bool Matches(string group, string channelName, string? categoryName)
    {
        var words = $"{RecordingRules.Normalise(channelName)} {RecordingRules.Normalise(categoryName ?? "")}"
            .Split(new[] { ' ', '|', ':', '-', '_', '/', '.', ',', '(', ')', '[', ']', '&', '+' }, StringSplitOptions.RemoveEmptyEntries);
        return Groups.First(g => g.Name == group).Words.Any(w => w.EndsWith('*')
            ? words.Any(x => x.StartsWith(w[..^1], StringComparison.Ordinal))
            : words.Contains(w));
    }
}
