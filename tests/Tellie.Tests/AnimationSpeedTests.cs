using Tellie.Core.Settings;
using Xunit;

namespace Tellie.Tests;

public class AnimationSpeedTests
{
    [Theory]
    [InlineData(AnimationSpeed.Short, 420)]
    [InlineData(AnimationSpeed.Medium, 560)]
    [InlineData(AnimationSpeed.Long, 750)]
    [InlineData(AnimationSpeed.VeryLong, 1000)]
    public void Each_choice_is_a_length_of_time(AnimationSpeed speed, int milliseconds) =>
        Assert.Equal(milliseconds, AnimationTimes.Of(speed));

    [Fact]
    public void Animations_are_long_unless_chosen_otherwise() => Assert.Equal(AnimationSpeed.Long, new AppSettings().AnimationSpeed);
}
