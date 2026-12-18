using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public class VolumeTests
{
    [Fact]
    public void Volume_stops_at_one_hundred() => Assert.Equal(100, new AppSettings { Volume = 150 }.Clamped().Volume);
}
