using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Tellie.App.Infrastructure;
using Tellie.Core.Settings;
using Tellie.Core.Video;

namespace Tellie.App.Linux;

/// <summary>
/// Turns the chosen theme into brushes in the application's resources; every DynamicResource follows at once.
/// The brushes of the TV screens (gradient, glow, washes, focus) are made the way the Windows app makes them, from the same palettes.
/// </summary>
public static class ThemeApplier
{
    private static Color Hex(string hex, Color fallback) => Color.TryParse(hex.Trim(), out var c) ? c : fallback;
    private static Color A(byte alpha, Color c) => Color.FromArgb(alpha, c.R, c.G, c.B);

    public static void Apply(Application app, AppSettings s)
    {
        var t = ThemeResolver.Resolve(s);
        var p = ScreenPalettes.For(s.Theme);
        void Solid(string key, Color c) => app.Resources[key] = new SolidColorBrush(c);
        app.Resources["AppLogo"] = AppLogo.Of(ThemeLogo.For(s.LogoTheme).Name);
        var back = Hex(t.Bg, Colors.Black);
        var fg = p != null ? Hex(p.Text, Colors.White) : Hex(t.Text, Colors.White);
        var accent = p != null && s.ThemeColour == ThemeColour.Default ? Hex(p.Accent, Colors.CornflowerBlue) : Hex(t.Accent, Colors.CornflowerBlue);

        // The picture behind every screen: a diagonal gradient and a soft glow at the top right.
        if (p != null)
        {
            var gradient = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative) };
            gradient.GradientStops.Add(new GradientStop(Hex(p.Top, back), 0));
            gradient.GradientStops.Add(new GradientStop(Hex(p.Middle, back), 0.5));
            gradient.GradientStops.Add(new GradientStop(Hex(p.Bottom, back), 1));
            app.Resources["TvBg"] = gradient;
            var glow = Hex(p.Glow, Colors.Transparent);
            var radial = new RadialGradientBrush { Center = new RelativePoint(0.85, 0.1, RelativeUnit.Relative), GradientOrigin = new RelativePoint(0.85, 0.1, RelativeUnit.Relative), RadiusX = RelativeScalar.Parse("68%"), RadiusY = RelativeScalar.Parse("120%") };
            radial.GradientStops.Add(new GradientStop(glow, 0));
            radial.GradientStops.Add(new GradientStop(A(0, glow), 1));
            app.Resources["TvGlow"] = radial;
        }
        else { Solid("TvBg", back); Solid("TvGlow", Colors.Transparent); }
        Solid("Bg", p != null ? Hex(p.Page, back) : back);

        Solid("TextBrush", fg);
        Solid("Dim", A(0x9E, fg));
        Solid("Line", A(0x33, fg));
        Solid("Wash", A(0x1F, fg));
        Solid("WashFaint", A(0x12, fg));
        Solid("Panel", A(0x12, fg));      // a row at rest
        Solid("Panel2", A(0x1F, fg));     // a row under the mouse, a button
        Solid("Track", A(0x24, fg));
        Solid("Accent", accent);
        // The white highlight of whatever has the focus, with the dark text that goes on it.
        Solid("Focus", p != null ? Hex(p.Focus, fg) : fg);
        Solid("OnFocus", p != null ? Hex(p.OnFocus, back) : back);
        Solid("Cursor", p != null ? Hex(p.Cursor, A(0x40, fg)) : A(0x40, fg));
        Solid("Cell", p != null ? Hex(p.Cell, Colors.Gray) : A(0xFF, Hex(t.Panel2, Colors.Gray)));
        Solid("CellDim", p != null ? Hex(p.CellDim, Colors.Gray) : A(0x8C, Hex(t.Panel2, Colors.Gray)));
        Solid("Card", p != null ? Hex(p.Card, back) : Hex(t.Panel, back));
        Solid("Menu", p != null ? Hex(p.Menu, back) : A(0xF2, Hex(t.Panel, back)));
        Solid("Live", Hex("#EF4444", Colors.Red));
        var lum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255;
        Solid("OnAccent", lum > 0.6 ? Colors.Black : Colors.White);
        ApplyTv(app, s.Theme, p, back, Hex(t.Panel, back), Hex(t.Panel2, Colors.Gray), fg, accent, s.ThemeColour == ThemeColour.Default);
        app.Resources["Radius"] = new CornerRadius(t.Spec.Radius);
        app.RequestedThemeVariant = t.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    /// <summary>The brushes of the TV-style screens, under the names and values <c>ThemeService.ApplyTv</c> uses on Windows.</summary>
    private static void ApplyTv(Application app, ThemeId id, ScreenPalette? p, Color back, Color panel, Color panel2, Color fg, Color accent, bool themeAccent)
    {
        var r = app.Resources;
        void Solid(string key, Color c) => r[key] = new SolidColorBrush(c);
        static Color H(string value) => Hex(value, Colors.Gray);
        var cellBase = p != null ? H(p.Cell) : panel2;
        cellBase = Color.FromRgb(cellBase.R, cellBase.G, cellBase.B);
        Solid("TvText", fg);
        r["TvTextColor"] = fg;
        Solid("TvMuted", A(0x9E, fg));
        Solid("TvFocus", p != null ? H(p.Focus) : fg);
        Solid("TvOnFocus", p != null ? H(p.OnFocus) : back);
        Solid("TvCursor", p != null ? H(p.Cursor) : A(0x40, fg));
        Solid("TvAccent", p != null && themeAccent ? H(p.Accent) : accent);
        Solid("TvPlayed", p != null && themeAccent ? H(p.Played) : accent);
        Solid("TvCell", p != null ? H(p.Cell) : cellBase);
        Solid("TvCellDim", p != null ? H(p.CellDim) : A(0x8C, cellBase));
        r["TvCellColor"] = cellBase;
        // Black and White draw programmes solid; the rest let the background show through.
        r["TvGuideStrength"] = p != null && H(p.Cell).A == 255 ? 1.0 : 0.35;
        var page = p != null ? H(p.Page) : back;
        Solid("TvPage", page);
        r["TvPageColor"] = page;
        Solid("TvCard", p != null ? H(p.Card) : panel);
        Solid("TvPanel", p != null ? H(p.Panel) : A(0xF0, panel));
        Solid("TvMenu", p != null ? H(p.Menu) : A(0xF2, panel));
        Solid("TvLineStrong", A(0xCC, fg));
        Solid("TvLine", A(0x33, fg));
        Solid("TvTrack", A(0x24, fg));
        Solid("TvWash", A(0x1F, fg));
        Solid("TvWashFaint", A(0x12, fg));
        var light = p is { Dark: false };
        Solid("TvLogoBack", light ? H("#FF2B3548") : Colors.Transparent);
        var top = p != null ? H(p.Top) : back;
        var shade = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative) };
        foreach (var (at, alpha) in SoftRamp.Stops(0.35, 1, light ? 0xF2 : 0xC0, 0)) shade.GradientStops.Add(new GradientStop(A((byte)Math.Round(alpha), top), at));
        r["TvTopShade"] = shade;
    }
}
