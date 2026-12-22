using Avalonia.Controls;

namespace Tellie.App.Linux;

/// <summary>
/// The colour of a piece of text, by name. It is a style class, not a bound value, so that a row can turn its text dark
/// when it takes the white focus highlight (see App.axaml).
/// </summary>
public static class Ink
{
    public static T Use<T>(T text, string key) where T : TextBlock
    {
        text.Classes.Remove("ink-text"); text.Classes.Remove("ink-dim"); text.Classes.Remove("ink-accent");
        text.Classes.Add(key switch { "Dim" => "ink-dim", "Accent" => "ink-accent", _ => "ink-text" });
        return text;
    }
}
