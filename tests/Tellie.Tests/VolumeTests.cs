using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public class VolumeTests
{
    [Fact]
    public void Volume_stops_at_one_fifty() => Assert.Equal(150, new AppSettings { Volume = 250 }.Clamped().Volume);
}
