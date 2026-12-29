using System.Reflection;
using System.Runtime.InteropServices;

namespace Tellie.Playback;

/// <summary>
/// LibVLCSharp asks for "libvlc", which on Linux only exists as libvlc.so in a distro's development package; a normal VLC install
/// has libvlc.so.5. This maps the names to the versioned files so the system's (or the AppImage's bundled) VLC is found.
/// </summary>
public static class VlcLibraries
{
    private static int _installed;

    public static IReadOnlyList<string> Candidates(string libraryName, bool linux)
    {
        if (!linux) return Array.Empty<string>();
        return libraryName switch
        {
            "libvlc" => new[] { "libvlc.so.5", "libvlc.so" },
            "libvlccore" => new[] { "libvlccore.so.9", "libvlccore.so" },
            _ => Array.Empty<string>(),
        };
    }

    /// <summary>Call once before <c>Core.Initialize()</c>. Does nothing on Windows; a second call does nothing.</summary>
    public static void Install()
    {
        if (!OperatingSystem.IsLinux() || Interlocked.Exchange(ref _installed, 1) == 1) return;
        NativeLibrary.SetDllImportResolver(typeof(LibVLCSharp.Shared.LibVLC).Assembly, Resolve);
        NativeLibrary.SetDllImportResolver(typeof(VlcLibraries).Assembly, Resolve); // VlcDialogs calls libvlc itself
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? path)
    {
        foreach (var candidate in Candidates(name, linux: true))
            if (NativeLibrary.TryLoad(candidate, assembly, path, out var handle)) return handle;
        return IntPtr.Zero;
    }
}
