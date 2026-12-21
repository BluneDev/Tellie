using Tellie.Core.Settings;

namespace Tellie.App.Infrastructure;

public sealed record ThemeSpec(ThemeId Id, string Name, bool Dark, string Bg, string Panel, string Panel2, string Text, string Dim, string Accent, string Line, double Radius, string Font, double Size);

/// <summary>The themes and their colours, as data. A head turns a spec into its own brushes or styles.</summary>
public static class ThemeCatalogue
{
    private static readonly ThemeSpec[] Ported =
    {
        new(ThemeId.CelestialGlass, "Blue", true,  "#0B1020", "#141B33", "#1C2547", "#EEF2FF", "#9AA6C7", "#7C9BFF", "#2A3560", 14, "Segoe UI Variable Text", 14),
        new(ThemeId.CelestialQ,     "Midnight",     true,  "#07090F", "#0F131F", "#171D2E", "#F1F5F9", "#94A3B8", "#A78BFA", "#232B40", 10, "Segoe UI Variable Text", 14),
        new(ThemeId.CelestialPlus,  "Ocean",     true,  "#08121A", "#0E1E2B", "#142D40", "#E6F7FF", "#8FB4C9", "#22D3EE", "#1F4157", 12, "Segoe UI Variable Text", 14),
        new(ThemeId.CelestialRetro, "Neon", true,  "#1A1030", "#25184A", "#31205F", "#FFE9F8", "#C9A6D9", "#FF6EC7", "#4A2F7C", 2,  "Segoe UI", 14),
        new(ThemeId.TvFriend,       "Sunburst",       false, "#F28C28", "#F9AE5B", "#E07A12", "#2B1600", "#5A3300", "#7A2E00", "#C96E0E", 16, "Segoe UI", 16),
        new(ThemeId.Teletext,       "Terminal",        true,  "#000000", "#000000", "#101010", "#FFFFFF", "#00FFFF", "#FFFF00", "#00FF00", 0,  "Consolas", 15),
        new(ThemeId.LiquidGlass,    "Frost",    true,  "#0E1726", "#1B2A41", "#25395A", "#F2F8FF", "#A5B8D6", "#5EEAD4", "#35507A", 22, "Segoe UI Variable Display", 14),
        new(ThemeId.Xcube360,       "Lime",       true,  "#0A140A", "#122412", "#1B3A1B", "#EAF7E6", "#9CC490", "#9BE564", "#2C5A2C", 6,  "Segoe UI Semibold", 14),
        new(ThemeId.Gamestation,    "Indigo",     true,  "#0A0A23", "#15153D", "#1F1F57", "#F0F0FF", "#A0A0D8", "#0070D1", "#33337A", 8,  "Segoe UI", 14),
    };

    /// <summary>The colour themes first, then the others.</summary>
    public static readonly IReadOnlyList<ThemeSpec> All =
        ScreenPalettes.Colours.Select(FromPalette).Concat(Ported.Where(t => ScreenPalettes.For(t.Id) == null)).ToArray();

    private static ThemeSpec FromPalette(ThemeId id)
    {
        if (id == ThemeId.CelestialGlass) return Ported[0];
        var p = ScreenPalettes.For(id)!;
        var cell = Contrast.Over(p.Cell, p.Middle);
        return new ThemeSpec(id, p.Name, p.Dark, p.Middle, p.Card, cell, p.Text, Contrast.Over(Contrast.Faded(p.Text, 0x9E), p.Middle), p.Accent, cell, 14, "Segoe UI Variable Text", 14);
    }

    public static ThemeSpec Spec(ThemeId id) => All.First(t => t.Id == id);
}
