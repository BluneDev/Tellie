using System.Net;
using System.Net.Sockets;
using Tellie.Core.Sync;
using Xunit;

namespace Tellie.Tests;

/// <summary>The address a master shows and advertises is what another box types or dials, so it must be one it can reach.</summary>
public class SyncAddressTests
{
    private static LanAdapter A(string ip, bool gateway) => new(IPAddress.Parse(ip), gateway);
    private static string[] Text(IEnumerable<IPAddress> list) => list.Select(a => a.ToString()).ToArray();

    [Fact]
    public void The_home_network_address_is_given_not_the_vpns_or_a_virtual_adapters()
    {
        var got = LanAddresses.Usable(new[] { A("10.14.0.2", false), A("192.168.1.202", true), A("172.24.16.1", false) });
        Assert.Equal(new[] { "192.168.1.202" }, Text(got));
    }

    [Fact]
    public void With_no_router_anywhere_every_address_is_offered_home_ranges_first()
    {
        var got = LanAddresses.Usable(new[] { A("172.24.16.1", false), A("10.0.0.5", false), A("192.168.137.1", false) });
        Assert.Equal(new[] { "192.168.137.1", "10.0.0.5", "172.24.16.1" }, Text(got));
    }

    [Fact]
    public void A_master_keeps_its_port_and_takes_another_only_when_that_one_is_busy()
    {
        var probe = new TcpListener(IPAddress.Any, 0); probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        using var first = new SyncServer(_ => null, (_, _, _) => { }, _ => Task.FromResult(""));
        using var second = new SyncServer(_ => null, (_, _, _) => { }, _ => Task.FromResult(""));
        first.Start(port);
        second.Start(port);
        Assert.Equal(port, first.Port);
        Assert.NotEqual(port, second.Port);
        Assert.True(second.Port > 0);
    }
}
