namespace Tellie.Data;

/// <summary>
/// "Hide Adult Content": SQL tests for the adult categories and titles a playlist carries. A category counts by its name (XXX, Porn, Erotic,
/// X-Rated, NSFW, 18+, "for adults", "adult movies" and the like; "Adult Swim" is a cartoon channel and does not). A title counts only when it
/// is tagged, as in "[XXX]" or "(XXX)", because a bare "xxx" also names ordinary films. Names are matched, not content, so a few can slip
/// through or be caught wrongly.
/// </summary>
public static class AdultFilter
{
    private static readonly string[] Words = { "xxx", "porn", "erotic", "x-rated", "x rated", "nsfw", "18+", "adults only", "adult only", "for adults", "adult movie", "adult film", "adult content", "adult vod", "adult channel" };

    /// <summary>True for a category name (the same test the SQL makes, for tests and the app).</summary>
    public static bool IsAdultCategory(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (Words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))) return true;
        return name.Contains("adult", StringComparison.OrdinalIgnoreCase) && !IsAdultSwim(name);
    }

    /// <summary>Tagged titles: "[XXX]", "(XXX)", or a leading "XXX -" as playlists write them ("XXX - Name (2025)"). A bare "XXX: State of the Union" is a film.</summary>
    public static bool IsAdultTitle(string? name) => !string.IsNullOrEmpty(name) && (name.Contains("[xxx]", StringComparison.OrdinalIgnoreCase) || name.Contains("(xxx)", StringComparison.OrdinalIgnoreCase)
        || name.TrimStart().StartsWith("xxx -", StringComparison.OrdinalIgnoreCase) || name.TrimStart().StartsWith("xxx |", StringComparison.OrdinalIgnoreCase));

    private static bool IsAdultSwim(string name) => name.Contains("adult swim", StringComparison.OrdinalIgnoreCase) || name.Contains("adult-swim", StringComparison.OrdinalIgnoreCase) || name.Contains("adultswim", StringComparison.OrdinalIgnoreCase);

    /// <summary>A SQL condition that is true when the category named by <paramref name="column"/> is adult.</summary>
    public static string Category(string column)
    {
        var c = $"COALESCE({column},'')";
        return "(" + string.Join(" OR ", Words.Select(w => $"{c} LIKE '%{w}%'")) + $" OR ({c} LIKE '%adult%' AND {c} NOT LIKE '%adult swim%' AND {c} NOT LIKE '%adult-swim%' AND {c} NOT LIKE '%adultswim%'))";
    }

    public static string Title(string column) => $"(COALESCE({column},'') LIKE '%[xxx]%' OR COALESCE({column},'') LIKE '%(xxx)%' OR LTRIM(COALESCE({column},'')) LIKE 'xxx -%' OR LTRIM(COALESCE({column},'')) LIKE 'xxx |%')";
}
