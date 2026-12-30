using Tellie.Core.Settings;

namespace Tellie.App.Infrastructure;

/// <summary>
/// The logo inside the app for one theme. The picture is Resources/logos/&lt;Name&gt;.png (drawn by tools/make-logo.ps1);
/// Light and Deep are the colours the opening animations light it with, Ink the colour of its "t".
/// </summary>
public sealed record ThemeLogo(string Name, string Light, string Deep, string Ink)
{
    public static ThemeLogo For(ThemeId theme)
    {
        var name = ThemeCatalogue.Spec(theme).Name.ToLowerInvariant();
        var (light, deep, ink) = name switch
        {
            "blue" => ("#6FA0FF", "#1D4ED8", "#FFFFFF"),
            "green" => ("#3DD69A", "#087A52", "#FFFFFF"),
            "red" => ("#FF6B6B", "#B91C1C", "#FFFFFF"),
            "black" => ("#9CA3AF", "#4B5563", "#FFFFFF"), // its own near-black would not show as light
            "white" => ("#FFFFFF", "#6FA0FF", "#1D4ED8"),
            "slate" => ("#8494AD", "#46556B", "#FFFFFF"),
            "midnight" => ("#C4B5FD", "#34407A", "#C4B5FD"),
            "ocean" => ("#2BD4EE", "#0B6685", "#FFFFFF"),
            "neon" => ("#FF7FD0", "#8B1FC0", "#FFFFFF"),
            "sunburst" => ("#FFB04D", "#E8690A", "#FFFFFF"),
            "terminal" => ("#FFFF00", "#00C040", "#FFFF00"),
            "frost" => ("#B5E8F5", "#5AA9CE", "#0E2A45"),
            "lime" => ("#B4F06E", "#4E9E1C", "#FFFFFF"),
            "indigo" => ("#6D6FF5", "#2A2785", "#FFFFFF"),
            _ => ("#EC4899", "#8B5CF6", "#FFFFFF"), // Purple: the app icon's pink and violet
        };
        return new ThemeLogo(name, light, deep, ink);
    }
}
