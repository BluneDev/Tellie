using Tellie.Core.Models;

namespace Tellie.Core.Recording;

public static class RecordingPlanner
{
    /// <summary>A scheduled recording of a guide programme, padded by the user's start-early / end-late minutes.</summary>
    public static Models.Recording ForProgramme(Channel ch, Programme p, int startEarlyMin, int endLateMin) => new()
    {
        ProviderId = ch.ProviderId,
        ChannelId = ch.Id,
        ChannelName = ch.DisplayName,
        ChannelLogo = ch.DisplayLogo,
        Title = p.Title,
        Description = p.Desc,
        AgeRating = p.AgeRating,
        ProgrammeStart = p.Start,
        ScheduledStart = p.Start - startEarlyMin * 60_000L,
        ScheduledEnd = p.Stop + endLateMin * 60_000L,
        Status = RecStatus.Scheduled,
    };

    /// <summary>Record now: from now until the programme's end (plus padding), or for <paramref name="fallbackMinutes"/>.</summary>
    public static Models.Recording RecordNow(Channel ch, Programme? current, DateTimeOffset now, int endLateMin, int fallbackMinutes = 60) => new()
    {
        ProviderId = ch.ProviderId,
        ChannelId = ch.Id,
        ChannelName = ch.DisplayName,
        ChannelLogo = ch.DisplayLogo,
        Title = current?.Title ?? $"{ch.DisplayName} {now.LocalDateTime:g}",
        Description = current?.Desc,
        AgeRating = current?.AgeRating,
        ProgrammeStart = current?.Start,   // ties the recording to the programme that is on, so the guide marks that cell
        ScheduledStart = now.ToUnixTimeMilliseconds(),
        ScheduledEnd = (current?.Stop ?? now.AddMinutes(fallbackMinutes).ToUnixTimeMilliseconds()) + endLateMin * 60_000L,
        Status = RecStatus.Scheduled,
    };

    /// <summary>
    /// On startup: recordings still marked Recording were interrupted (Stopped); Scheduled ones whose window has
    /// passed are Missed. A scheduled one still inside its window is returned in <c>StartNow</c> so the rest is recorded.
    /// </summary>
    public static (List<Models.Recording> Changed, List<Models.Recording> StartNow) Reconcile(IEnumerable<Models.Recording> all, DateTimeOffset now)
    {
        var ms = now.ToUnixTimeMilliseconds();
        var changed = new List<Models.Recording>();
        var start = new List<Models.Recording>();
        foreach (var r in all)
        {
            if (r.ServerId != null) continue; // the server records it whether or not this is running
            if (r.Status == RecStatus.Recording)
            {
                r.Status = RecStatus.Stopped; r.StatusReason = "The app closed while recording."; r.ActualEnd ??= ms;
                changed.Add(r);
            }
            else if (r.Status == RecStatus.Scheduled)
            {
                if (r.ScheduledEnd <= ms) { r.Status = RecStatus.Missed; r.StatusReason = "The app was not running."; changed.Add(r); }
                else if (r.ScheduledStart <= ms) start.Add(r);
            }
        }
        return (changed, start);
    }

    public static bool Overlaps(Models.Recording a, Models.Recording b) => a.ScheduledStart < b.ScheduledEnd && b.ScheduledStart < a.ScheduledEnd;

    /// <summary>File name safe on Windows: "Channel - Title - 2024-01-31 18-30.ts".</summary>
    public static string FileName(Models.Recording r)
    {
        var when = DateTimeOffset.FromUnixTimeMilliseconds(r.ScheduledStart).ToLocalTime();
        var raw = $"{r.ChannelName} - {r.Title} - {when:yyyy-MM-dd HH-mm}";
        var bad = Path.GetInvalidFileNameChars();
        var clean = new string(raw.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (clean.Length > 150) clean = clean[..150];
        return clean + ".ts";
    }

    /// <summary>
    /// Connections needed: with an Xtream limit, recording while watching another channel needs two.
    /// Returns true when starting would exceed <paramref name="maxConnections"/>.
    /// </summary>
    public static bool ExceedsConnections(int? maxConnections, int activeStreams) => maxConnections is > 0 && activeStreams + 1 > maxConnections;
}
