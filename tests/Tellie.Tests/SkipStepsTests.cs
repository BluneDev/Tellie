using Tellie.Core.Models;
using Tellie.Core.Settings;

namespace Tellie.Tests;

public sealed class SkipStepsTests
{
    [Theory]
    [InlineData(0, 30, 30)] // none of its own: as for films
    [InlineData(5, 30, 5)]
    [InlineData(7, 30, 10)]
    public void For_uses_its_own_step_when_one_is_chosen(int own, int films, int expected) => Assert.Equal(expected, SkipSteps.For(own, films));

    [Fact] public void Default_is_ten() => Assert.Equal(10, new AppSettings().SkipSeconds);
    [Theory] [InlineData(5)] [InlineData(10)] [InlineData(15)] [InlineData(30)] [InlineData(60)]
    public void Clamp_accepts_each_choice(int s) => Assert.Equal(s, SkipSteps.Clamp(s));
    [Theory] [InlineData(0)] [InlineData(-5)] [InlineData(7)] [InlineData(3600)]
    public void Clamp_turns_anything_else_into_ten(int s) => Assert.Equal(10, SkipSteps.Clamp(s));
}
