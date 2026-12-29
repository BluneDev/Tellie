using System.Text;
using System.Security.Cryptography;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tellie.Core.Epg;
using Tellie.Core.Models;

namespace Tellie.Core.Sports;

public enum GameState { Pre, In, Post }

public sealed record League(string Key, string Name, string Sport);

/// <summary>A club found by searching. <c>League</c> is ESPN's short name for where it plays, such as "sco.3".</summary>
public sealed record TeamHit(string Id, string Name, string League, string Competition, string? Logo);

/// <summary>What is remembered about a followed club so that it can be found again.</summary>
public sealed record TeamRef(string Id, string League);

public sealed record Competitor(string Id, string Name, string Abbrev, string? Score, string? Logo, bool Winner);

public sealed record Game(
    string Id, string LeagueKey, string LeagueName, DateTimeOffset Start, GameState State, string StatusText,
    Competitor Home, Competitor Away, IReadOnlyList<string> Broadcasts, string? Venue)
{
    public string Title => $"{Away.Name} at {Home.Name}";
    public bool IsLive => State == GameState.In;
    public string ReminderTitle => $"{Home.Name} v {Away.Name} ({LeagueName})";
}

public sealed record StandingRow(int Rank, string Team, string? Logo, int Played, int Won, int Drawn, int Lost, string Points)
{
    public string Id { get; init; } = "";
    public string GoalDiff { get; init; } = "";
    /// <summary>What finishing here earns, such as "Promotion" or "Relegation", and ESPN's colour for it.</summary>
    public string Zone { get; init; } = "";
    public string ZoneColour { get; init; } = "";
    /// <summary>The conference or group, in tables that have more than one.</summary>
    public string Group { get; init; } = "";
}

/// <summary>
/// ESPN's public site API plus the jolpi.ca Ergast mirror for F1 tables. These are undocumented endpoints and can change;
/// all parsing is defensive and a failed call yields an empty result, never an exception into the UI.
/// </summary>
public sealed class EspnClient
{
    public const string SiteApi = "https://site.web.api.espn.com/apis"; // site.api refuses apps (403)

    public static readonly IReadOnlyList<League> Leagues = new League[]
    {
        new("soccer/eng.1", "Premier League", "Football"), new("soccer/eng.2", "Championship", "Football"),
        new("soccer/eng.fa", "FA Cup", "Football"), new("soccer/sco.1", "Scottish Premiership", "Football"),
        new("soccer/esp.1", "La Liga", "Football"), new("soccer/ger.1", "Bundesliga", "Football"),
        new("soccer/ita.1", "Serie A", "Football"), new("soccer/fra.1", "Ligue 1", "Football"),
        new("soccer/uefa.champions", "Champions League", "Football"), new("soccer/uefa.europa", "Europa League", "Football"),
        new("soccer/usa.1", "MLS", "Football"),
        new("soccer/bra.1", "Brasileirão", "Football"), new("soccer/bra.2", "Brasileirão Série B", "Football"),
        new("soccer/bra.copa_do_brazil", "Copa do Brasil", "Football"),
        new("soccer/eng.3", "League One", "Football"), new("soccer/eng.4", "League Two", "Football"),
        new("soccer/eng.5", "National League", "Football"), new("soccer/eng.league_cup", "League Cup", "Football"),
        new("soccer/sco.2", "Scottish Championship", "Football"),
        new("football/nfl", "NFL", "American football"), new("football/college-football", "College football", "American football"),
        new("basketball/nba", "NBA", "Basketball"), new("basketball/mens-college-basketball", "College basketball", "Basketball"),
        new("hockey/nhl", "NHL", "Hockey"), new("baseball/mlb", "MLB", "Baseball"),
        new("rugby/267979", "Premiership Rugby", "Rugby union"), new("rugby/164205", "Six Nations", "Rugby union"),
        new("cricket/8676", "IPL", "Cricket"),
        new("tennis/atp", "ATP", "Tennis"), new("tennis/wta", "WTA", "Tennis"),
        new("mma/ufc", "UFC", "MMA"), new("golf/pga", "PGA Tour", "Golf"),
        new("racing/f1", "Formula 1", "Motorsport"),
        new("darts/pdc-world-championship", "PDC World Championship", "Darts"),
        new("rugby-league/super-league", "Super League", "Rugby league"),
    };

