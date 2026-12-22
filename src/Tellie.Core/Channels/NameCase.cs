using System.Text.RegularExpressions;

namespace Tellie.Core.Channels;

/// <summary>Shows channel names that a playlist wrote all in capitals in ordinary case. Display only: stored names are not changed.</summary>
public static partial class NameCase
{
    /// <summary>The "Capitalise Names" setting, kept up to date by the settings store.</summary>
    public static bool On { get; set; }

    private static readonly HashSet<string> Keep = new(StringComparer.Ordinal)
    {
        "BBC", "ITV", "STV", "UTV", "RTE", "HD", "SD", "FHD", "UHD", "HDR", "HEVC", "TV", "UK", "US", "USA", "UAE", "EU", "CNN", "CNBC",
        "NBC", "MSNBC", "ABC", "CBS", "PBS", "MTV", "VH", "HBO", "ESPN", "TNT", "TLC", "AMC", "QVC", "MUTV", "LFCTV", "VIP", "PPV",
        "NFL", "NBA", "NHL", "MLB", "UFC", "WWE", "DAZN", "II", "III", "IV",
    };

    // A word is letters and digits, with apostrophes inside it. A two-letter country tag before ':' or '|' is left alone.
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’]\p{L}+)*")]
    private static partial Regex Word();

    public static string Shown(string name) => On ? Capitalise(name) : name;

    public static string Capitalise(string name)
    {
        // Sizes such as 720p and 4k have small letters without the name being in mixed case.
        foreach (Match m in Word().Matches(name))
            if (!char.IsDigit(m.Value[0]) && m.Value.Any(char.IsLower)) return name;
        return Word().Replace(name, m =>
        {
            var w = m.Value;
            if (w.Length < 2 || w.Any(char.IsDigit) || Keep.Contains(w)) return w;
            if (w.Length == 2 && name.AsSpan(m.Index + 2).TrimStart() is var rest && rest.Length > 0 && rest[0] is ':' or '|') return w;
            return w[0] + w[1..].ToLowerInvariant();
        });
    }
}
