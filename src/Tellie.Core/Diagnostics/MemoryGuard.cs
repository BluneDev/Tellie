using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Tellie.Core.Diagnostics;

/// <summary>
/// Stops a runaway in this process from using up the whole computer's memory. Two layers: a watching thread that lets the
/// app log what it was doing and close, and above it a hard cap that Windows itself enforces if the watcher never runs.
/// </summary>
public static class MemoryGuard
{
    /// <summary>Playing one channel takes about 200 MB, so this leaves a lot of room.</summary>
    public const long DefaultLimitMb = 2560;

    private static IntPtr _job;

    public static long LimitMb(string? setting) => long.TryParse(setting, out var mb) && mb > 0 ? mb : DefaultLimitMb;

    public static long PrivateBytes()
    {
        using var me = Process.GetCurrentProcess();
        return me.PrivateMemorySize64;
    }

    /// <summary>
    /// Calls <paramref name="exceeded"/> once, with the reading, the first time <paramref name="used"/> goes over
    /// <paramref name="limit"/>. Runs on its own thread: the thread pool can be starved by the very fault being watched for.
    /// </summary>
    public static IDisposable Watch(long limit, Func<long> used, Action<long> exceeded, TimeSpan every)
    {
        var watcher = new Watcher();
        watcher.Thread = new Thread(() =>
        {
            do
            {
                var now = used();
                if (now > limit) { exceeded(now); return; }
            }
            while (!watcher.Stop.Wait(every));
        }) { IsBackground = true, Name = "Memory guard", Priority = ThreadPriority.AboveNormal };
        watcher.Thread.Start();
        return watcher;
    }

    /// <summary>
    /// Asks Windows to refuse this process any memory past <paramref name="bytes"/>. Programs it starts are not capped.
    /// Cannot be undone. False when Windows would not set it.
    /// </summary>
    public static bool TryApplyHardCap(long bytes)
    {
        if (!OperatingSystem.IsWindows()) return false;
        const uint processMemory = 0x100, childrenBreakAway = 0x1000;
        const int extendedLimits = 9;
        var info = new ExtendedLimits { Basic = { LimitFlags = processMemory | childrenBreakAway }, ProcessMemoryLimit = (nuint)bytes };
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return false;
        if (!SetInformationJobObject(job, extendedLimits, ref info, Marshal.SizeOf<ExtendedLimits>())) return false;
        using var me = Process.GetCurrentProcess();
        if (!AssignProcessToJobObject(job, me.Handle)) return false;
        _job = job; // held for the life of the process
        return true;
    }

    private sealed class Watcher : IDisposable
    {
        public readonly ManualResetEventSlim Stop = new();
        public Thread? Thread;

        public void Dispose()
        {
            Stop.Set();
            if (Thread != System.Threading.Thread.CurrentThread) Thread?.Join(TimeSpan.FromSeconds(2));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTime, PerJobUserTime;
        public uint LimitFlags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr security, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, int length);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
}