    /// <summary>
    /// Darts is not on ESPN. Its fixtures and results come from the data behind BBC Sport's scores pages (undocumented, like ESPN's):
    /// one request answers every darts tournament in a span of days, and the part of a league key after "darts/" names the tournament.
    /// </summary>
    public const string DartsPrefix = "darts/";
    public const string RugbyLeaguePrefix = "rugby-league/";
    public const string DartsApi = "https://web-cdn.api.bbci.co.uk/wc-poll-data/container/sport-data-scores-fixtures";

    public static bool IsDarts(League league) => league.Key.StartsWith(DartsPrefix, StringComparison.Ordinal);
    /// <summary>Read from BBC Sport's scores data rather than ESPN: darts and rugby league.</summary>
    public static bool IsBbc(League league) => IsBbc(league.Key);
    public static bool IsBbc(string leagueKey) => leagueKey.StartsWith(DartsPrefix, StringComparison.Ordinal) || leagueKey.StartsWith(RugbyLeaguePrefix, StringComparison.Ordinal);

    private static string BbcUrl(League league, DateOnly from, DateOnly to) =>
        $"{DartsApi}?selectedStartDate={from:yyyy-MM-dd}&selectedEndDate={to:yyyy-MM-dd}&todayDate={DateOnly.FromDateTime(DateTime.Now):yyyy-MM-dd}&urn=urn%3Abbc%3Asportsdata%3A{league.Key[..league.Key.IndexOf('/')]}&useSdApi=false";

    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, (DateTime At, string Json)> _recent = new();
    private readonly string? _saved;
    private readonly AsyncLocal<bool> _savedOnly = new();

    /// <param name="savedFolder">Where the last answers are kept between runs; null keeps none.</param>
    public EspnClient(HttpClient http, string? savedFolder = null) { _http = http; _saved = savedFolder; }

    /// <summary>
    /// Until disposed, requests made from here are answered with what was last received, without asking the service
    /// (nothing where there is none), so a screen can be drawn at once and then refreshed.
    /// </summary>
    public IDisposable ServeSaved()
    {
        _savedOnly.Value = true;
        return new Restore(_savedOnly);
    }

    private sealed class Restore(AsyncLocal<bool> flag) : IDisposable
    {
        public void Dispose() => flag.Value = false;
    }

