using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tellie.Core.Epg;

/// <summary>
/// Reduces a channel name to a comparison key: case, spaces, accents, punctuation, quality tags and
/// number words ("BBC One HD" == "bbc 1") do not matter.
/// </summary>
public static partial class NameNormaliser
{
    private static readonly string[] QualityTags =
    {
        "uhd", "fhd", "4k", "8k", "hd", "sd", "hevc", "h265", "h264", "raw", "hdr", "1080p", "720p", "1080i", "50fps", "60fps", "lq", "hq",
    };

    private static readonly Dictionary<string, string> NumberWords = new()
    {
        ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4", ["five"] = "5",
        ["six"] = "6", ["seven"] = "7", ["eight"] = "8", ["nine"] = "9", ["ten"] = "10",
    };

    [GeneratedRegex(@"[\(\[\{][^\)\]\}]*[\)\]\}]")] private static partial Regex Bracketed();
    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")] private static partial Regex NonWord();

    /// <summary>Strips diacritics, superscripts and circled letters (ᴿᴬᵂ, ⓋⒾⓅ) to plain text.</summary>
    public static string StripSymbols(string s)
    {
        var d = s.Normalize(NormalizationForm.FormKC).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (cat is UnicodeCategory.OtherSymbol or UnicodeCategory.MathSymbol or UnicodeCategory.ModifierSymbol) { sb.Append(' '); continue; }
            sb.Append(ch);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    public static string Normalise(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        // "&" and "+" mean something ("ITV2 +1"), so expand them before symbols are stripped.
        var s = StripSymbols(name.Replace("&", " and ").Replace("+", " plus ")).ToLowerInvariant();
        s = Bracketed().Replace(s, " ");
        var tokens = NonWord().Replace(s, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(tokens.Length);
        foreach (var t in tokens)
        {
            if (QualityTags.Contains(t)) continue;
            kept.Add(NumberWords.TryGetValue(t, out var n) ? n : t);
        }
        return string.Concat(kept);
    }

    /// <summary>Resolution rank for merging duplicates: higher plays first.</summary>
    public static int QualityRank(string? name)
    {
        if (string.IsNullOrEmpty(name)) return 2;
        var s = name.ToLowerInvariant();
        if (Regex.IsMatch(s, @"\b(4k|uhd|2160p?)\b")) return 5;
        if (Regex.IsMatch(s, @"\braw\b")) return 4;
        if (Regex.IsMatch(s, @"\b(fhd|1080[pi]?)\b")) return 3;
        if (Regex.IsMatch(s, @"\b(hd|720p?)\b")) return 2;
        if (Regex.IsMatch(s, @"\b(sd|lq)\b")) return 1;
        return 2;
    }
}
