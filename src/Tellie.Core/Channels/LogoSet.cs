using System.Text.RegularExpressions;
using Tellie.Core.Epg;

namespace Tellie.Core.Channels;

/// <summary>
/// Finds a channel's picture in a free logo set laid out as countries/&lt;country&gt;/name-xx.png. Only the viewer's own
/// country is searched, and only a certain match counts: a missing logo is better than another channel's.
/// </summary>
public static partial class LogoSet
{
    [GeneratedRegex(@"^\s*[A-Z]{2,4}\s*[:|]\s*")] private static partial Regex CountryPrefix();
    [GeneratedRegex(@"\b(london|north|south|east|west|midlands|yorkshire)\b", RegexOptions.IgnoreCase)] private static partial Regex Region();
    [GeneratedRegex(@"\+\s*1\b")] private static partial Regex PlusOne();
    [GeneratedRegex(@"[\s&*#|•·\-]+$")] private static partial Regex Trailing();
    // A name of two words or more followed by a number: "SKY SPORTS 2 HD".
    [GeneratedRegex(@"^\s*(?<family>[^\d\W]+(?:\s+[^\d\W]+)+)\s+\d{1,2}(?:\s+(?:SD|HD|FHD|UHD|4K))?\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex Numbered();
    [GeneratedRegex(@"\bsport\b", RegexOptions.IgnoreCase)] private static partial Regex Sport();

    /// <summary>Normalised name to the picture's path, for one country.</summary>
    public static IReadOnlyDictionary<string, string> Build(IEnumerable<string> paths, string country)
    {
        var own = $"countries/{country}/";
        var set = new Dictionary<string, string>();
        // Plain pictures first: the ones in sub-folders carry HD badges and the like.
        foreach (var path in paths.Where(p => p.StartsWith(own, StringComparison.Ordinal) && p.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(p => p.Count(c => c == '/')).ThenBy(p => p, StringComparer.Ordinal))
        {
            var words = Path.GetFileNameWithoutExtension(path).Split('-');
            if (words.Length > 1 && words[^1].Length == 2) words = words[..^1]; // the country code that ends every name
            set.TryAdd(NameNormaliser.Normalise(string.Join(' ', words)), path);
        }
        return set;
    }

    public static string? Match(IReadOnlyDictionary<string, string> set, string channelName)
    {
        var name = Trailing().Replace(CountryPrefix().Replace(channelName, ""), "");
        foreach (var candidate in Candidates(name))
        {
            var key = NameNormaliser.Normalise(candidate);
            if (key.Length > 0 && set.TryGetValue(key, out var path)) return path;
        }
        return null;
    }

    // The name as given comes first, then ever plainer readings of it.
    private static IEnumerable<string> Candidates(string name)
    {
        yield return name;
        if (PlusOne().IsMatch(name))
        {
            yield return PlusOne().Replace(name, " plus"); // "channel-4-plus"
            name = PlusOne().Replace(name, " ");           // else the channel it repeats
            yield return name;
        }
        yield return Region().Replace(name, " ");
        if (name.Contains('/')) yield return name.Split('/')[0]; // "BBC 4 / CBEEBIES": one picture for two channels

        if (Sport().IsMatch(name)) // providers write "TNT SPORT 1" as often as "TNT SPORTS 1"
            yield return Sport().Replace(name, "sports");

        // Last, the family's own picture for a numbered channel that has none: the number is in the name beside it.
        if (Numbered().Match(name) is { Success: true } numbered)
        {
            var family = numbered.Groups["family"].Value;
            yield return family + " icon"; // the plain mark; the bare name can be a badge for one quality
            yield return family;
        }
    }
}
