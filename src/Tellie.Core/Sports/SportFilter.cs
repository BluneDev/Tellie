namespace Tellie.Core.Sports;

/// <summary>What belongs to the sport chosen on SportsHub.</summary>
public static class SportFilter
{
    /// <summary>The competitions the home page picks its games from.</summary>
    public static List<League> Featured(string sport, IReadOnlyCollection<string> followed)
    {
        var all = EspnClient.Leagues.Where(l => l.Sport == sport).ToList();
        var mine = all.Where(l => followed.Contains(l.Key)).ToList();
        if (mine.Count > 0) return mine;
        var usual = all.Where(l => l.Key is "soccer/eng.1" or "soccer/uefa.champions").ToList();
        return usual.Count > 0 ? usual : all.Take(6).ToList();
    }

    /// <summary>The sport a followed team plays: where it was found, else its next game; football when neither says.</summary>
    public static string SportOf(string? foundLeague, string? nextLeague) =>
        (foundLeague ?? nextLeague) is { } league ? EspnClient.LeagueFor(league).Sport : "Football";
}
