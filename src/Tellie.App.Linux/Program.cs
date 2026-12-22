using Avalonia;
using Avalonia.Controls;
using Tellie.App.Infrastructure;

namespace Tellie.App.Linux;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        LeaveTheBundleOutOfOtherPrograms();
        using var single = SingleInstance.TryTake(AppPaths.Root);
        if (single == null) return 0; // it is already open, and has been asked to show itself
        App.Single = single;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect()
        .With(new X11PlatformOptions { OverlayPopups = true }) // every popup stays inside the window
        .LogToTrace();

    /// <summary>
    /// The AppImage points the library search at the VLC it brings. Tellie has already been loaded with that, and the
    /// programs it starts (the file manager, notices) must get the system's own libraries.
    /// </summary>
    private static void LeaveTheBundleOutOfOtherPrograms()
    {
        if (Environment.GetEnvironmentVariable("TELLIE_SYSTEM_LIBRARY_PATH") is not { } system) return;
        Environment.SetEnvironmentVariable("LD_LIBRARY_PATH", system.Length > 0 ? system : null);
        Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH", null);
        Environment.SetEnvironmentVariable("TELLIE_SYSTEM_LIBRARY_PATH", null);
    }
}