    private string? SavedPath(string url) =>
        _saved == null ? null : Path.Combine(_saved, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))) + ".json");

    private async Task<string?> ReadSaved(string url, CancellationToken ct)
    {
        try
        {
            // A fortnight old is too stale to show, even for a moment.
            return SavedPath(url) is { } path && File.Exists(path) && File.GetLastWriteTimeUtc(path) > DateTime.UtcNow.AddDays(-14)
                ? await File.ReadAllTextAsync(path, ct).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private async Task Save(string url, string json, CancellationToken ct)
    {
        if (SavedPath(url) is not { } path) return;
        try
        {
            Directory.CreateDirectory(_saved!);
            var part = path + "." + Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(part, json, ct).ConfigureAwait(false);
            File.Move(part, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // only a shortcut: the answer is still good
    }

    public async Task<List<Game>> GetGamesAsync(League league, DateOnly? date = null, CancellationToken ct = default)
    {
        if (IsBbc(league))
        {
            var day = date ?? DateOnly.FromDateTime(DateTime.Now);
            var darts = await TryGet(BbcUrl(league, day, day), ct).ConfigureAwait(false);
            return darts == null ? new() : ParseBbc(darts, league);
        }
        var url = $"{SiteApi}/site/v2/sports/{league.Key}/scoreboard" + (date is { } d ? $"?dates={d:yyyyMMdd}" : "");
        var json = await TryGet(url, ct).ConfigureAwait(false);
        return json == null ? new() : ParseScoreboard(json, league);
    }

    /// <summary>A whole month of a competition. ESPN accepts a month or a day here, but not a range of dates.</summary>
    public async Task<List<Game>> GetMonthAsync(League league, DateOnly month, CancellationToken ct = default)
    {
        if (IsBbc(league))
        {
            var first = new DateOnly(month.Year, month.Month, 1);
            var darts = await TryGet(BbcUrl(league, first, first.AddMonths(1).AddDays(-1)), ct).ConfigureAwait(false);
            return darts == null ? new() : ParseBbc(darts, league);
        }
        var json = await TryGet($"{SiteApi}/site/v2/sports/{league.Key}/scoreboard?dates={month:yyyyMM}", ct).ConfigureAwait(false);
        return json == null ? new() : ParseScoreboard(json, league);
    }

    /// <summary>
    /// Each team's next game, looking up to three months ahead: football and followed competitions first,
    /// the other sports only for a team not found there.
    /// </summary>
    public async Task<Dictionary<string, Game?>> GetNextGamesAsync(IReadOnlyList<string> teams, IReadOnlyCollection<string> followed,
        DateTimeOffset now, CancellationToken ct = default, IEnumerable<string>? homeLeagues = null)
    {
        var found = teams.Distinct().ToDictionary(t => t, _ => (Game?)null);
        var likely = Leagues.Where(l => l.Sport == "Football" || followed.Contains(l.Key))
            .Concat((homeLeagues ?? Array.Empty<string>()).Select(LeagueFor)).DistinctBy(l => l.Key).ToList();
        foreach (var leagues in new[] { likely, Leagues.Except(likely).ToList() })
            for (var ahead = 0; ahead < 3; ahead++)
            {
                var missing = found.Where(f => f.Value == null).Select(f => f.Key).ToList();
                if (missing.Count == 0) return found;
                var month = DateOnly.FromDateTime(now.LocalDateTime).AddMonths(ahead);
                var games = (await Task.WhenAll(leagues.Select(l => GetMonthAsync(l, month, ct))).ConfigureAwait(false)).SelectMany(g => g).ToList();
                foreach (var team in missing) found[team] = NextGames.For(team, games, now);
            }
        return found;
    }

    /// <summary>A team's results this season, or with <paramref name="upcoming"/> its league fixtures to come.</summary>
    public async Task<List<Game>> GetScheduleAsync(League league, string teamId, bool upcoming, CancellationToken ct = default)
    {
        var json = await TryGet($"{SiteApi}/site/v2/sports/{league.Key}/teams/{teamId}/schedule" + (upcoming ? "?fixture=true" : ""), ct).ConfigureAwait(false);
        return json == null ? new() : ParseScoreboard(json, league);
    }

    public async Task<TeamInfo> GetTeamAsync(League league, string teamId, CancellationToken ct = default)
    {
        var json = await TryGet($"{SiteApi}/site/v2/sports/{league.Key}/teams/{teamId}", ct).ConfigureAwait(false);
        return json == null ? TeamInfo.None : ParseTeam(json);
    }

    public async Task<List<StandingRow>> GetStandingsAsync(League league, CancellationToken ct = default)
    {
        if (IsBbc(league)) return new(); // a knockout: there is no table
        var url = $"{SiteApi}/v2/sports/{league.Key}/standings";
        var json = await TryGet(url, ct).ConfigureAwait(false);
        return json == null ? new() : ParseStandings(json);
    }

    public async Task<List<StandingRow>> GetF1DriversAsync(CancellationToken ct = default)
    {
        var json = await TryGet("https://api.jolpi.ca/ergast/f1/current/driverStandings.json", ct).ConfigureAwait(false);
        var rows = json == null ? new() : ParseErgastDrivers(json);
        return rows.Count > 0 ? rows : await GetStandingsAsync(Leagues.First(l => l.Key == "racing/f1"), ct).ConfigureAwait(false);
    }

    /// <summary>Why the last request brought nothing back, in words for the screen; null when it was answered.</summary>
    public string? Problem { get; private set; }

    private async Task<string?> TryGet(string url, CancellationToken ct, TimeSpan? fresh = null)
    {
        if (_recent.TryGetValue(url, out var had) && had.At > DateTime.UtcNow - (fresh ?? TimeSpan.FromMinutes(1))) return had.Json;
        if (_savedOnly.Value) return await ReadSaved(url, ct).ConfigureAwait(false);
        try
        {
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
            Problem = resp.IsSuccessStatusCode ? null : $"The scores service refused the request (error {(int)resp.StatusCode}).";
            if (!resp.IsSuccessStatusCode) return await ReadSaved(url, ct).ConfigureAwait(false);
            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            _recent[url] = (DateTime.UtcNow, json);
            await Save(url, json, ct).ConfigureAwait(false);
            return json;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Problem = "The scores service could not be reached.";
            return await ReadSaved(url, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Scorers, cards, substitutions, stats and line-ups of one game; null when the service has none for it.</summary>
    public async Task<MatchDetail?> GetMatchAsync(Game game, CancellationToken ct = default)
    {
        if (IsBbc(game.LeagueKey)) return null;
        var json = await TryGet($"{SiteApi}/site/v2/sports/{game.LeagueKey}/summary?event={Uri.EscapeDataString(game.Id)}", ct, TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        return json == null ? null : MatchSummary.Parse(json);
    }

    /// <summary>Football clubs whose name matches, from any country and division.</summary>
    public async Task<List<TeamHit>> SearchTeamsAsync(string query, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length < 2) return new();
        var json = await TryGet($"{SiteApi}/common/v3/search?query={Uri.EscapeDataString(query)}&type=team&sport=soccer&limit=30", ct).ConfigureAwait(false);
        return json == null ? new() : ParseTeamSearch(json);
    }

    // Followed teams are known by name, so a club's women's side cannot be told from the men's: leave them out.
    private static readonly Regex Womens = new(@"\.w(\.|$)|wchampions|wwc|women|weuro", RegexOptions.IgnoreCase);

    public static List<TeamHit> ParseTeamSearch(string json)
    {
        var hits = new List<TeamHit>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return hits;
            foreach (var item in items.EnumerateArray())
            {
                var league = Str(item, "defaultLeagueSlug") ?? Str(item, "league") ?? "";
                if (Str(item, "sport") != "soccer" || league.Length == 0 || Womens.IsMatch(league)) continue;
                if (Str(item, "id") is not { } id || Str(item, "displayName") is not { } name) continue;
                var logo = item.TryGetProperty("logos", out var l) && l.ValueKind == JsonValueKind.Array && l.GetArrayLength() > 0 ? Str(l[0], "href") : null;
                hits.Add(new TeamHit(id, name, league, LeagueFor(league).Name, logo));
            }
        }
        catch (JsonException) { }
        return hits;
    }

    private static readonly Dictionary<string, string> Countries = new()
    {
        ["eng"] = "England", ["sco"] = "Scotland", ["wal"] = "Wales", ["nir"] = "Northern Ireland", ["irl"] = "Ireland",
        ["esp"] = "Spain", ["ger"] = "Germany", ["ita"] = "Italy", ["fra"] = "France", ["ned"] = "Netherlands",
        ["por"] = "Portugal", ["bel"] = "Belgium", ["tur"] = "Turkey", ["usa"] = "USA", ["mex"] = "Mexico",
        ["bra"] = "Brazil", ["arg"] = "Argentina", ["aus"] = "Australia", ["jpn"] = "Japan", ["sui"] = "Switzerland",
        ["aut"] = "Austria", ["den"] = "Denmark", ["nor"] = "Norway", ["swe"] = "Sweden", ["gre"] = "Greece",
    };

    private static readonly Dictionary<string, string> Others = new()
    {
        ["soccer/sco.3"] = "Scottish League One", ["soccer/sco.4"] = "Scottish League Two",
        ["soccer/ned.1"] = "Eredivisie", ["soccer/por.1"] = "Primeira Liga",
    };

    /// <summary>The listed competition of this name ("sco.3" or "soccer/sco.3"), or a football one made up for it.</summary>
    public static League LeagueFor(string slug)
    {
        var key = slug.Contains('/') ? slug : "soccer/" + slug;
        if (Leagues.FirstOrDefault(l => l.Key == key) is { } listed) return listed;
        if (Others.TryGetValue(key, out var name)) return new League(key, name, "Football");
        var country = key[(key.IndexOf('/') + 1)..].Split('.')[0];
        return new League(key, Countries.GetValueOrDefault(country, country.ToUpperInvariant()), "Football");
    }

    public static List<Game> ParseScoreboard(string json, League league)
    {
        var list = new List<Game>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array) return list;
            foreach (var e in events.EnumerateArray())
            {
                if (!e.TryGetProperty("competitions", out var comps) || comps.GetArrayLength() == 0) continue;
                var c = comps[0];
                if (!c.TryGetProperty("competitors", out var cs) || cs.ValueKind != JsonValueKind.Array) continue;
                Competitor? home = null, away = null;
                foreach (var t in cs.EnumerateArray())
                {
                    var side = Str(t, "homeAway");
                    var team = t.TryGetProperty("team", out var tm) ? tm : t.TryGetProperty("athlete", out var at) ? at : default;
                    var comp = new Competitor(
                        Str(team, "id") ?? Str(t, "id") ?? "",
                        Str(team, "displayName") ?? Str(team, "name") ?? "TBC",
                        Str(team, "abbreviation") ?? Str(team, "shortDisplayName") ?? "",
                        Str(t, "score") ?? (t.TryGetProperty("score", out var sc) ? Str(sc, "displayValue") : null),
                        Str(team, "logo") ?? FirstLogo(team) ?? Str(team, "flag"),
                        t.TryGetProperty("winner", out var w) && w.ValueKind == JsonValueKind.True);
                    if (side == "away") away = comp; else home ??= comp;
                }
                if (home == null) continue;
                away ??= new Competitor("", "", "", null, null, false);
                var status = (e.TryGetProperty("status", out var st) || c.TryGetProperty("status", out st)) && st.TryGetProperty("type", out var ty) ? ty : default;
                var state = Str(status, "state") switch { "in" => GameState.In, "post" => GameState.Post, _ => GameState.Pre };
                var broadcasts = new List<string>();
                if (c.TryGetProperty("broadcasts", out var bs) && bs.ValueKind == JsonValueKind.Array)
                    foreach (var b in bs.EnumerateArray())
                        if (b.TryGetProperty("names", out var names) && names.ValueKind == JsonValueKind.Array)
                            broadcasts.AddRange(names.EnumerateArray().Select(n => n.GetString()).Where(n => !string.IsNullOrEmpty(n))!);
                if (c.TryGetProperty("geoBroadcasts", out var gb) && gb.ValueKind == JsonValueKind.Array)
                    foreach (var b in gb.EnumerateArray())
                        if (b.TryGetProperty("media", out var m) && Str(m, "shortName") is { Length: > 0 } sn) broadcasts.Add(sn);
                var date = DateTimeOffset.TryParse(Str(e, "date"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt) ? dt : DateTimeOffset.MinValue;
                list.Add(new Game(Str(e, "id") ?? Guid.NewGuid().ToString("N"), league.Key, league.Name, date, state,
                    Str(status, "shortDetail") ?? Str(status, "description") ?? "", home, away, broadcasts.Distinct().ToList(),
                    c.TryGetProperty("venue", out var v) ? Str(v, "fullName") : null));
            }
        }
        catch (JsonException) { }
        return list.OrderBy(g => g.State == GameState.In ? 0 : 1).ThenBy(g => g.Start).ToList();
    }

    /// <summary>
    /// A darts match is two players and a score in legs or sets. The answer holds every darts tournament, so only the league's own
    /// ("darts/pdc-world-championship" keeps urn …:tournament:pdc-world-championship) is kept.
    /// </summary>
    public static List<Game> ParseBbc(string json, League league)
    {
        var list = new List<Game>();
        var tournament = league.Key[(league.Key.IndexOf('/') + 1)..];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("eventGroups", out var days) || days.ValueKind != JsonValueKind.Array) return list;
            foreach (var day in days.EnumerateArray())
            {
                if (!day.TryGetProperty("secondaryGroups", out var groups) || groups.ValueKind != JsonValueKind.Array) continue;
                foreach (var group in groups.EnumerateArray())
                {
                    if (!group.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array) continue;
                    foreach (var e in events.EnumerateArray())
                    {
                        var urn = e.TryGetProperty("tournament", out var tn) ? Str(tn, "urn") : null;
                        if (urn == null || !urn.EndsWith(":" + tournament, StringComparison.Ordinal)) continue;
                        if (!e.TryGetProperty("home", out var h) || !e.TryGetProperty("away", out var a)) continue;
                        var state = Str(e, "status") switch { "PostEvent" => GameState.Post, "MidEvent" => GameState.In, _ => GameState.Pre };
                        var round = e.TryGetProperty("round", out var r) ? Str(r, "fullName") : null;
                        var winner = state == GameState.Post && int.TryParse(Str(h, "score"), out var hs) && int.TryParse(Str(a, "score"), out var asc) ? hs.CompareTo(asc) : 0;
                        var start = DateTimeOffset.TryParse(Str(e, "startDateTime"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt) ? dt : DateTimeOffset.MinValue;
                        list.Add(new Game(Str(e, "id") ?? Guid.NewGuid().ToString("N"), league.Key, league.Name, start, state,
                            state == GameState.Post ? "Full time" : state == GameState.In ? "Live" : round ?? "",
                            DartsPlayer(h, state, winner > 0), DartsPlayer(a, state, winner < 0), Array.Empty<string>(),
                            e.TryGetProperty("venue", out var v) ? Str(v, "name") : null));
                    }
                }
            }
        }
        catch (JsonException) { }
        return list.OrderBy(g => g.State == GameState.In ? 0 : 1).ThenBy(g => g.Start).ToList();
    }

    private static Competitor DartsPlayer(JsonElement p, GameState state, bool winner)
    {
        var name = Str(p, "fullName") ?? "TBC";
        var score = state == GameState.Pre ? null : Str(p, "score");
        return new Competitor(Str(p, "id") ?? "", name, Str(p, "shortName") ?? name, score == "-" ? null : score, null, winner);
    }

    public static List<StandingRow> ParseStandings(string json)
    {
        var rows = new List<StandingRow>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var (group, entries) in FindEntries(doc.RootElement, ""))
            {
                var i = 0;
                foreach (var en in entries.EnumerateArray())
                {
                    i++;
                    var team = en.TryGetProperty("team", out var t) ? t : en.TryGetProperty("athlete", out var a) ? a : default; // F1 and other individual sports
                    var stats = new Dictionary<string, string>();
                    if (en.TryGetProperty("stats", out var ss) && ss.ValueKind == JsonValueKind.Array)
                        foreach (var s in ss.EnumerateArray())
                        {
                            var name = Str(s, "name"); if (name == null) continue;
                            stats[name] = Str(s, "displayValue") ?? Str(s, "value") ?? "";
                        }
                    int N(string k) => stats.TryGetValue(k, out var v) && int.TryParse(v, out var n) ? n : 0;
                    var note = en.TryGetProperty("note", out var nt) ? nt : default;
                    rows.Add(new StandingRow(
                        stats.TryGetValue("rank", out var rk) && int.TryParse(rk, out var rkn) ? rkn : i,
                        Str(team, "displayName") ?? "?", Str(team, "logos") ?? FirstLogo(team),
                        N("gamesPlayed"), N("wins"), N("ties") + N("draws"), N("losses"),
                        stats.GetValueOrDefault("points") ?? stats.GetValueOrDefault("championshipPts") ?? stats.GetValueOrDefault("winPercent") ?? "")
                    {
                        Id = Str(team, "id") ?? "", GoalDiff = stats.GetValueOrDefault("pointDifferential") ?? "", Group = group,
                        Zone = Str(note, "description")?.Trim() ?? "", ZoneColour = Str(note, "color") ?? "",
                    });
                }
            }
        }
        catch (JsonException) { }
        var groups = rows.Select(r => r.Group).Distinct().ToList();
        return rows.OrderBy(r => groups.IndexOf(r.Group)).ThenBy(r => r.Rank).ToList();
    }

    public static TeamInfo ParseTeam(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("team", out var team)) return TeamInfo.None;
            var stats = new Dictionary<string, double>();
            if (team.TryGetProperty("record", out var record) && record.TryGetProperty("items", out var items) && items.GetArrayLength() > 0
                && items[0].TryGetProperty("stats", out var all))
                foreach (var s in all.EnumerateArray())
                    if (Str(s, "name") is { } name && s.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Number)
                        stats[name] = value.GetDouble();
            return new TeamInfo(Str(team, "standingSummary") ?? "", stats);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return TeamInfo.None; }
    }

    private static IEnumerable<(string Group, JsonElement Entries)> FindEntries(JsonElement root, string group)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("standings", out var s) && s.TryGetProperty("entries", out var en) && en.ValueKind == JsonValueKind.Array) yield return (group, en);
            if (root.TryGetProperty("children", out var ch) && ch.ValueKind == JsonValueKind.Array)
                foreach (var c in ch.EnumerateArray())
                    foreach (var x in FindEntries(c, Str(c, "name") ?? group)) yield return x;
        }
    }

    private static string? FirstLogo(JsonElement team) =>
        team.ValueKind == JsonValueKind.Object && team.TryGetProperty("logos", out var l) && l.ValueKind == JsonValueKind.Array && l.GetArrayLength() > 0 ? Str(l[0], "href") : null;

    public static List<StandingRow> ParseErgastDrivers(string json)
    {
        var rows = new List<StandingRow>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var lists = doc.RootElement.GetProperty("MRData").GetProperty("StandingsTable").GetProperty("StandingsLists");
            if (lists.GetArrayLength() == 0) return rows;
            foreach (var d in lists[0].GetProperty("DriverStandings").EnumerateArray())
            {
                var drv = d.GetProperty("Driver");
                var team = d.TryGetProperty("Constructors", out var cs) && cs.GetArrayLength() > 0 ? Str(cs[0], "name") : null;
                rows.Add(new StandingRow(int.TryParse(Str(d, "position"), out var p) ? p : rows.Count + 1,
                    $"{Str(drv, "givenName")} {Str(drv, "familyName")}" + (team != null ? $" ({team})" : ""), null,
                    0, int.TryParse(Str(d, "wins"), out var w) ? w : 0, 0, 0, Str(d, "points") ?? ""));
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
        return rows;
    }

    private static string? Str(JsonElement e, string prop)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(prop, out var v)) return null;
        return v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null };
    }
}

