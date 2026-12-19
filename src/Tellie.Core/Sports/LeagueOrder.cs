namespace Tellie.Core.Sports;

/// <summary>The order the person has put the competitions in, which every SportsHub list follows.</summary>
public static class LeagueOrder
{
    /// <summary>
    /// Leagues named in <paramref name="order"/> come first, in that order. The rest follow: followed ones first, then the usual order.
    /// </summary>
    public static List<League> Apply(IEnumerable<League> leagues, IReadOnlyList<string> order, Func<League, bool> followed)
    {
        var rank = new Dictionary<string, int>();
        for (var i = 0; i < order.Count; i++) rank.TryAdd(order[i], i);
        return leagues.Select((l, i) => (l, i))
            .OrderBy(x => rank.ContainsKey(x.l.Key) ? 0 : 1)
            .ThenBy(x => rank.GetValueOrDefault(x.l.Key))
            .ThenBy(x => followed(x.l) ? 0 : 1)
            .ThenBy(x => x.i)
            .Select(x => x.l).ToList();
    }

    /// <summary>
    /// The saved order after <paramref name="key"/>, one of the <paramref name="shown"/> leagues (in the order they are on screen), is moved to
    /// place <paramref name="toIndex"/> in that list. Keys that belong to other lists keep their relative order, after the shown ones.
    /// </summary>
    public static List<string> Move(IReadOnlyList<string> order, IReadOnlyList<string> shown, string key, int toIndex)
    {
        var list = shown.ToList();
        if (list.Remove(key)) list.Insert(Math.Clamp(toIndex, 0, list.Count), key);
        else list = shown.ToList();
        return list.Concat(order.Where(k => !shown.Contains(k))).Distinct().ToList();
    }
}
