using Tellie.Core.Input;
using Xunit;

namespace Tellie.Tests;

public class WheelPaceTests
{
    private static int Turn(WheelPace pace, int notches, long everyMs, int delta = -120) =>
        Enumerable.Range(0, notches).Sum(i => pace.Rows(delta, 1_000 + i * everyMs));

    [Fact]
    public void One_notch_moves_one_row_at_once() => Assert.Equal(-1, new WheelPace().Rows(-120, 1_000));

    [Fact]
    public void A_quick_flick_of_the_wheel_moves_one_row() => Assert.Equal(-1, Turn(new WheelPace(), notches: 6, everyMs: 20));

    [Fact]
    public void A_wheel_kept_turning_moves_no_more_than_four_rows_a_second() => Assert.Equal(-4, Turn(new WheelPace(), notches: 20, everyMs: 50));

    [Fact]
    public void One_big_jump_from_a_fast_wheel_is_still_one_row() => Assert.Equal(-1, new WheelPace().Rows(-960, 1_000));

    [Fact]
    public void A_touchpads_small_pieces_add_up_to_a_row() => Assert.Equal(-1, Turn(new WheelPace(), notches: 4, everyMs: 8, delta: -30));

    [Fact]
    public void Turning_back_answers_at_once()
    {
        var pace = new WheelPace();
        pace.Rows(-120, 1_000);
        Assert.Equal(1, pace.Rows(120, 1_050));
    }
}