/// <summary>A followed team's next fixture.</summary>
public static class NextGames
{
    /// <summary>The game being played now, or else the soonest still to come.</summary>
    public static Game? For(string team, IEnumerable<Game> games, DateTimeOffset now) => games
        .Where(g => (g.Home.Name == team || g.Away.Name == team) && (g.State == GameState.In || g.State == GameState.Pre && g.Start > now.AddHours(-3)))
        .OrderBy(g => g.State == GameState.In ? 0 : 1).ThenBy(g => g.Start)
        .FirstOrDefault();

    public static string Countdown(DateTimeOffset start, DateTimeOffset now) =>
        (start.LocalDateTime.Date - now.LocalDateTime.Date).Days switch { <= 0 => "Today", 1 => "Tomorrow", var days => $"In {days} days" };
}

/// <summary>Finds which of the user's channels is showing a game.</summary>
public static class SportsChannelMatcher
{
    private static readonly Regex NothingToWatch = new(@"\bradio\b|\bended\b", RegexOptions.IgnoreCase);

    /// <summary>False for a radio station, or an event channel marked as ended: neither is somewhere to watch a game.</summary>
    public static bool Watchable(string channelName, string? categoryName) => !NothingToWatch.IsMatch(channelName) && !(categoryName != null && NothingToWatch.IsMatch(categoryName));

