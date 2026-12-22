using Tellie.Core.Playback;

namespace Tellie.Tests;

public sealed class SleepTimerTests
{
    private DateTimeOffset _now = new(2026, 12, 20, 22, 0, 0, TimeSpan.Zero);
    private SleepTimer Make() => new(() => _now);

    [Fact] public void Poll_is_false_before_the_time() { var t = Make(); t.Start(TimeSpan.FromMinutes(15)); _now = _now.AddMinutes(14); Assert.False(t.Poll()); }

    [Fact]
    public void Poll_is_true_once_at_the_time_then_false()
    {
        var t = Make(); t.Start(TimeSpan.FromMinutes(15)); _now = _now.AddMinutes(15);
        Assert.True(t.Poll()); Assert.False(t.Poll()); Assert.Null(t.Remaining);
    }

    [Fact]
    public void Warns_once_in_the_last_minute()
    {
        var t = Make(); t.Start(TimeSpan.FromMinutes(15)); _now = _now.AddMinutes(13.9);
        Assert.False(t.Warn()); _now = _now.AddMinutes(0.2);
        Assert.True(t.Warn()); Assert.False(t.Warn());
        t.Start(TimeSpan.FromMinutes(1)); Assert.True(t.Warn()); // a new time warns again
        _now = _now.AddMinutes(2); t.Start(TimeSpan.FromMinutes(5)); _now = _now.AddMinutes(6); Assert.False(t.Warn()); // too late to warn
    }

    [Fact] public void Cancel_stops_it() { var t = Make(); t.Start(TimeSpan.FromMinutes(15)); t.Cancel(); _now = _now.AddHours(1); Assert.False(t.Poll()); }

    [Fact]
    public void Start_again_replaces_the_old_time()
    {
        var t = Make(); t.Start(TimeSpan.FromMinutes(15)); t.Start(TimeSpan.FromMinutes(60)); _now = _now.AddMinutes(30);
        Assert.False(t.Poll()); Assert.Equal(TimeSpan.FromMinutes(30), t.Remaining);
    }

    [Fact] public void Remaining_counts_down() { var t = Make(); t.Start(TimeSpan.FromMinutes(15)); _now = _now.AddMinutes(1); Assert.Equal(TimeSpan.FromMinutes(14), t.Remaining); }
}
