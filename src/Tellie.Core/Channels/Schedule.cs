using Tellie.Core.Models;

namespace Tellie.Core.Channels;

public static class Schedule
{
    /// <summary>
    /// One programme at a time: where entries overlap, the one that started most recently wins, then the shorter,
    /// then the later listed. What is left of the others fills the time around it. Takes one channel's programmes.
    /// </summary>
    public static List<Programme> WithoutOverlaps(IReadOnlyList<Programme> programmes)
    {
        var result = new List<Programme>(programmes.Count);
        var cluster = new List<Programme>();
        long end = long.MinValue;
        foreach (var p in programmes.Where(p => p.Stop > p.Start).OrderBy(p => p.Start))
        {
            if (p.Start >= end) { Flatten(cluster, result); cluster.Clear(); }
            cluster.Add(p);
            end = Math.Max(end, p.Stop);
        }
        Flatten(cluster, result);
        return result;
    }

    private static void Flatten(List<Programme> cluster, List<Programme> into)
    {
        if (cluster.Count < 2) { into.AddRange(cluster); return; }
        var edges = cluster.SelectMany(p => new[] { p.Start, p.Stop }).Distinct().Order().ToArray();
        Programme? last = null;
        for (var i = 0; i < edges.Length - 1; i++)
        {
            long from = edges[i], to = edges[i + 1];
            var shown = cluster.Where(p => p.Start <= from && p.Stop >= to)
                .OrderByDescending(p => p.Start).ThenBy(p => p.Stop).ThenByDescending(p => p.Id)
                .FirstOrDefault();
            if (shown == null) { last = null; continue; }
            if (shown == last) into[^1].Stop = to;
            else into.Add(Piece(shown, from, to));
            last = shown;
        }
    }

    private static Programme Piece(Programme p, long start, long stop) => new()
    {
        Id = p.Id, SourceId = p.SourceId, XmltvId = p.XmltvId, Start = start, Stop = stop, Title = p.Title, Desc = p.Desc,
        EpisodeNum = p.EpisodeNum, Icon = p.Icon, AgeRating = p.AgeRating, ChannelId = p.ChannelId, OffsetMinutes = p.OffsetMinutes,
    };
}
