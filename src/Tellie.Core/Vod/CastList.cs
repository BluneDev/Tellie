using System.Text.RegularExpressions;

namespace Tellie.Core.Vod;

/// <summary>Who is in a film, from the single line of names a provider sends.</summary>
public static partial class CastList
{
    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Aside(); // "(voice)" and the like

    public static IReadOnlyList<string> Names(string? cast, int max = 12) =>
        (cast ?? "").Replace("N/A", "", StringComparison.OrdinalIgnoreCase).Split(new[] { ',', '/', ';', '|' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(max).ToList();

    /// <summary>TMDB's people when it knows any, or else the provider's names.</summary>
    public static IReadOnlyList<CastMember> Show(IReadOnlyList<CastMember> tmdb, string? provider) =>
        tmdb.Count > 0 ? tmdb : Names(provider).Select(n => new CastMember(n)).ToList();

    /// <summary>The first letters of the first and last words, to stand where there is no picture.</summary>
    public static string Initials(string name)
    {
        var words = Aside().Replace(name, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return "";
        var first = words[0][..1];
        return (words.Length == 1 ? first : first + words[^1][..1]).ToUpperInvariant();
    }
}