    /// <summary>A game finished long enough ago that no channel is showing it any more.</summary>
    public static bool IsOver(Game game, DateTimeOffset now) => game.State == GameState.Post && now > game.Start.AddHours(4);

    /// <summary>A channel matches when its normalised name contains a broadcaster name (e.g. "Sky Sports Main Event").</summary>
    public static IEnumerable<Channel> ByBroadcast(Game game, IEnumerable<Channel> channels)
    {
        var keys = game.Broadcasts.Select(NameNormaliser.Normalise).Where(k => k.Length >= 3).Distinct().ToList();
        if (keys.Count == 0) return Enumerable.Empty<Channel>();
        return channels.Where(c =>
        {
            var n = NameNormaliser.Normalise(c.Name);
            return keys.Any(k => n.Contains(k, StringComparison.Ordinal) || (n.Length >= 4 && k.Contains(n, StringComparison.Ordinal)));
        });
    }

    /// <summary>
    /// The channels to offer for one game: the same channel listed again (another copy, another playlist) counts once, the sharpest
    /// picture comes first, and no more than <paramref name="max"/> are kept so the list stays short.
    /// </summary>
    public static List<Channel> BestFew(IEnumerable<Channel> channels, int max = 5) =>
        channels.GroupBy(c => NameNormaliser.Normalise(c.Name))
            .Select(g => g.OrderByDescending(c => NameNormaliser.QualityRank(c.Name)).First()) // OrderBy is stable: on a tie the first listed stays
            .OrderByDescending(c => NameNormaliser.QualityRank(c.Name))
            .Take(max).ToList();

