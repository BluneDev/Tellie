using System.Runtime.InteropServices;

namespace Tellie.App.Infrastructure;

/// <summary>Stops the computer going to sleep while a recording needs it.</summary>
public static class StayAwake
{
    /// <summary>How a system other than Windows does it; the app for that system sets this.</summary>
    public static Action<bool>? Elsewhere;

    public static void Set(bool on)
    {
        if (OperatingSystem.IsWindows()) SetThreadExecutionState(on ? 0x80000001 : 0x80000000); // continuous, and the system is required
        else Elsewhere?.Invoke(on);
    }

    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
}
