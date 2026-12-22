using System.ComponentModel;
using System.Diagnostics;
using Serilog;
using Tmds.DBus.Protocol;

namespace Tellie.App.Linux;

/// <summary>The things asked of the Linux desktop: notices, keeping awake, and starting Tellie at log in.</summary>
public static class LinuxDesktop
{
    private static readonly object Gate = new();
    private static Process? _awake;

    /// <summary>Shows a desktop notification, where the system has <c>notify-send</c>; nothing otherwise.</summary>
    public static void Notify(string text, string? icon = null)
    {
        if (!OperatingSystem.IsLinux()) return;
        var p = new ProcessStartInfo("notify-send") { UseShellExecute = false };
        p.ArgumentList.Add("--app-name=Tellie");
        if (icon != null) p.ArgumentList.Add("--icon=" + icon);
        p.ArgumentList.Add("--"); // a title that starts with a dash is still text
        p.ArgumentList.Add("Tellie");
        p.ArgumentList.Add(text);
        try { using var started = Process.Start(p); }
        catch (Win32Exception) { }
    }

    /// <summary>
    /// Holds off sleep while true. The inhibitor lasts as long as the program it runs, and that program reads from Tellie,
    /// so it ends with Tellie however Tellie ends.
    /// </summary>
    public static void KeepAwake(bool on)
    {
        if (!OperatingSystem.IsLinux()) return;
        lock (Gate)
        {
            if (!on) { try { _awake?.StandardInput.Close(); } catch (IOException) { } _awake?.Dispose(); _awake = null; return; }
            if (_awake is { HasExited: false }) return;
            var p = new ProcessStartInfo("systemd-inhibit") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "--what=sleep:idle", "--who=Tellie", "--why=A recording needs the computer", "--mode=block", "cat" }) p.ArgumentList.Add(a);
            try { _awake = Process.Start(p); }
            catch (Win32Exception e) { Log.Warning("The computer cannot be kept awake: {Message}", e.Message); }
        }
    }

    // ---- Start with the computer (the XDG autostart folder) -------------------------------------------------------

    public static string AutostartFile => Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } x ? x : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify), ".config"),
        "autostart", "tellie.desktop");

    /// <summary>The file to start: the AppImage when Tellie runs from one.</summary>
    public static string? ProgramPath => Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } a ? a : Environment.ProcessPath;

    public static bool StartsWithComputer => File.Exists(AutostartFile);

    public static void SetStartWithComputer(bool on)
    {
        try
        {
            if (!on) { if (File.Exists(AutostartFile)) File.Delete(AutostartFile); return; }
            if (ProgramPath is not { } program) return;
            Directory.CreateDirectory(Path.GetDirectoryName(AutostartFile)!);
            File.WriteAllText(AutostartFile, AutostartEntry(program));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warning("Start with the computer could not be changed: {Message}", e.Message); }
    }

    /// <summary>A desktop entry. Exec has two rounds of escaping: the quoted argument, then the backslashes of the value.</summary>
    public static string AutostartEntry(string program)
    {
        var quoted = program;
        foreach (var c in new[] { "\\", "\"", "`", "$" }) quoted = quoted.Replace(c, "\\" + c);
        quoted = quoted.Replace("\\", "\\\\").Replace("%", "%%");
        return $"[Desktop Entry]\nType=Application\nName=Tellie\nExec=\"{quoted}\"\nTerminal=false\n";
    }
}

/// <summary>
/// Stops the screen blanking while a picture is playing, through the desktop's screen saver service. The connection is never
/// closed by hand: the service drops the inhibit when the process ends, and closing it while Tellie shuts down crashed it
/// (the D-Bus library reports the closed connection to a window thread that has already stopped).
/// </summary>
public sealed class ScreenAwake
{
    private const string Service = "org.freedesktop.ScreenSaver", ObjectPath = "/org/freedesktop/ScreenSaver";
    private readonly SemaphoreSlim _one = new(1, 1);
    private Connection? _bus;
    private uint? _cookie;
    private volatile bool _wanted;

    public void Set(bool on)
    {
        if (!OperatingSystem.IsLinux() || _wanted == on) return;
        _wanted = on;
        _ = ApplyAsync();
    }

    private async Task ApplyAsync()
    {
        await _one.WaitAsync();
        try
        {
            if (_wanted && _cookie == null)
            {
                if (_bus == null)
                {
                    if (Address.Session is not { } address) return;
                    var bus = new Connection(address);
                    await bus.ConnectAsync();
                    _bus = bus;
                }
                _cookie = await _bus.CallMethodAsync(Inhibit(_bus), static (Message m, object? _) => m.GetBodyReader().ReadUInt32(), null);
            }
            else if (!_wanted && _cookie is { } cookie && _bus != null)
            {
                _cookie = null;
                await _bus.CallMethodAsync(UnInhibit(_bus, cookie));
            }
        }
        catch (Exception e) { Log.Debug("The screen saver could not be held off: {Message}", e.Message); }
        finally { _one.Release(); }
    }

    private static MessageBuffer Inhibit(Connection bus)
    {
        using var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Service, member: "Inhibit", signature: "ss");
        writer.WriteString("Tellie");
        writer.WriteString("Playing video");
        return writer.CreateMessage();
    }

    private static MessageBuffer UnInhibit(Connection bus, uint cookie)
    {
        using var writer = bus.GetMessageWriter();
        writer.WriteMethodCallHeader(destination: Service, path: ObjectPath, @interface: Service, member: "UnInhibit", signature: "u");
        writer.WriteUInt32(cookie);
        return writer.CreateMessage();
    }

}
