using System.Runtime.InteropServices;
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
        // The lines above change .NET's own copy, which only the programs .NET starts are given. The video library starts
        // some itself (the system's proxy helper), and they see the real environment, so it is changed as well. Where
        // Tellie looks for its own libraries was settled when it was started, and VLC still needs to be told its plugins.
        try
        {
            if (system.Length > 0) setenv("LD_LIBRARY_PATH", system, 1);
            else unsetenv("LD_LIBRARY_PATH");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { } // another C library: as before
    }

    [DllImport("libc.so.6")]
    private static extern int setenv(string name, string value, int overwrite);

    [DllImport("libc.so.6")]
    private static extern int unsetenv(string name);
}
