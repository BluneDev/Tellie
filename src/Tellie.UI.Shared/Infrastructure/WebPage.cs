using System.ComponentModel;
using System.Diagnostics;

namespace Tellie.App.Infrastructure;

/// <summary>Opens a web page in the computer's browser. Give it nothing but an http or https address (see <c>Trailers</c>).</summary>
public static class WebPage
{
    public static bool Open(string url)
    {
        try
        {
            var start = OperatingSystem.IsWindows() ? new ProcessStartInfo(url) { UseShellExecute = true } : new ProcessStartInfo("xdg-open") { ArgumentList = { url } };
            using var opened = Process.Start(start);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException) { return false; }
    }
}
