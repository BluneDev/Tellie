using System.Windows;
using System.Windows.Media;
using Tellie.Core.Settings;
using Wpf.Ui.Appearance;

namespace Tellie.App.Infrastructure;

public sealed record ThemeSpec(ThemeId Id, string Name, bool Dark, string Bg, string Panel, string Panel2, string Text, string Dim, string Accent, string Line, double Radius, string Font, double Size);

/// <summary>
/// The nine themes are colour, shape and type variants of one layout (the original app's themes are different screens;
/// see docs/PLAN.md). Brushes are replaced in the application resources so every DynamicResource updates at once.
/// </summary>
public sealed class ThemeService
{
    public static readonly IReadOnlyList<ThemeSpec> All = new ThemeSpec[]
    {
        new(ThemeId.CelestialGlass, "Celestial Glass", true,  "#0B1020", "#141B33", "#1C2547", "#EEF2FF", "#9AA6C7", "#7C9BFF", "#2A3560", 14, "Segoe UI Variable Text", 14),
        new(ThemeId.CelestialQ,     "Celestial Q",     true,  "#07090F", "#0F131F", "#171D2E", "#F1F5F9", "#94A3B8", "#A78BFA", "#232B40", 10, "Segoe UI Variable Text", 14),
        new(ThemeId.CelestialPlus,  "Celestial +",     true,  "#08121A", "#0E1E2B", "#142D40", "#E6F7FF", "#8FB4C9", "#22D3EE", "#1F4157", 12, "Segoe UI Variable Text", 14),
        new(ThemeId.CelestialRetro, "Celestial Retro", true,  "#1A1030", "#25184A", "#31205F", "#FFE9F8", "#C9A6D9", "#FF6EC7", "#4A2F7C", 2,  "Segoe UI", 14),
        new(ThemeId.TvFriend,       "TV Friend",       false, "#F3F5FA", "#FFFFFF", "#E7ECF6", "#111827", "#5B6475", "#2563EB", "#CBD3E3", 16, "Segoe UI", 16),
        new(ThemeId.Teletext,       "Teletext",        true,  "#000000", "#000000", "#101010", "#FFFFFF", "#00FFFF", "#FFFF00", "#00FF00", 0,  "Consolas", 15),
        new(ThemeId.LiquidGlass,    "Liquid Glass",    true,  "#0E1726", "#1B2A41", "#25395A", "#F2F8FF", "#A5B8D6", "#5EEAD4", "#35507A", 22, "Segoe UI Variable Display", 14),
        new(ThemeId.Xcube360,       "Xcube 360",       true,  "#0A140A", "#122412", "#1B3A1B", "#EAF7E6", "#9CC490", "#9BE564", "#2C5A2C", 6,  "Segoe UI Semibold", 14),
        new(ThemeId.Gamestation,    "Gamestation",     true,  "#0A0A23", "#15153D", "#1F1F57", "#F0F0FF", "#A0A0D8", "#0070D1", "#33337A", 8,  "Segoe UI", 14),
    };

    private static readonly Dictionary<ThemeColour, string> Accents = new()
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
        var dark = spec.Dark || s.ThemeDark;
        string bg = spec.Bg, panel = spec.Panel, panel2 = spec.Panel2, text = spec.Text, dim = spec.Dim, line = spec.Line;
        if (!spec.Dark && s.ThemeDark) { bg = "#10141C"; panel = "#1A202C"; panel2 = "#242C3C"; text = "#F1F5F9"; dim = "#9AA5B8"; line = "#2F3A50"; }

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

        var theme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(theme, Wpf.Ui.Controls.WindowBackdropType.None, false);
        ApplicationAccentColorManager.Apply(accentColour, theme, false);
        foreach (Window w in Application.Current.Windows) { w.FontFamily = new FontFamily(spec.Font); w.FontSize = spec.Size; }
    }

    /// <summary>
    /// Brushes of the TV-style screens. Celestial Glass uses the original app's colours exactly; the other themes are
    /// their own colours on the same layout until their screens are rebuilt.
    /// </summary>
    private static void ApplyTv(ResourceDictionary r, ThemeId id, ThemeSpec spec, string bg, string panel, string panel2, string text, Color accent, bool themeAccent)
    {
        void Set(string key, Brush b) { b.Freeze(); r[key] = b; }
        void Solid(string key, Color c) => Set(key, new SolidColorBrush(c));
        static Color A(byte alpha, Color c) => Color.FromArgb(alpha, c.R, c.G, c.B);
        var glass = id == ThemeId.CelestialGlass;
        var back = Parse(bg, Colors.Black);
        var fg = Parse(text, Colors.White);
        var cellBase = glass ? Parse("#365ABD", Colors.Blue) : Parse(panel2, Colors.Gray);
        if (glass)
        {
            var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            gradient.GradientStops.Add(new GradientStop(Parse("#0A1753", back), 0));
            gradient.GradientStops.Add(new GradientStop(Parse("#1A39A6", back), 0.5));
            gradient.GradientStops.Add(new GradientStop(Parse("#3459CA", back), 1));
            Set("TvBg", gradient);
            var glow = new RadialGradientBrush { Center = new Point(0.85, 0.1), GradientOrigin = new Point(0.85, 0.1), RadiusX = 0.68, RadiusY = 1.2 };
            glow.GradientStops.Add(new GradientStop(Parse("#5978A0FF", back), 0));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0x78, 0xA0, 0xFF), 1));
            Set("TvGlow", glow);
        }
        else { Solid("TvBg", back); Solid("TvGlow", Colors.Transparent); }
        Solid("TvText", fg);
        Solid("TvMuted", A(0x9E, fg));
        Solid("TvFocus", glass ? Parse("#EEF3FF", Colors.White) : fg);
        Solid("TvOnFocus", glass ? Parse("#0A1753", Colors.Black) : back);
        Solid("TvAccent", glass && themeAccent ? Parse("#E5A00D", accent) : accent);
        Solid("TvCell", glass ? Parse("#8C3F63CF", cellBase) : cellBase);
        Solid("TvCellDim", glass ? Parse("#59365ABD", cellBase) : A(0x8C, cellBase));
        r["TvCellColor"] = cellBase;
        var page = glass ? Parse("#0A1440", back) : back;
        Solid("TvPage", page);
        r["TvPageColor"] = page;
        Solid("TvCard", glass ? Parse("#16245E", back) : Parse(panel, back));
        Solid("TvPanel", glass ? Parse("#F0071040", back) : A(0xF0, Parse(panel, back)));
        Solid("TvMenu", glass ? Parse("#F2101A3A", back) : A(0xF2, Parse(panel, back)));
        Solid("TvWash", A(0x1F, fg));
        Solid("TvWashFaint", A(0x12, fg));
        r["TvFont"] = glass || id is ThemeId.LiquidGlass or ThemeId.TvFriend or ThemeId.CelestialQ
            ? new FontFamily(new Uri("pack://application:,,,/"), "./Resources/Fonts/#Inter")
            : new FontFamily(spec.Font);
    }
}
