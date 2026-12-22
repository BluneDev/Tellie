using System.Globalization;
using System.Text;
using Tellie.Core.Models;

namespace Tellie.Core.Recording;

public enum RuleKind { Series, Keyword }

/// <summary>Record every showing of a title on one channel (Series), or anything with some text in its title or description (Keyword).</summary>
public sealed record RecordingRule(long Id, RuleKind Kind, string Text, long? ChannelId = null, int? StartMinuteOfDay = null, bool Enabled = true,
    /* Kept as a series rule on a Dispatcharr server, which makes its recordings: never scheduled here. */ bool Server = false);

public static class RecordingRules
{
    /// <summary>Lower case, without accents, spaces trimmed and squeezed: how titles are compared.</summary>
    public static string Normalise(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(ch));
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static bool Matches(RecordingRule rule, Programme p, TimeZoneInfo local)
    {
        if (!rule.Enabled) return false;
        var text = Normalise(rule.Text);
        if (text.Length == 0) return false;
        if (rule.StartMinuteOfDay is { } minute)
        {
            var start = TimeZoneInfo.ConvertTime(p.StartTime, local);
            if (Math.Abs(start.Hour * 60 + start.Minute - minute) > 1) return false;
        }
        return rule.Kind switch
        {
            RuleKind.Series => (rule.ChannelId is null || rule.ChannelId == p.ChannelId) && Normalise(p.Title) == text,
            _ => Normalise(p.Title + " " + p.Desc).Contains(text, StringComparison.Ordinal),
        };
    }

    /// <summary>The programmes to schedule now: matching a rule, not begun, not already scheduled, and each showing once however many channels carry it.</summary>
    public static IReadOnlyList<Programme> PlanNew(IEnumerable<RecordingRule> rules, IEnumerable<Programme> upcoming,
        ISet<(long ChannelId, long Start)> alreadyScheduled, DateTimeOffset now, TimeZoneInfo local, IEnumerable<(string Title, long Start)>? heldShowings = null)
    {
        var rulesList = rules.ToList();
        var nowMs = now.ToUnixTimeMilliseconds();
        // A showing recorded on one channel by an earlier run is not recorded again from another channel.
        var seen = new HashSet<(string Title, long Start)>((heldShowings ?? Array.Empty<(string, long)>()).Select(h => (Normalise(h.Title), h.Start)));
        var plan = new List<Programme>();
        foreach (var p in upcoming.OrderBy(p => p.Start))
        {
            if (p.Start <= nowMs || alreadyScheduled.Contains((p.ChannelId, p.Start))) continue;
            if (!rulesList.Any(r => Matches(r, p, local))) continue;
            if (!seen.Add((Normalise(p.Title), p.Start))) continue;
            plan.Add(p);
        }
        return plan;
    }
}
