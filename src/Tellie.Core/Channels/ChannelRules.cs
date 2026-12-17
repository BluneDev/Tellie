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

    /// <summary>Applies a playlist's name clean-up list: one entry per line, text removed from every name.</summary>
    public static string StripNames(string name, string stripList, bool removeSymbols = false)
    {
        if (removeSymbols) name = NameNormaliser.StripSymbols(name);
        foreach (var raw in stripList.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            name = Regex.Replace(name, Regex.Escape(raw), "", RegexOptions.IgnoreCase);
        return Regex.Replace(name, @"\s{2,}", " ").Trim(' ', '-', ':', '|');
    }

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
