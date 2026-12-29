namespace Tellie.Core.Settings;

/// <summary>The languages offered for the sound of films and series.</summary>
public static class AudioLanguages
{
    /// <summary>Code saved in settings, the name shown (in the language itself), and the other codes files use for it.</summary>
    public static readonly IReadOnlyList<(string Code, string Name, string Others)> All = new[]
    {
        ("en", "English", "eng"), ("fr", "Français", "fre,fra"), ("de", "Deutsch", "ger,deu"), ("es", "Español", "spa"),
        ("it", "Italiano", "ita"), ("pt", "Português", "por"), ("nl", "Nederlands", "dut,nld"), ("pl", "Polski", "pol"),
        ("tr", "Türkçe", "tur"), ("ru", "Русский", "rus"), ("ar", "العربية", "ara"), ("hi", "हिन्दी", "hin"),
        ("ja", "日本語", "jpn"), ("ko", "한국어", "kor"), ("zh", "中文", "chi,zho"),
    };

    /// <summary>The subtitle languages offered, by the English name the player gives a track ("English - [French]").</summary>
    public static readonly IReadOnlyList<string> Subtitles = new[]
    {
        "English", "French", "German", "Spanish", "Italian", "Portuguese", "Dutch", "Polish", "Turkish", "Russian", "Arabic", "Hindi", "Japanese", "Korean", "Chinese",
    };

    /// <summary>The choices for a subtitle language: none, those above, and whatever was typed before if it is something else.</summary>
    public static IEnumerable<(string Name, string Value)> SubtitleChoices(string current) =>
        Subtitles.Select(n => (n, n)).Prepend(("Any", ""))
            .Concat(current.Length > 0 && !Subtitles.Contains(current) ? new[] { (current, current) } : Array.Empty<(string, string)>());

    /// <summary>Every code the player should accept for <paramref name="code"/>; null = leave the file's own choice.</summary>
    public static string? ForPlayer(string? code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        var known = All.FirstOrDefault(l => l.Code == code);
        return known.Code == null ? code : $"{code},{known.Others}";
    }
}
