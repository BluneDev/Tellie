using System.Text.RegularExpressions;

namespace Tellie.Core.Epg;

/// <summary>
/// Looser keys for when a playlist and a guide spell the same channel differently: guide files shorten names
/// ("SkySp F1", "BBC One Lon HD", "BBCScotlandHD"). Only used after the exact name has failed.
/// </summary>
public static partial class GuideNames
{
    [GeneratedRegex(@"(?<=\p{L}{4})hd\b")] private static partial Regex JoinedHd();
    [GeneratedRegex(@"\buk\b")] private static partial Regex Country();
    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z])")] private static partial Regex CamelCase(); // "SkySp" → "Sky Sp"
    [GeneratedRegex(@"[\(\[\{][^\)\]\}]*[\)\]\}]")] private static partial Regex Bracketed();
    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")] private static partial Regex NonWord();

    /// <summary>A name's words for matching shortened ones: camel case split, brackets, quality tags and the country dropped. Null for fewer than two.</summary>
    public static string[]? Words(string name)
    {
        var plain = Bracketed().Replace(NameNormaliser.StripSymbols(CamelCase().Replace(name, " ").Replace("&", " and ").Replace("+", " plus ")), " ");
        var words = NonWord().Replace(plain.ToLowerInvariant(), " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(NameNormaliser.Normalise).Where(w => w.Length > 0 && w != "uk").ToArray(); // a quality tag alone normalises to nothing
        return words.Length >= 2 ? words : null;
    }

    /// <summary>
    /// Guides shorten words ("SkySp Action" for Sky Sports Action): as many words, the first the same, and each other the start
    /// of its counterpart (2+ letters). Numbers only equal, so "Sky Sports 1" never takes "Sky Sports 10".
    /// </summary>
    public static bool WordsFit(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count || a[0] != b[0]) return false;
        for (var i = 0; i < a.Count; i++)
        {
            var (x, y) = (a[i], b[i]);
            if (x == y) continue;
            if (x.Any(char.IsDigit) || y.Any(char.IsDigit) || Math.Min(x.Length, y.Length) < 2
                || !(x.StartsWith(y, StringComparison.Ordinal) || y.StartsWith(x, StringComparison.Ordinal))) return false;
        }
        return true;
    }

    private static readonly (Regex From, string To)[] Everywhere = Rules(("skysp", "sky sports "), ("fball", "football"), ("netwrk", "network"), ("chnl", "channel"),
        // "TNT Sport 1" in a playlist, "TNT Sports 1 HD" in the guide.
        ("sport", "sports"));

    // Regional short forms, only applied to BBC names: "ni" or "wal" elsewhere can mean something else.
    private static readonly (Regex From, string To)[] Regions = Rules(
        ("ne and c", "north east and cumbria"), ("n west", "north west"), ("s west", "south west"), ("s east", "south east"),
        ("e mid", "east midlands"), ("wm", "west midlands"), ("lon", "london"), ("sth", "south"), ("ni", "northern ireland"),
        ("wal", "wales"), ("scot", "scotland"), ("yorks", "yorkshire"));

    private static (Regex, string)[] Rules(params (string From, string To)[] rules) =>
        rules.Select(r => (new Regex($@"\b{r.From}\b", RegexOptions.Compiled), r.To)).ToArray();

    public static string Key(string name)
    {
        var s = JoinedHd().Replace(name.ToLowerInvariant().Replace("&", " and "), "");
        foreach (var (from, to) in Everywhere) s = from.Replace(s, to);
        if (s.StartsWith("bbc", StringComparison.Ordinal))
            foreach (var (from, to) in Regions) s = from.Replace(s, to);
        return NameNormaliser.Normalise(s);
    }

    /// <summary>Keys to try for a playlist channel, closest first.</summary>
    public static IEnumerable<string> Candidates(string channelName)
    {
        var key = Key(channelName);
        yield return key;
        var withoutCountry = Key(Country().Replace(channelName.ToLowerInvariant(), " "));
        if (withoutCountry != key) yield return withoutCountry;
        if (withoutCountry == "bbc1") yield return "bbc1london"; // no region given
    }
}
