using Tellie.Core.Models;
using Rec = Tellie.Core.Models.Recording;

namespace Tellie.Core.Recording;

/// <summary>How the guide marks a programme: red when it is recording, outlined red when only part of it was recorded.</summary>
public enum GuideMark { None, Scheduled, Recorded, Part, Recording }

/// <summary>A recording as the guide needs it: where, what, and the time it covers.</summary>
public sealed record RecordedSpan(long ProviderId, long? ChannelId, string Title, long? ProgrammeStart, long Start, long End, RecStatus Status, long Bytes);

public static class GuideRecordings
{
    /// <summary>Recording that begins or ends this close to the programme's own times counts as the whole of it.</summary>
    private const long SlackMs = 2 * 60_000;

    public static RecordedSpan Span(Rec r, long nowMs)
    {
        var start = r.ActualStart ?? r.ScheduledStart;
        var end = r.Status == RecStatus.Recording ? Math.Max(nowMs, start) : r.ActualEnd ?? r.ScheduledEnd;
        return new RecordedSpan(r.ProviderId, r.ChannelId, r.Title, r.ProgrammeStart, start, end, r.Status, r.ServerId != null ? 1 : r.Bytes); // the server keeps the size to itself
    }

    /// <summary>
    /// The mark for one programme on one channel. A recording matches the channel it was made from, or, since a playlist often lists the
    /// same channel twice, any channel of that playlist showing the same title at the same time.
    /// </summary>
    public static GuideMark For(IReadOnlyList<RecordedSpan> spans, long providerId, long channelId, string title, long programmeStart, long programmeStop)
    {
        var best = GuideMark.None;
        foreach (var s in spans)
        {
            var sameChannel = s.ChannelId == channelId && s.ProgrammeStart == programmeStart;
            // A recording made from a programme knows where that programme began, so it belongs to the one that begins then. Matching on
            // title and overlap alone marked the programme before as well when both had one title ("Live PL" twice) and the start-early
            // padding reached back into it. Record-now has no programme start: it counts where it overlaps by more than the slack.
            var sameShow = s.ProviderId == providerId && string.Equals(s.Title, title, StringComparison.OrdinalIgnoreCase)
                && (s.ProgrammeStart is { } ps
                    ? Math.Abs(ps - programmeStart) <= SlackMs
                    : Math.Min(s.End, programmeStop) - Math.Max(s.Start, programmeStart) > SlackMs);
            if (!sameChannel && !sameShow) continue;
            var mark = s.Status switch
            {
                RecStatus.Recording => GuideMark.Recording,
                RecStatus.Scheduled => GuideMark.Scheduled,
                RecStatus.Done or RecStatus.Stopped or RecStatus.Failed when s.Bytes > 0 =>
                    s.Start > programmeStart + SlackMs || s.End < programmeStop - SlackMs ? GuideMark.Part : GuideMark.Recorded,
                _ => GuideMark.None,
            };
            if (mark > best) best = mark;
        }
        return best;
    }
}
