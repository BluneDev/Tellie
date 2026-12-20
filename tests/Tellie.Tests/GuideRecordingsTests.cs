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
    public void A_recording_padded_into_the_programme_before_it_does_not_mark_that_one_even_with_the_same_title()
    {
        // Two "Live PL" in a row on one channel; the second is scheduled from 5 minutes early, so it overlaps the first.
        var before = Kick - 150 * Min;
        var second = Span(RecStatus.Scheduled, Kick - 5 * Min, End + 5 * Min);
        Assert.Equal(GuideMark.Scheduled, Mark(second));
        Assert.Equal(GuideMark.None, GuideRecordings.For(new[] { second }, 1, 10, "Live EFL", before, Kick));
        // the same on another entry of the same channel
        Assert.Equal(GuideMark.None, GuideRecordings.For(new[] { second }, 1, 27097, "Live EFL", before, Kick));
        // a recording from the programme's own start (no start-early padding) never overlapped it either
        Assert.Equal(GuideMark.None, GuideRecordings.For(new[] { Span(RecStatus.Scheduled, Kick, End) }, 1, 10, "Live EFL", before, Kick));
    }

    [Fact]
    public void Record_now_with_no_programme_start_matches_by_overlap_and_ignores_a_brief_one()
    {
        var now = new RecordedSpan(1, 10, "Live EFL", null, Kick + 20 * Min, End + 5 * Min, RecStatus.Recording, 0);
        Assert.Equal(GuideMark.Recording, GuideRecordings.For(new[] { now }, 1, 27097, "Live EFL", Kick, End));
        Assert.Equal(GuideMark.None, GuideRecordings.For(new[] { now }, 1, 27097, "Live EFL", Kick - 150 * Min, Kick + 21 * Min)); // 1 minute of overlap
    }

    [Fact]
    public void Scheduled_is_marked_but_ranks_below_a_recording_that_is_running()
    {
        var spans = new[] { Span(RecStatus.Scheduled, Kick, End), Span(RecStatus.Recording, Kick, Kick + 10 * Min) };
        Assert.Equal(GuideMark.Recording, GuideRecordings.For(spans, 1, 10, "Live EFL", Kick, End));
        Assert.Equal(GuideMark.Scheduled, Mark(Span(RecStatus.Scheduled, Kick, End)));
    }
}

public class RecordNowMarkTests
{
    [Fact]
    public void Record_now_marks_the_programme_that_is_on_even_in_its_first_minute()
    {
        var ch = new Tellie.Core.Models.Channel { Id = 5, ProviderId = 1, Name = "One" };
        var now = DateTimeOffset.UtcNow;
        var on = new Tellie.Core.Models.Programme { ChannelId = 5, Title = "News", Start = now.AddSeconds(-30).ToUnixTimeMilliseconds(), Stop = now.AddMinutes(30).ToUnixTimeMilliseconds() };
        var r = Tellie.Core.Recording.RecordingPlanner.RecordNow(ch, on, now, 0);
        Assert.Equal(on.Start, r.ProgrammeStart);
        var spans = new List<Tellie.Core.Recording.RecordedSpan> { Tellie.Core.Recording.GuideRecordings.Span(r, now.ToUnixTimeMilliseconds()) };
        Assert.Equal(Tellie.Core.Recording.GuideMark.Scheduled, Tellie.Core.Recording.GuideRecordings.For(spans, 1, 5, "News", on.Start, on.Stop));
        // the programme after it is not marked
        Assert.Equal(Tellie.Core.Recording.GuideMark.None, Tellie.Core.Recording.GuideRecordings.For(spans, 1, 5, "Film", on.Stop, on.Stop + 3_600_000));
    }
}
