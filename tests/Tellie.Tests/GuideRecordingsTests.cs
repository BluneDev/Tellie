using Tellie.Core.Models;
using Tellie.Core.Recording;

namespace Tellie.Tests;

public class GuideRecordingsTests
{
    private const long Min = 60_000;
    private const long Kick = 19 * 60 * Min + 30 * Min;        // programme 19:30 to 22:00
    private const long End = Kick + 150 * Min;

    private static RecordedSpan Span(RecStatus status, long start, long end, long channel = 10, long provider = 1, string title = "Live EFL", long bytes = 1_000_000) =>
        new(provider, channel, title, Kick, start, end, status, bytes);

    private static GuideMark Mark(RecordedSpan s, long channel = 10, string title = "Live EFL") =>
        GuideRecordings.For(new[] { s }, 1, channel, title, Kick, End);

    [Fact]
    public void A_running_recording_marks_the_whole_programme()
    {
        Assert.Equal(GuideMark.Recording, Mark(Span(RecStatus.Recording, Kick + 5 * Min, Kick + 40 * Min)));
    }

    [Fact]
    public void A_complete_recording_is_marked_recorded_and_a_cut_short_one_is_part()
    {
        Assert.Equal(GuideMark.Recorded, Mark(Span(RecStatus.Done, Kick - Min, End)));
        Assert.Equal(GuideMark.Part, Mark(Span(RecStatus.Stopped, Kick, Kick + 60 * Min)));       // stopped early
        Assert.Equal(GuideMark.Part, Mark(Span(RecStatus.Done, Kick + 30 * Min, End)));           // started late
        Assert.Equal(GuideMark.None, Mark(Span(RecStatus.Failed, Kick, Kick + Min, bytes: 0)));   // nothing was kept
    }

    [Fact]
    public void The_same_channel_listed_under_another_entry_gets_the_mark()
    {
        var made = Span(RecStatus.Recording, Kick + 5 * Min, Kick + 40 * Min, channel: 27071);
        Assert.Equal(GuideMark.Recording, Mark(made, channel: 27097));               // same playlist, same programme
        Assert.Equal(GuideMark.None, Mark(made, channel: 27097, title: "Darts"));    // a different programme
        Assert.Equal(GuideMark.None, GuideRecordings.For(new[] { made }, 2, 27097, "Live EFL", Kick, End)); // another playlist
    }

    [Fact]
    public void Scheduled_is_marked_but_ranks_below_a_recording_that_is_running()
    {
        var spans = new[] { Span(RecStatus.Scheduled, Kick, End), Span(RecStatus.Recording, Kick, Kick + 10 * Min) };
        Assert.Equal(GuideMark.Recording, GuideRecordings.For(spans, 1, 10, "Live EFL", Kick, End));
        Assert.Equal(GuideMark.Scheduled, Mark(Span(RecStatus.Scheduled, Kick, End)));
    }
}
