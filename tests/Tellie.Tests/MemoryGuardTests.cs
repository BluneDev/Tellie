using Tellie.Core.Diagnostics;

namespace Tellie.Tests;

public class MemoryGuardTests
{
    private static readonly TimeSpan Often = TimeSpan.FromMilliseconds(5);

    [Fact]
    public void Reports_the_first_reading_over_the_limit_and_only_that_one()
    {
        var readings = new Queue<long>(new long[] { 100, 200, 900, 950 });
        var reported = new List<long>();
        using var done = new ManualResetEventSlim();

        using var guard = MemoryGuard.Watch(500, () => readings.Count > 0 ? readings.Dequeue() : 990, used => { reported.Add(used); done.Set(); }, Often);

        Assert.True(done.Wait(TimeSpan.FromSeconds(5)), "the limit was passed but nothing was reported");
        Thread.Sleep(50);
        Assert.Equal(new long[] { 900 }, reported);
    }

    [Fact]
    public void Says_nothing_while_use_stays_within_the_limit()
    {
        var reads = 0;
        var fired = false;
        using var guard = MemoryGuard.Watch(500, () => { Interlocked.Increment(ref reads); return 500; }, _ => fired = true, Often);

        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 5, TimeSpan.FromSeconds(5)), "memory use was never read");
        Assert.False(fired);
    }

    [Fact]
    public void Stops_reading_once_disposed()
    {
        var reads = 0;
        var guard = MemoryGuard.Watch(500, () => { Interlocked.Increment(ref reads); return 1; }, _ => { }, Often);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref reads) >= 1, TimeSpan.FromSeconds(5)), "memory use was never read");

        guard.Dispose();
        var after = Volatile.Read(ref reads);
        Thread.Sleep(50);

        Assert.Equal(after, Volatile.Read(ref reads));
    }

    [Theory]
    [InlineData(null, 2560)]
    [InlineData("", 2560)]
    [InlineData("lots", 2560)]
    [InlineData("0", 2560)]
    [InlineData("-10", 2560)]
    [InlineData("4096", 4096)]
    public void Limit_is_the_setting_when_it_is_a_positive_number(string? setting, long expected) =>
        Assert.Equal(expected, MemoryGuard.LimitMb(setting));
}