    /// <summary>Some providers give each football club a channel of its own, named after it.</summary>
    public static IEnumerable<Channel> ByClubName(Game game, IEnumerable<Channel> channels)
    {
        if (!game.LeagueKey.StartsWith("soccer/", StringComparison.Ordinal)) return Enumerable.Empty<Channel>();
        var clubs = new[] { ClubKeys(game.Home), ClubKeys(game.Away) };
        return channels.Where(c =>
        {
            var name = NameNormaliser.Normalise(c.Name);
            bool Named(List<string> keys) => keys.Any(k => name.Contains(k, StringComparison.Ordinal));
            // A channel named for a fixture ("20:00 Us v Them") shows that fixture only, so it must name both sides.
            return Fixture.IsMatch(c.Name) ? clubs.All(Named) : clubs.Any(Named);
        });
    }

    /// <summary>Only channels made for this one fixture ("Bournemouth v. Coventry City"), not a club's own channel.</summary>
    public static IEnumerable<Channel> ByFixtureName(Game game, IEnumerable<Channel> channels)
    {
        if (!game.LeagueKey.StartsWith("soccer/", StringComparison.Ordinal)) return Enumerable.Empty<Channel>();
        var clubs = new[] { ClubKeys(game.Home), ClubKeys(game.Away) };
        return channels.Where(c =>
        {
            if (!Fixture.IsMatch(c.Name)) return false;
            var name = NameNormaliser.Normalise(c.Name);
            return clubs.All(keys => keys.Any(k => name.Contains(k, StringComparison.Ordinal)));
        });
    }

