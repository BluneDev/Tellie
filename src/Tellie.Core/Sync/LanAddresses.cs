using System.Net;

namespace Tellie.Core.Sync;

/// <summary>One of this computer's addresses; <paramref name="HasRouter"/>: its adapter has a gateway, so it is on a real network.</summary>
public sealed record LanAdapter(IPAddress Address, bool HasRouter);

public static class LanAddresses
{
    /// <summary>
    /// The addresses another box can reach: those on a network with a router. A VPN and the virtual adapters of Hyper-V or WSL
    /// have none, and often come first in the system's list. With no router anywhere (a hotspot, a direct cable), all of them.
    /// </summary>
    public static IReadOnlyList<IPAddress> Usable(IEnumerable<LanAdapter> adapters)
    {
        static int Rank(IPAddress a) { var s = a.ToString(); return s.StartsWith("192.168.", StringComparison.Ordinal) ? 0 : s.StartsWith("10.", StringComparison.Ordinal) ? 1 : 2; }
        var all = adapters.ToList();
        var routed = all.Where(a => a.HasRouter).ToList();
        return (routed.Count > 0 ? routed : all).Select(a => a.Address).OrderBy(Rank).ToList();
    }
}
