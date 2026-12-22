using System.Text.RegularExpressions;
using Tellie.Core.Epg;
using Tellie.Core.Models;

namespace Tellie.Core.Channels;

public enum NameRuleType { FindReplace, Regex }

public sealed record NameRule(NameRuleType Type, string Pattern, string Replacement = "", bool Enabled = true);

public static class ChannelRules
{
    /// <summary>Order within a category: by the user's own order (Manual), A-Z, or the playlist's own order (number, then as listed).</summary>
    public static IEnumerable<Channel> Sort(IEnumerable<Channel> channels, SortBy by) => by switch
    {
        SortBy.Az => channels.OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase),
        SortBy.Manual => channels.OrderBy(c => c.SortOrder ?? int.MaxValue).ThenBy(c => c.DisplayNumber ?? int.MaxValue),
        _ => channels.OrderBy(c => c.DisplayNumber ?? int.MaxValue),
    };

    /// <summary>
    /// Merges duplicates (HD/4K/RAW copies of one channel) into one head channel that plays the best version.
    /// Returns (memberId, headId) pairs. Without <paramref name="across"/> only channels in the same category merge.
    /// </summary>
    public static List<(long Member, long Head)> FindMerges(IEnumerable<Channel> channels, bool across, bool preferHigherQuality = true)
    {
        var result = new List<(long, long)>();
        var groups = channels.Where(c => !c.Hidden && c.MergedInto == null)
            .GroupBy(c => (across ? 0L : c.CategoryId ?? -1, NameNormaliser.Normalise(c.Name)))
            .Where(g => g.Key.Item2.Length > 0 && g.Count() > 1);
        foreach (var g in groups)
        {
            var ordered = preferHigherQuality
                ? g.OrderByDescending(c => NameNormaliser.QualityRank(c.Name)).ThenBy(c => c.Id).ToList()
                : g.OrderBy(c => c.Id).ToList();
            var head = ordered[0];
            foreach (var m in ordered.Skip(1)) result.Add((m.Id, head.Id));
        }
        return result;
    }

    /// <summary>
    /// The order a merged channel's sources are tried in: by the quality in the name, and at the same quality one seen to run
    /// at 50 frames a second before one at 25. Otherwise as given (the head first).
    /// </summary>
    public static List<Channel> OrderSources(IEnumerable<Channel> sources, IReadOnlyCollection<long> smooth) =>
        sources.OrderByDescending(c => NameNormaliser.QualityRank(c.Name)).ThenByDescending(c => smooth.Contains(c.Id)).ToList();

    /// <summary>
    /// Applies a playlist's name clean-up list (comma or line separated text removed from every name) and, with
    /// <paramref name="removeSymbols"/>, takes out decoration: raised tags, emblems, runs of #### and dividing bars.
    /// </summary>
    public static string StripNames(string name, string stripList, bool removeSymbols = false) =>
        Clean(name, stripList, removeSymbols, keepTags: false);

    /// <summary>A film, series or episode title without the playlist's words to remove. With none in it, it stays exactly as sent.</summary>
    public static string CleanTitle(string title, string stripList)
    {
        if (!Words(stripList).Any(w => w.IsMatch(title))) return title;
        var clean = Clean(title, stripList, removeSymbols: false, keepTags: false);
        return clean.Length == 0 ? title : clean;
    }

    // Each entry as a whole word: "EN -" mustn't cut into "Citizen - Kane".
    private static IEnumerable<Regex> Words(string stripList) =>
        stripList.Split(new[] { ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(e => new Regex(
            (char.IsLetterOrDigit(e[0]) ? @"(?<![\p{L}\p{N}])" : "") + Regex.Escape(e) + (char.IsLetterOrDigit(e[^1]) ? @"(?![\p{L}\p{N}])" : ""), RegexOptions.IgnoreCase));

    /// <summary>
    /// Cleans category names together: where dropping the raised tags would leave two with the same name
    /// (the HD and HEVC versions of one group, say), those keep their tags as ordinary text.
    /// </summary>
    public static IReadOnlyList<string> CleanCategoryNames(IReadOnlyList<string> names, string stripList, bool removeSymbols)
    {
        var clean = names.Select(n => Clean(n, stripList, removeSymbols, keepTags: false)).ToList();
        var shared = clean.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < clean.Count; i++)
            if (shared.Contains(clean[i])) clean[i] = Clean(names[i], stripList, removeSymbols, keepTags: true);
        return clean;
    }

    private static string Clean(string name, string stripList, bool removeSymbols, bool keepTags)
    {
        // The user's own entries first, so that "UK|" still matches before the bar is tidied away.
        foreach (var word in Words(stripList))
            name = word.Replace(name, "");
        if (removeSymbols) name = Undecorate(name, keepTags);
        return Regex.Replace(name, @"\s{2,}", " ").Trim(' ', '-', ':', '|', '/');
    }

    private static string Undecorate(string name, bool keepTags)
    {
        if (!keepTags) name = Regex.Replace(name, @"[\u2070-\u209F\u00B2\u00B3\u00B9]+\s*FPS\b", "", RegexOptions.IgnoreCase);
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (keepTags) words = words.Select(w => string.Concat(w.Select(c => IsRaised(c) ? c.ToString().Normalize(System.Text.NormalizationForm.FormKC).ToUpperInvariant() : c.ToString()))).ToList();
        else words.RemoveAll(w => w.Any(IsRaised) && w.All(c => IsRaised(c) || !char.IsLetterOrDigit(c))); // e.g. ᴴᴰ/ᴿᴬᵂ
        var text = new string(string.Join(' ', words).Where(c => keepTags || !IsRaised(c))
            // ASCII symbols such as + and & carry meaning; others are emblems.
            .Select(c => c == '|' || c > 127 && char.IsSymbol(c) || char.IsSurrogate(c) ? ' ' : c).ToArray());
        return Regex.Replace(text, @"[#*=~_•▬━]{2,}", " ");
    }

    /// <summary>Superscript and small-capital letters and digits, used by providers as quality tags.</summary>
    private static bool IsRaised(char c) =>
        c is >= '\u02B0' and <= '\u02FF' or >= '\u1D2C' and <= '\u1D7F' or >= '\u1D9B' and <= '\u1DBF' or >= '\u2070' and <= '\u209F'
            or '\u00B2' or '\u00B3' or '\u00B9' or '\u2C7C' or '\u2C7D';

    public static string ApplyRules(string name, IEnumerable<NameRule> rules)
    {
        foreach (var r in rules.Where(r => r.Enabled && r.Pattern.Length > 0))
        {
            try
            {
                name = r.Type == NameRuleType.Regex
                    ? Regex.Replace(name, r.Pattern, r.Replacement, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200))
                    : name.Replace(r.Pattern, r.Replacement, StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { /* a bad user regex must not break loading */ }
            catch (RegexMatchTimeoutException) { }
        }
        return name.Trim();
    }

    /// <summary>"UK: BBC One", "|UK| BBC One" -> "BBC One". Header rows like "#### SPORT ####" are detected for hiding.</summary>
    public static bool IsHeaderChannel(string name) =>
        Regex.IsMatch(name.Trim(), @"^[\s#*=\-_~|•▬━]{2,}.*[#*=\-_~|•▬━]{2,}\s*$") || Regex.IsMatch(name.Trim(), @"^[#*=\-_~|•▬━]{3,}");
}