    private static readonly HashSet<string> LeadingDroppable = new() { "afc", "fc" };

    /// <summary>What a channel may call a club: the full name, or without the bits listings leave off ("AFC Bournemouth" is "Bournemouth").</summary>
    private static List<string> ClubKeys(Competitor club)
    {
        var keys = new List<string>();
        var full = NameNormaliser.Normalise(club.Name);
        if (full.Length >= 5) keys.Add(full);
        var words = ClubWords(club.Name);
        while (words.Count > 1 && LeadingDroppable.Contains(words[0])) words.RemoveAt(0);
        var core = NameNormaliser.Normalise(string.Join(' ', words));
        if (core.Length >= 5 && !keys.Contains(core)) keys.Add(core);
        return keys;
    }

    private static readonly Regex Fixture = new(@"\d{1,2}:\d{2}|\bvs?\b", RegexOptions.IgnoreCase);

    /// <summary>True for a channel named for one fixture or event ("Us v Them", "20:00 Us"), not for a station.</summary>
    public static bool IsFixtureName(string channelName) => Fixture.IsMatch(channelName);

    /// <summary>
    /// A programme that names both teams also counts: in its title ("Arsenal v Chelsea"), or in its description when the title is
    /// only the show ("Live EFL": "West Brom play host to Sheffield United"). Guides shorten club names, so "West Brom" is
    /// taken as West Bromwich Albion.
    /// </summary>
    public static bool ProgrammeMatches(Game game, string programmeTitle, string? description = null)
    {
        var t = NameNormaliser.Normalise(programmeTitle + " " + description);
        var words = Words(programmeTitle + " " + description);
        bool Has(Competitor c)
        {
            if (NameNormaliser.Normalise(c.Name) is { Length: >= 3 } n && t.Contains(n, StringComparison.Ordinal)) return true;
            if (c.Abbrev.Length >= 3 && t.Contains(NameNormaliser.Normalise(c.Abbrev), StringComparison.Ordinal)) return true;
            // The club's own words, each written in full or cut short ("brom" for "bromwich"), with a trailing "Albion" or "FC" optional.
            var tokens = ClubWords(c.Name);
            return tokens.Count >= 1 && tokens.All(k => words.Any(w => w == k || (w.Length >= 4 && k.StartsWith(w, StringComparison.Ordinal))));
        }
        return Has(game.Home) && Has(game.Away);
    }

    /// <summary>Words a guide may leave off the end of a club's name. Not "United" or "City": they tell Sheffield's clubs apart.</summary>
    private static readonly HashSet<string> Droppable = new() { "fc", "afc", "albion", "hotspur", "wanderers" };

    /// <summary>Lower-case words with accents removed. NameNormaliser joins words together, which is no use for telling them apart.</summary>
    private static string[] Words(string? text) =>
        Regex.Split(NameNormaliser.StripSymbols(text ?? "").ToLowerInvariant(), @"[^\p{L}\p{Nd}]+").Where(w => w.Length > 0).ToArray();

    private static List<string> ClubWords(string name)
    {
        var words = Words(name).ToList();
        while (words.Count > 1 && Droppable.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return words;
    }

    /// <summary>Short pieces of both club names for a guide search: each club's longest word, cut to four letters ("shef", "brom").</summary>
    public static IReadOnlyList<string> SearchKeys(Game game) =>
        new[] { game.Home, game.Away }
            .Select(c => ClubWords(c.Name).OrderByDescending(w => w.Length).First())
            .Where(w => w.Length >= 3)
            .Select(w => w.Length > 4 ? w[..4] : w)
            .ToList();
}
