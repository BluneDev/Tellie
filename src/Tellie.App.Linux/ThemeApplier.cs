using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Tellie.App.Infrastructure;
using Tellie.Core.Settings;

namespace Tellie.App.Linux;

/// <summary>Turns the chosen theme into brushes in the application's resources; every DynamicResource follows at once.</summary>
public static class ThemeApplier
{
    public static void Apply(Application app, AppSettings s)
    {
        var t = ThemeResolver.Resolve(s);
        void Brush(string key, string hex) => app.Resources[key] = new SolidColorBrush(Color.TryParse(hex.Trim(), out var c) ? c : Colors.Gray);
        Brush("Bg", t.Bg); Brush("Panel", t.Panel); Brush("Panel2", t.Panel2); Brush("TextBrush", t.Text); Brush("Dim", t.Dim); Brush("Line", t.Line); Brush("Accent", t.Accent);
        var accent = Color.TryParse(t.Accent.Trim(), out var ac) ? ac : Colors.CornflowerBlue;
        var lum = (0.299 * accent.R + 0.587 * accent.G + 0.114 * accent.B) / 255;
        app.Resources["OnAccent"] = new SolidColorBrush(lum > 0.6 ? Colors.Black : Colors.White);
        app.Resources["Radius"] = new CornerRadius(t.Spec.Radius);
        app.RequestedThemeVariant = t.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
    }
}
