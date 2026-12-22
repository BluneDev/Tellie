using Tellie.Playback;

namespace Tellie.App.Services;

/// <summary>
/// Which subtitle track to switch on. A live stream can send its subtitles late, drop them and bring them back; the choice
/// is made again each time the tracks change, not only when playing starts.
/// </summary>
public static class SubtitleChoice
{
    /// <param name="chosen">What was picked in the player: a track's name, "" for Off, null when nothing was picked.</param>
    /// <returns>The track to select, or null to leave things as they are.</returns>
    public static int? ToSelect(string? chosen, bool on, string? language, IReadOnlyList<TrackInfo> tracks, int current)
    {
        if (chosen == "" || chosen == null && !on) return null;
        var subs = tracks.Where(t => t.Id >= 0).ToList();
        if (subs.Count == 0 || subs.Any(t => t.Id == current)) return null;
        var want = chosen ?? language;
        return (subs.FirstOrDefault(t => !string.IsNullOrEmpty(want) && t.Name.Contains(want, StringComparison.OrdinalIgnoreCase)) ?? subs[0]).Id;
    }
}
