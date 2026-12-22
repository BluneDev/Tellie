using System.Text.RegularExpressions;

namespace Tellie.Core.Models;

/// <summary>Playlists often leave a film's year field empty and write it in the name instead: "Name (2025) (US)".</summary>
public static partial class TitleYear
{
    [GeneratedRegex(@"\((19|20)\d{2}\)")]
    private static partial Regex InBrackets();

    /// <summary>The same film or series in two playlists has the same key.</summary>
    public static string Key(string name, int? year) => Tellie.Core.Recording.RecordingRules.Normalise(name) + "|" + Resolve(year, name);

    /// <summary>The year the playlist gave, or failing that the one in brackets in the name; null when neither.</summary>
    public static int? Resolve(int? year, string? name)
    {
        if (year is > 0) return year;
        if (string.IsNullOrEmpty(name)) return null;
        var m = InBrackets().Match(name);
        return m.Success ? int.Parse(m.Value.AsSpan(1, 4)) : null;
    }
}
