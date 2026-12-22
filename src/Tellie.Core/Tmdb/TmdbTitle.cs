using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tellie.Core.Tmdb;

/// <summary>A playlist's name for a film, "EN - Dune: Part Two (2024) [4K]", as TMDB would write it.</summary>
public static partial class TmdbTitle
{
    // Only known tags: "CSI: Miami" and "FBI: Most Wanted" are titles.
    [GeneratedRegex(@"^\s*(?:\|[^|]{1,12}\|\s*|\[[^\]]{1,12}\]\s*|(?:(?:EN|UK|US|USA|FR|DE|NL|ES|IT|PL|TR|AR|PT|BR|SE|NO|DK|FI|GR|RO|BG|HU|CZ|SK|RS|HR|AL|RU|IN|PK|IR|EXYU|MULTI|LAT|LATINO|VOSTFR|4K|UHD|FHD|HD|NF|AMZ|DSNP|ATVP|HBO)(?:[-+/ ](?:EN|UK|US|FR|DE|NL|ES|IT|SUB|4K|UHD|FHD|HD))?)\s*(?:\||:|\s-)\s*)")]
    private static partial Regex Tag();

    [GeneratedRegex(@"[\(\[]((?:19|20)\d{2})[\)\]]")]
    private static partial Regex BracketYear();

    [GeneratedRegex(@"(?<=\S)\s*(?:\([^)]*\)|\[[^\]]*\])")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"(?:\s+[-|]?\s*(?:4K|UHD|FHD|HD|SD|HEVC|H265|X265|1080P|720P|2160P|HDR|MULTI(?:[- ]?SUBS?)?|DUAL(?:[- ]?AUDIO)?|SUBBED|DUBBED))+\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Quality();

    [GeneratedRegex(@"\s+-\s+((?:19|20)\d{2})\s*$")]
    private static partial Regex DashYear();

    public static (string Title, int? Year) Clean(string name, int? year)
    {
        var s = name.Trim();
        for (var i = 0; i < 3; i++)
        {
            var next = Tag().Replace(s, "", 1);
            if (next == s || next.Length == 0) break;
            s = next;
        }
        var y = year is > 1800 ? year : null;
        if (BracketYear().Match(s) is { Success: true } b) y ??= int.Parse(b.Groups[1].Value, CultureInfo.InvariantCulture);
        s = Bracketed().Replace(s, "");
        s = Quality().Replace(s, "");
        if (DashYear().Match(s) is { Success: true } d) { y ??= int.Parse(d.Groups[1].Value, CultureInfo.InvariantCulture); s = s[..d.Index]; }
        // "Dune 2021" when the playlist also says 2021; "Blade Runner 2049" and "1917" are left alone.
        if (y is { } known && s.EndsWith(" " + known, StringComparison.Ordinal)) s = s[..^5];
        return (s.Trim(' ', '-', '|', ':'), y);
    }

    /// <summary>What two spellings of one title have in common: letters and digits, no accents, "&amp;" as "and".</summary>
    public static string Key(string title)
    {
        var b = new StringBuilder(title.Length);
        foreach (var c in title.Replace("&", " and ").Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) b.Append(char.ToLowerInvariant(c));
        return b.ToString();
    }
}
