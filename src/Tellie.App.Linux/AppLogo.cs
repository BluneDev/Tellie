using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Tellie.App.Linux;

/// <summary>The logo inside the app, which takes the theme's colour (<see cref="Tellie.App.Infrastructure.ThemeLogo"/>).</summary>
internal static class AppLogo
{
    private static readonly Dictionary<string, Bitmap> Loaded = new();

    public static Bitmap Of(string name) =>
        Loaded.TryGetValue(name, out var picture) ? picture : Loaded[name] = new Bitmap(AssetLoader.Open(new Uri($"avares://Tellie/Assets/logos/{name}.png")));

    /// <summary>Keeps the image on the logo of whichever theme is picked.</summary>
    public static Image Follow(Image image)
    {
        image.Bind(Image.SourceProperty, image.GetResourceObservable("AppLogo", value => value as Bitmap ?? Of("purple")));
        return image;
    }
}
