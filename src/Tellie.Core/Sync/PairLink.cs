using System.Net;

namespace Tellie.Core.Sync;

/// <summary>What the main box's QR code holds: where it is and what it is called. The six-digit code is never in it.</summary>
public static class PairLink
{
    /// <summary>The link for a main box at <paramref name="address"/> ("192.168.1.10:47810"), or null when that names no network address.</summary>
    public static string? For(string address, string name) =>
        IPEndPoint.TryParse(address, out var at) ? $"tellie://pair?at={at}&name={Uri.EscapeDataString(name)}" : null;
}
