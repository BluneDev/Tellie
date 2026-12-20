using Tellie.Core.Input;

namespace Tellie.Tests;

public sealed class ListStepTests
{
    [Fact] public void Wraps_past_the_end() => Assert.Equal(0, ListStep.Move(4, +1, 5, wrap: true));
    [Fact] public void Wraps_before_the_start() => Assert.Equal(4, ListStep.Move(0, -1, 5, wrap: true));
    [Fact] public void Clamps_when_wrap_is_off() { Assert.Equal(4, ListStep.Move(4, +1, 5, wrap: false)); Assert.Equal(0, ListStep.Move(0, -1, 5, wrap: false)); }
    [Fact] public void Empty_list_returns_zero() => Assert.Equal(0, ListStep.Move(0, +1, 0, wrap: true));
    [Fact] public void A_big_step_still_lands_in_the_list() => Assert.Equal(1, ListStep.Move(4, +7, 5, wrap: true));
}
