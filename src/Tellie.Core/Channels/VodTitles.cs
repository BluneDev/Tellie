using System.Text.RegularExpressions;

namespace Tellie.Core.Channels;

/// <summary>Tags providers put before film and series titles.</summary>
public static partial class VodTitles
{
    /// <summary>Settings › Movies and Series › Remove Title Prefixes; kept in step by the settings store.</summary>
    public static bool Tidy { get; set; }

    // "TOP - ", "NF | ", "[EN] ", "|UK| ", and two-letter "UK: " only: a longer word before a colon is often the title ("TRON: Legacy").
    [GeneratedRegex(@"^(?:[\[(|]?[A-Z0-9+]{2,5}[\])|]?\s*[-|]\s+|[A-Z]{2}:\s*|[\[(|][A-Z0-9+]{2,5}[\])|]\s*)")]
    private static partial Regex Tag();

    public static string Shown(string name) => Tidy ? Strip(name) : name;

    /// <summary>At most two tags; the name as it was if nothing would be left.</summary>
    public static string Strip(string name)
    {
        var rest = Tag().Replace(Tag().Replace(name, "", 1), "", 1);
        return string.IsNullOrWhiteSpace(rest) ? name : rest;
    }
}
