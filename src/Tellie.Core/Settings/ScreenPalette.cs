using System.Globalization;

namespace Tellie.Core.Settings;

/// <summary>
/// The colours of one screen theme, as #RRGGBB or #AARRGGBB. Top, Middle and Bottom are the background gradient.
/// Kept here rather than in the app so that readability can be tested.
/// </summary>
public sealed record ScreenPalette(string Name, bool Dark, string Top, string Middle, string Bottom, string Glow, string Text,
    string Focus, string OnFocus, string Cursor, string Cell, string CellDim, string Page, string Card, string Panel, string Menu, string Accent)
{
    /// <summary>A theme whose accent would turn muddy over its own cells names another colour for <see cref="Played"/>.</summary>
    public string? PlayedShade { get; init; }
    /// <summary>The wash over the part of a programme already shown.</summary>
    public string Played => PlayedShade ?? Accent;
}

public static class ScreenPalettes
{
    private static readonly Dictionary<ThemeId, ScreenPalette> All = new()
    {
        // Blue is the original look, unchanged; Purple is the default and is listed first.
        [ThemeId.CelestialGlass] = new("Blue", true, "#0A1753", "#1A39A6", "#3459CA", "#5978A0FF", "#EEF2FF", "#EEF3FF", "#0A1753",
            "#8C7891AA", "#8C3F63CF", "#59365ABD", "#0A1440", "#16245E", "#F0071040", "#F2101A3A", "#E5A00D") { PlayedShade = "#A8C4FF" }, // amber over blue reads as grey
        [ThemeId.Green] = new("Green", true, "#04201A", "#0A4632", "#12694A", "#4D5CE0A8", "#EFFFF7", "#ECFFF5", "#04201A",
            "#8C6FA890", "#8C228C60", "#59237F5A", "#051A14", "#0C3326", "#F0041C15", "#F20C2A20", "#FFC53D"),
        [ThemeId.Red] = new("Red", true, "#24060A", "#560E17", "#821723", "#4DFF7A6B", "#FFF2F2", "#FFF1F1", "#24060A",
            "#8CB07880", "#8CB93644", "#59962B37", "#1C0508", "#3A0D13", "#F0200609", "#F22E0B11", "#FFC53D"),
        [ThemeId.Black] = new("Black", true, "#000000", "#030304", "#0B0C0F", "#1AFFFFFF", "#F2F3F5", "#F2F3F5", "#000000",
            "#FF33363F", "#FF1C1E25", "#FF121318", "#000000", "#141519", "#F5070709", "#F7111216", "#FFB020"),
        [ThemeId.White] = new("White", false, "#FFFFFF", "#F5F7FB", "#E9EDF5", "#141D4ED8", "#101828", "#1D4ED8", "#FFFFFF",
            "#331D4ED8", "#FFDFE5F1", "#FFECEFF6", "#F5F7FB", "#FFFFFF", "#FAFFFFFF", "#FCFFFFFF", "#1D4ED8"),
        [ThemeId.Purple] = new("Purple", true, "#160833", "#290F52", "#431454", "#59B03FCC", "#F8F3FF", "#F7F1FF", "#2A1065",
            "#8CB794E8", "#8C7444D6", "#595A32A8", "#0E051D", "#200D3E", "#F00E0420", "#F2180A32", "#A974FF"),
        [ThemeId.Slate] = new("Slate", true, "#0E1115", "#1F252E", "#323B47", "#268FA3BF", "#EEF1F5", "#EEF1F5", "#0E1115",
            "#8C8593A6", "#8C4A576A", "#593D4858", "#0E1115", "#1E242D", "#F00B0E12", "#F2171C23", "#5EEAD4"),
    };

    public static IReadOnlyList<ThemeId> Colours { get; } =
        new[] { ThemeId.Purple, ThemeId.CelestialGlass, ThemeId.Green, ThemeId.Red, ThemeId.Black, ThemeId.White, ThemeId.Slate };

    /// <summary>Null for the other themes, which are built from their few base colours.</summary>
    public static ScreenPalette? For(ThemeId id) => All.GetValueOrDefault(id);
}

/// <summary>Readability between two colours, as the web accessibility rules define it (1 to 21; 4.5 suits body text).</summary>
public static class Contrast
{
    /// <summary>A see-through first colour is mixed onto the second before it is measured.</summary>
    public static double Ratio(string a, string b)
    {
        double one = Luminance(Over(a, b)), two = Luminance(b);
        return (Math.Max(one, two) + 0.05) / (Math.Min(one, two) + 0.05);
    }

    /// <summary>A see-through colour as it appears on a solid one.</summary>
    public static string Over(string top, string bottom)
    {
        var (alpha, r, g, b) = Parts(top);
        var (_, br, bg, bb) = Parts(bottom);
        int Mix(int above, int below) => (int)Math.Round((above * alpha + below * (255 - alpha)) / 255.0);
        return $"#{Mix(r, br):X2}{Mix(g, bg):X2}{Mix(b, bb):X2}";
    }

    public static string Faded(string colour, byte alpha)
    {
        var (_, r, g, b) = Parts(colour);
        return $"#{alpha:X2}{r:X2}{g:X2}{b:X2}";
    }

    private static double Luminance(string colour)
    {
        var (_, r, g, b) = Parts(colour);
        static double Linear(int v) { var c = v / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        return 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
    }

    private static (int A, int R, int G, int B) Parts(string colour)
    {
        var hex = colour.TrimStart('#');
        if (hex.Length == 6) hex = "FF" + hex;
        var v = uint.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return ((int)(v >> 24), (int)(v >> 16 & 255), (int)(v >> 8 & 255), (int)(v & 255));
    }
}
