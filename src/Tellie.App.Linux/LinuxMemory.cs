namespace Tellie.App.Linux;

/// <summary>What the process is really holding: the memory of its own that is in RAM, and what has been swapped out.</summary>
public static class LinuxMemory
{
    public static long Used()
    {
        try
        {
            long kb = 0;
            foreach (var line in File.ReadLines("/proc/self/status"))
                if (line.StartsWith("RssAnon:", StringComparison.Ordinal) || line.StartsWith("VmSwap:", StringComparison.Ordinal))
                    kb += long.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
            return kb * 1024;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return 0; }
    }
}
