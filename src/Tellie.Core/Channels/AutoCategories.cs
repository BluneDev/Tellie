using System.Text.RegularExpressions;

namespace Tellie.Core.Channels;

/// <summary>Genres in the guide, as on Android: "Sports", "News" and so on gather the playlist categories with that in the name.</summary>
public static partial class AutoCategories
{
    private static readonly (string Name, string[] Words)[] Genres =
    {
        ("Entertainment", new[] { "ENTERTAIN", "GENERAL", "VARIETY", "REALITY", "COMEDY", "24/7" }),
        ("Movies", new[] { "MOVIE", "CINEMA", "FILM", "KINO", "PELICUL" }),
        ("Sports", new[] { "SPORT", "FOOTBALL", "SOCCER", "NFL", "NBA", "NHL", "MLB", "UFC", "PPV", "F1", "CRICKET", "RUGBY", "GOLF", "TENNIS", "BOXING", "WWE", "DAZN", "FUTBOL" }),
        ("News", new[] { "NEWS", "NOTICIAS", "NACHRICHTEN", "ACTUALIT" }),
        ("Documentaries", new[] { "DOCU", "DOKU", "DOCS", "NATURE", "HISTORY", "SCIENCE" }),
        ("Kids", new[] { "KID", "CHILD", "CARTOON", "JUNIOR", "KINDER", "ENFANT", "INFANTIL" }),
        ("Music", new[] { "MUSIC", "MUSIK", "MUSIQUE" }),
        ("Religion", new[] { "RELIGIO", "FAITH", "CHRISTIAN", "ISLAM", "GOSPEL", "CHURCH" }),
        ("Shopping", new[] { "SHOP" }),
    };

    public static IReadOnlyList<string> Names { get; } = Genres.Select(g => g.Name).ToArray();

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex Between();

    /// <summary>A word of the category's name starts with one of the genre's words; a short word ("F1", "KID") may only be one letter longer.</summary>
    public static bool Matches(string genre, string categoryName)
    {
        var up = categoryName.ToUpperInvariant();
        var tokens = Between().Split(up);
        return Genres.First(g => g.Name == genre).Words.Any(w => w.Contains('/')
            ? up.Contains(w)
            : tokens.Any(t => t.StartsWith(w, StringComparison.Ordinal) && (w.Length > 3 || t.Length <= w.Length + 1)));
    }
}
