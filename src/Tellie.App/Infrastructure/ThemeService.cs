using System.Windows;
using System.Windows.Media;
using Tellie.Core.Settings;
using Wpf.Ui.Appearance;

namespace Tellie.App.Infrastructure;

public sealed record ThemeSpec(ThemeId Id, string Name, bool Dark, string Bg, string Panel, string Panel2, string Text, string Dim, string Accent, string Line, double Radius, string Font, double Size);

/// <summary>
/// The colour themes (ScreenPalette) and the nine themes ported from the original are variants of one layout (the original app's themes are different screens;
/// see docs/PLAN.md). Brushes are replaced in the application resources so every DynamicResource updates at once.
/// </summary>
public sealed class ThemeService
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

    private static readonly Dictionary<ThemeColour, string> Accents
 = new()
    {
        [ThemeColour.Purple] = "#8B5CF6", [ThemeColour.Teal] = "#14B8A6", [ThemeColour.Green] = "#22C55E",
        [ThemeColour.Red] = "#EF4444", [ThemeColour.Graphite] = "#94A3B8",
    };

    public static Color Parse(string hex, Color fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex.Trim()); } catch { return fallback; }
    }

    public static ThemeSpec Spec(ThemeId id) => All.First(t => t.Id == id);

    public void Apply(AppSettings s)
    {
        var spec = Spec(s.Theme);
        var dark = spec.Dark || s.ThemeDark && ScreenPalettes.For(s.Theme) == null;
        string bg = spec.Bg, panel = spec.Panel, panel2 = spec.Panel2, text = spec.Text, dim = spec.Dim, line = spec.Line;
        if (!spec.Dark && s.ThemeDark && ScreenPalettes.For(s.Theme) == null) { bg = "#10141C"; panel = "#1A202C"; panel2 = "#242C3C"; text = "#F1F5F9"; dim = "#9AA5B8"; line = "#2F3A50"; }
        // Sunburst's dark version stays orange: a deep burnt orange, not the blue-grey the other themes share.
        if (spec.Id == ThemeId.TvFriend && s.ThemeDark && ScreenPalettes.For(s.Theme) == null) { bg = "#2E1503"; panel = "#43200A"; panel2 = "#5A2D0E"; text = "#FFE8CC"; dim = "#E2B585"; line = "#7A4212"; }

        var accent = spec.Accent;
        if (s.ThemeColour == ThemeColour.Custom) accent = s.CustomColours.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? accent;
        else if (Accents.TryGetValue(s.ThemeColour, out var a)) accent = a;
        var accentColour = Parse(accent, Colors.CornflowerBlue);

        var r = Application.Current.Resources;
        void Brush(string key, string hex) { var b = new SolidColorBrush(Parse(hex, Colors.Gray)); b.Freeze(); r[key] = b; }
        Brush("Bg", bg); Brush("Panel", panel); Brush("Panel2", panel2); Brush("TextBrush", text); Brush("Dim", dim); Brush("Line", line);
        var ab = new SolidColorBrush(accentColour); ab.Freeze(); r["Accent"] = ab;
        var lum = (0.299 * accentColour.R + 0.587 * accentColour.G + 0.114 * accentColour.B) / 255;
        var onAccent = new SolidColorBrush(lum > 0.6 ? Colors.Black : Colors.White); onAccent.Freeze(); r["OnAccent"] = onAccent;
        Brush("Live", "#EF4444");
        ApplyTv(r, s.Theme, spec, bg, panel, panel2, text, accentColour, s.ThemeColour == ThemeColour.Default);

        r["Radius"] = new CornerRadius(spec.Radius);
        r["SmallRadius"] = new CornerRadius(Math.Max(0, spec.Radius / 2));
        r["UiFont"] = new FontFamily(spec.Font);
        r["BaseSize"] = spec.Size;

        // The main window and the pop-out are see-through, so the video window behind them shows. Applying a theme paints every
        // open window's background solid, which hides the picture (only the sound is left) until the app is restarted.
        var seeThrough = Application.Current.Windows.Cast<Window>().Where(w => w.AllowsTransparency).Select(w => (Window: w, w.Background)).ToList();
        var theme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(theme, Wpf.Ui.Controls.WindowBackdropType.None, false);
        ApplicationAccentColorManager.Apply(accentColour, theme, false);
        foreach (Window w in Application.Current.Windows) { w.FontFamily = new FontFamily(spec.Font); w.FontSize = spec.Size; }
        void Restore()
        {
            foreach (var (window, background) in seeThrough)
            {
                window.Background = background;
                if (PresentationSource.FromVisual(window) is System.Windows.Interop.HwndSource { CompositionTarget: { } target }) target.BackgroundColor = Colors.Transparent;
            }
        }
        Restore();
        // The library may finish some of its work after this returns, so once more when the app is idle.
        Application.Current.Dispatcher.BeginInvoke(Restore, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>
    /// Brushes of the TV-style screens. A theme with a ScreenPalette uses it as written (Blue is the original app's colours);
    /// the other themes are their few base colours on the same layout.
    /// </summary>
    private static void ApplyTv(ResourceDictionary r, ThemeId id, ThemeSpec spec, string bg, string panel, string panel2, string text, Color accent, bool themeAccent)
    {
        void Set(string key, Brush b) { b.Freeze(); r[key] = b; }
        void Solid(string key, Color c) => Set(key, new SolidColorBrush(c));
        static Color A(byte alpha, Color c) => Color.FromArgb(alpha, c.R, c.G, c.B);
        static Color Hex(string value) => Parse(value, Colors.Gray);
        var p = ScreenPalettes.For(id);
        var back = Parse(bg, Colors.Black);
        var fg = p != null ? Hex(p.Text) : Parse(text, Colors.White);
        var cellBase = p != null ? Hex(p.Cell) : Parse(panel2, Colors.Gray);
        cellBase = Color.FromRgb(cellBase.R, cellBase.G, cellBase.B);
        if (p != null)
        {
            var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            gradient.GradientStops.Add(new GradientStop(Hex(p.Top), 0));
            gradient.GradientStops.Add(new GradientStop(Hex(p.Middle), 0.5));
            gradient.GradientStops.Add(new GradientStop(Hex(p.Bottom), 1));
            Set("TvBg", gradient);
            var glow = new RadialGradientBrush { Center = new Point(0.85, 0.1), GradientOrigin = new Point(0.85, 0.1), RadiusX = 0.68, RadiusY = 1.2 };
            glow.GradientStops.Add(new GradientStop(Hex(p.Glow), 0));
            glow.GradientStops.Add(new GradientStop(A(0, Hex(p.Glow)), 1));
            Set("TvGlow", glow);
        }
        else { Solid("TvBg", back); Solid("TvGlow", Colors.Transparent); }
        Solid("TvText", fg);
        r["TvTextColor"] = fg;
        Solid("TvMuted", A(0x9E, fg));
        Solid("TvFocus", p != null ? Hex(p.Focus) : fg);
        Solid("TvOnFocus", p != null ? Hex(p.OnFocus) : back);
        Solid("TvCursor", p != null ? Hex(p.Cursor) : A(0x40, fg));
        Solid("TvAccent", p != null && themeAccent ? Hex(p.Accent) : accent);
        Solid("TvCell", p != null ? Hex(p.Cell) : cellBase);
        Solid("TvCellDim", p != null ? Hex(p.CellDim) : A(0x8C, cellBase));
        r["TvCellColor"] = cellBase;
        // Black and White draw programmes solid; the rest let the background show through.
        r["TvGuideStrength"] = p != null && Hex(p.Cell).A == 255 ? 1.0 : 0.35;
        var page = p != null ? Hex(p.Page) : back;
        Solid("TvPage", page);
        r["TvPageColor"] = page;
        Solid("TvCard", p != null ? Hex(p.Card) : Parse(panel, back));
        Solid("TvPanel", p != null ? Hex(p.Panel) : A(0xF0, Parse(panel, back)));
        Solid("TvMenu", p != null ? Hex(p.Menu) : A(0xF2, Parse(panel, back)));
        // See-through tints of the text colour: white on dark themes, dark on light ones.
        Solid("TvLineStrong", A(0xCC, fg));
        Solid("TvLine", A(0x33, fg));
        Solid("TvTrack", A(0x24, fg));
        Solid("TvWash", A(0x1F, fg));
        Solid("TvWashFaint", A(0x12, fg));
        // Channel logos are mostly drawn for dark screens, so a light theme puts a dark tile behind them.
        Solid("TvLogoBack", p is { Dark: false } ? Hex("#FF2B3548") : Colors.Transparent);
        // Something behind the tabs, which would otherwise be lost over a bright (or, on a light theme, dark) picture.
        var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        var light = p is { Dark: false };
        var top = p != null ? Hex(p.Top) : back;
        shade.GradientStops.Add(new GradientStop(A(light ? (byte)0xF2 : (byte)0xC0, top), 0));
        shade.GradientStops.Add(new GradientStop(A(light ? (byte)0xE0 : (byte)0x8C, top), 0.6));
        shade.GradientStops.Add(new GradientStop(A(0, top), 1));
        Set("TvTopShade", shade);
        r["TvFont"] = p != null || id is ThemeId.LiquidGlass or ThemeId.TvFriend or ThemeId.CelestialQ
            ? new FontFamily(new Uri("pack://application:,,,/"), "./Resources/Fonts/#Inter")
            : new FontFamily(spec.Font);
    }
}
