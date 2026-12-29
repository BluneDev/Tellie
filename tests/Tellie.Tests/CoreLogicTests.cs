using System.Net;
using Rec = Tellie.Core.Models.Recording;
using System.Text;
using Tellie.Core.Backup;
using Tellie.Core.Channels;
using Tellie.Core.Epg;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Tellie.Core.Sports;
using Tellie.Core.Xtream;

namespace Tellie.Tests;

public class NameNormaliserTests
{
    [Theory]
    [InlineData("BBC One HD", "bbc1")]
    [InlineData("BBC 1", "bbc1")]
    [InlineData("UK: Sky Sports Main Event 4K", "uk" + "skysportsmainevent")]
    [InlineData("Café   Télé [FHD]", "cafetele")]
    [InlineData("ITV 2 +1", "itv2plus1")]
    [InlineData("ᴿᴬᵂ ESPN", "espn")]
    [InlineData("Rock & Pop", "rockandpop")]
    public void Normalises(string input, string expected) => Assert.Equal(expected, NameNormaliser.Normalise(input));

    [Fact]
    public void Quality_ranks_order_4k_above_hd_above_sd()
    {
        Assert.True(NameNormaliser.QualityRank("X 4K") > NameNormaliser.QualityRank("X FHD"));
        Assert.True(NameNormaliser.QualityRank("X FHD") > NameNormaliser.QualityRank("X HD"));
        Assert.True(NameNormaliser.QualityRank("X HD") > NameNormaliser.QualityRank("X SD"));
    }
}

public class EpgMatcherTests
{
    private static Channel Ch(long id, string name, string? tvg = null) => new() { Id = id, Name = name, TvgId = tvg, EpgChannelId = tvg };
    private static EpgChannel Ep(long src, string id, string name) => new() { SourceId = src, XmltvId = id, DisplayName = name, NormalisedName = NameNormaliser.Normalise(name) };

    [Fact]
    public void Matches_by_id_first_then_by_name_in_source_priority_order()
    {
        var links = EpgMatcher.Match(
            new[] { Ch(1, "Whatever", "bbc1.uk"), Ch(2, "ITV 1 HD"), Ch(3, "Unknown") },
            new long[] { 20, 10 },
            new[] { Ep(10, "bbc1.uk", "BBC One"), Ep(10, "itv1", "ITV1"), Ep(20, "itv1.alt", "ITV 1") });
        Assert.Equal("bbc1.uk", links.Single(l => l.ChannelId == 1).XmltvId);
        var itv = links.Single(l => l.ChannelId == 2);
        Assert.Equal((20L, "itv1.alt"), (itv.SourceId, itv.XmltvId)); // source 20 outranks 10
        Assert.DoesNotContain(links, l => l.ChannelId == 3);
    }

    [Fact]
    public void Borrows_a_guide_from_a_sibling_with_the_same_normalised_name()
    {
        var links = EpgMatcher.Match(new[] { Ch(1, "BBC One HD", "bbc1.uk"), Ch(2, "BBC One SD") }, new long[] { 1 }, new[] { Ep(1, "bbc1.uk", "BBC One") });
        Assert.Equal(2, links.Count);
        var none = EpgMatcher.Match(new[] { Ch(1, "BBC One HD", "bbc1.uk"), Ch(2, "BBC One SD") }, new long[] { 1 }, new[] { Ep(1, "bbc1.uk", "BBC One") }, borrowSiblings: false);
        Assert.Equal(2, none.Count); // matches by normalised name anyway
    }

    [Fact]
    public void Manual_links_win_and_an_empty_link_removes_the_guide()
    {
        var manual = new Dictionary<long, EpgLink> { [1] = new(1, 1, "", true) };
        var links = EpgMatcher.Match(new[] { Ch(1, "BBC One", "bbc1.uk") }, new long[] { 1 }, new[] { Ep(1, "bbc1.uk", "BBC One") }, manual);
        Assert.Empty(links);
    }
}

public class ChannelRulesTests
{
    [Fact]
    public void At_the_same_quality_a_source_seen_at_50_frames_goes_first()
    {
        var sources = new[] { new Channel { Id = 1, Name = "A FHD" }, new Channel { Id = 2, Name = "A FHD" }, new Channel { Id = 3, Name = "A HD" } };
        Assert.Equal(new long[] { 2, 1, 3 }, ChannelRules.OrderSources(sources, new long[] { 2, 3 }).Select(c => c.Id));
        Assert.Equal(new long[] { 1, 2, 3 }, ChannelRules.OrderSources(sources, Array.Empty<long>()).Select(c => c.Id));
    }

    [Fact]
    public void Merges_quality_variants_into_the_best_one()
    {
        var chs = new[]
        {
            new Channel { Id = 1, CategoryId = 5, Name = "Sky News SD" },
            new Channel { Id = 2, CategoryId = 5, Name = "Sky News 4K" },
            new Channel { Id = 3, CategoryId = 5, Name = "Sky News HD" },
            new Channel { Id = 4, CategoryId = 6, Name = "Sky News HD" },
            new Channel { Id = 5, CategoryId = 5, Name = "Other" },
        };
        var within = ChannelRules.FindMerges(chs, across: false);
        Assert.Equal(new[] { (1L, 2L), (3L, 2L) }, within.OrderBy(m => m.Member).ToArray());
        var across = ChannelRules.FindMerges(chs, across: true);
        Assert.Equal(3, across.Count);
        Assert.All(across, m => Assert.Equal(2, m.Head));
    }

    [Fact]
    public void Sorts_by_az_manual_and_number()
    {
        var chs = new[]
        {
            new Channel { Id = 1, Name = "B", Number = 2, SortOrder = 0 },
            new Channel { Id = 2, Name = "a", Number = 3, SortOrder = null },
            new Channel { Id = 3, Name = "C", Number = 1, SortOrder = 1 },
        };
        Assert.Equal(new long[] { 2, 1, 3 }, ChannelRules.Sort(chs, SortBy.Az).Select(c => c.Id));
        Assert.Equal(new long[] { 3, 1, 2 }, ChannelRules.Sort(chs, SortBy.Playlist).Select(c => c.Id));
        Assert.Equal(new long[] { 1, 3, 2 }, ChannelRules.Sort(chs, SortBy.Manual).Select(c => c.Id));
    }

    [Fact]
    public void Strips_each_entry_of_a_comma_separated_list_whatever_its_case()
    {
        Assert.Equal("Sky Sports", ChannelRules.StripNames("UK: Sky Sports SD", "uk:, SD"));
        Assert.Equal("Sky Sports", ChannelRules.StripNames("UK: Sky Sports |HD|", "UK:\n|HD|"));
    }

    [Theory]
    [InlineData("UK: BBC ONE EAST W ◉", "BBC ONE EAST W")]
    [InlineData("UK: ITV 1 +1 ◉", "ITV 1 +1")]                  // "+" means something
    [InlineData("UK| GENERAL ᴴᴰ/ᴿᴬᵂ", "GENERAL")]              // the pattern still matches: "|" is not removed first
    [InlineData("UK| SPORT ⁶⁰ᶠᵖˢ ⁽ᴮᴷ⁾", "SPORT")]
    [InlineData("VIP: TNT SPORT 3 SD ʰᵉᵛᶜ", "VIP: TNT SPORT 3 SD")]
    [InlineData("#### GENERAL HD/4K ####", "GENERAL HD/4K")]
    [InlineData("ASIA| UK", "ASIA UK")]
    [InlineData("UK: Café ⚽ Live", "Café Live")]                // accents stay
    [InlineData("VIP: TNT SPORTS 1 ᴿᴬᵂ ⁵⁰ FPS", "VIP: TNT SPORTS 1")]   // the unit goes with its raised number
    public void Takes_prefixes_and_decoration_out_of_names(string raw, string clean) =>
        Assert.Equal(clean, ChannelRules.StripNames(raw, "UK:,UK|", removeSymbols: true));

    [Fact]
    public void Categories_that_would_end_up_with_the_same_name_keep_their_raised_tags_as_plain_text()
    {
        var names = ChannelRules.CleanCategoryNames(new[] { "UK| GENERAL ᴴᴰ/ᴿᴬᵂ", "UK| GENERAL ʰᵉᵛᶜ", "UK| KIDS ᴴᴰ" }, "UK|", removeSymbols: true);
        Assert.Equal(new[] { "GENERAL HD/RAW", "GENERAL HEVC", "KIDS" }, names);
    }

    [Fact]
    public void A_word_to_remove_does_not_cut_into_the_middle_of_another_word()
    {
        Assert.Equal("Citizen - Kane", ChannelRules.StripNames("Citizen - Kane", "EN -"));
        Assert.Equal("Only Fools and Horses", ChannelRules.StripNames("EN - Only Fools and Horses", "EN -"));
        Assert.Equal("Vipers", ChannelRules.StripNames("Vipers", "VIP"));
        Assert.Equal("Sky Sports", ChannelRules.StripNames("UK:Sky Sports", "UK:"));
    }

    [Fact]
    public void Strips_names_and_survives_bad_regex()
    {
        Assert.Equal("BBC One", ChannelRules.StripNames("UK| BBC One", "UK|"));
        Assert.Equal("BBC One", ChannelRules.ApplyRules("BBC One", new[] { new NameRule(NameRuleType.Regex, "([", "") }));
        Assert.Equal("X", ChannelRules.ApplyRules("X [HD]", new[] { new NameRule(NameRuleType.Regex, @"\s*\[.*?\]", "") }));
    }

    [Fact]
    public void Detects_header_channels()
    {
        Assert.True(ChannelRules.IsHeaderChannel("#### SPORT ####"));
        Assert.False(ChannelRules.IsHeaderChannel("BBC One"));
    }
}

public class SecurityTests
{
    [Fact]
    public void Pin_hashes_verify_and_never_contain_the_pin()
    {
        var h = Pin.Hash("1234");
        Assert.DoesNotContain("1234", h);
        Assert.True(Pin.Verify("1234", h));
        Assert.False(Pin.Verify("1235", h));
        Assert.NotEqual(h, Pin.Hash("1234")); // salted
        Assert.False(Pin.Verify("1234", "garbage"));
    }

    [Fact]
    public void Url_login_is_stripped_and_restored()
    {
        var stripped = UrlLogin.Strip("http://h.example/get.php?username=bob&password=s3cret&type=m3u");
        Assert.DoesNotContain("bob", stripped);
        Assert.DoesNotContain("s3cret", stripped);
        Assert.True(UrlLogin.HasTokens(stripped));
        var back = UrlLogin.Fill(stripped, "bob", "s3cret");
        Assert.Contains("username=bob", back);
        Assert.Contains("password=s3cret", back);
        Assert.Equal("http://h.example/x.m3u", UrlLogin.Strip("http://h.example/x.m3u"));
    }
}

public class BackupTests
{
    [Fact]
    public void Backup_never_contains_logins_or_pin_hashes()
    {
        var settings = new AppSettings { PinHash = Pin.Hash("9999"), WordHash = Pin.Hash("secretword"), ParentalOn = true, LastLiveChannelId = 77 };
        var b = new BackupFile { Settings = settings };
        b.Playlists.Add(new BPlaylist { Name = "P", Type = "M3u", Url = UrlLogin.Strip("http://h/get.php?username=bob&password=pw123") });
        var json = BackupFile.Encode(b);
        Assert.DoesNotContain("bob", json);
        Assert.DoesNotContain("pw123", json);
        Assert.DoesNotContain("v1:", json); // no PBKDF2 hash strings
        var back = BackupFile.Decode(json);
        Assert.Null(back.Settings.PinHash);
        Assert.Null(back.Settings.LastLiveChannelId);
        Assert.Single(back.Playlists);
        Assert.True(back.Playlists[0].NeedsLogin);
    }

    [Fact]
    public void Decode_rejects_newer_versions_and_garbage()
    {
        Assert.Throws<BackupException>(() => BackupFile.Decode("not json"));
        Assert.Throws<BackupException>(() => BackupFile.Decode("{\"playlists\":[]}"));
        var ex = Assert.Throws<BackupException>(() => BackupFile.Decode("{\"version\":99}"));
        Assert.Contains("newer", ex.Message);
    }

    [Fact]
    public void Unknown_keys_are_ignored_so_older_and_newer_files_still_load()
    {
        var b = BackupFile.Decode("{\"version\":1,\"playlists\":[],\"settings\":{\"theme\":\"Teletext\",\"somethingNew\":5}}");
        Assert.Equal(ThemeId.Teletext, b.Settings.Theme);
    }
}

public class SettingsTests
{
    [Theory]
    [InlineData(100, 1.0)]
    [InlineData(115, 1.15)]
    [InlineData(50, 0.5)]    // small, for a big monitor
    [InlineData(10, 0.5)]    // a hand-edited settings file cannot make the screens unusable
    [InlineData(900, 1.15)]   // bigger than this pushes the top menu off the screen
    [InlineData(0, 0.5)]
    public void Interface_scale_is_kept_to_a_usable_range(int percent, double expected) =>
        Assert.Equal(expected, new AppSettings { InterfaceSizePercent = percent }.InterfaceScale, 3);

    [Fact]
    public void Store_roundtrips_clamps_and_survives_a_corrupt_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tellie-test-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var s = new SettingsStore(path);
            s.Update(x => { x.Theme = ThemeId.Xcube360; x.EpgDaysToKeep = 99; x.AudioDelayMs = -5000; });
            Assert.Equal(14, s.Current.EpgDaysToKeep);
            Assert.Equal(-1000, s.Current.AudioDelayMs);
            Assert.Equal(ThemeId.Xcube360, new SettingsStore(path).Current.Theme);
            File.WriteAllText(path, "{ broken");
            Assert.Equal(ThemeId.Purple, new SettingsStore(path).Current.Theme);
            Assert.True(File.Exists(path + ".bad"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}

public class RecordingPlannerTests
{
    private static readonly Channel Ch = new() { Id = 1, ProviderId = 2, Name = "BBC/One: HD" };

    [Fact]
    public void Pads_a_programme_and_makes_a_safe_file_name()
    {
        var p = new Programme { Start = 1_000_000_000_000, Stop = 1_000_003_600_000, Title = "News: at 6?" };
        var r = RecordingPlanner.ForProgramme(Ch, p, 2, 5);
        Assert.Equal(p.Start - 120_000, r.ScheduledStart);
        Assert.Equal(p.Stop + 300_000, r.ScheduledEnd);
        var name = RecordingPlanner.FileName(r);
        Assert.EndsWith(".ts", name);
        Assert.Equal(-1, name.IndexOfAny(Path.GetInvalidFileNameChars()));
    }

    [Fact]
    public void Reconcile_marks_missed_interrupted_and_resumes_in_window()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(10_000_000);
        var past = new Rec { Id = 1, Status = RecStatus.Scheduled, ScheduledStart = 1_000_000, ScheduledEnd = 2_000_000 };
        var running = new Rec { Id = 2, Status = RecStatus.Recording, ScheduledStart = 9_000_000, ScheduledEnd = 11_000_000 };
        var inWindow = new Rec { Id = 3, Status = RecStatus.Scheduled, ScheduledStart = 9_500_000, ScheduledEnd = 12_000_000 };
        var future = new Rec { Id = 4, Status = RecStatus.Scheduled, ScheduledStart = 20_000_000, ScheduledEnd = 21_000_000 };
        var (changed, startNow) = RecordingPlanner.Reconcile(new[] { past, running, inWindow, future }, now);
        Assert.Equal(RecStatus.Missed, past.Status);
        Assert.Equal(RecStatus.Stopped, running.Status);
        Assert.Equal(new long[] { 1, 2 }, changed.Select(c => c.Id).OrderBy(i => i));
        Assert.Equal(new long[] { 3 }, startNow.Select(c => c.Id));
        Assert.Equal(RecStatus.Scheduled, future.Status);
    }

    [Fact]
    public void Connection_limit_check() { Assert.True(RecordingPlanner.ExceedsConnections(1, 1)); Assert.False(RecordingPlanner.ExceedsConnections(2, 1)); Assert.False(RecordingPlanner.ExceedsConnections(null, 5)); }
}

public class EspnTests
{
    private const string Scoreboard = """
        {"events":[
          {"id":"1","date":"2025-02-01T15:00Z","status":{"type":{"state":"in","shortDetail":"65'"}},
           "competitions":[{"venue":{"fullName":"Anfield"},"competitors":[
              {"homeAway":"home","score":"2","team":{"id":"9","displayName":"Liverpool","abbreviation":"LIV","logo":"http://l/liv.png"},"winner":false},
              {"homeAway":"away","score":"1","team":{"id":"8","displayName":"Everton","abbreviation":"EVE"}}],
            "broadcasts":[{"names":["Sky Sports Main Event"]}],
            "geoBroadcasts":[{"media":{"shortName":"TNT Sports 1"}}]}]},
          {"id":"2","date":"2025-02-01T12:30Z","status":{"type":{"state":"pre","shortDetail":"12:30"}},
           "competitions":[{"competitors":[{"homeAway":"home","team":{"displayName":"A"}},{"homeAway":"away","team":{"displayName":"B"}}]}]},
          {"id":"3","competitions":[]}
        ]}
        """;

    [Fact]
    public void Parses_games_live_first_with_broadcasts()
    {
        var games = EspnClient.ParseScoreboard(Scoreboard, new League("soccer/eng.1", "Premier League", "Football"));
        Assert.Equal(2, games.Count);
        Assert.Equal("1", games[0].Id); // live first
        Assert.True(games[0].IsLive);
        Assert.Equal("Liverpool", games[0].Home.Name);
        Assert.Equal("2", games[0].Home.Score);
        Assert.Equal("Anfield", games[0].Venue);
        Assert.Contains("Sky Sports Main Event", games[0].Broadcasts);
        Assert.Contains("TNT Sports 1", games[0].Broadcasts);
        Assert.Equal(GameState.Pre, games[1].State);
    }

    private static Game Fixture(string home, string away) => new("1", "soccer/eng.2", "Championship", DateTimeOffset.UtcNow, GameState.Pre, "", new Competitor("1", home, "", null, null, false),
        new Competitor("2", away, "", null, null, false), Array.Empty<string>(), null);

    [Fact]
    public void A_game_offers_each_channel_once_sharpest_first_and_at_most_five()
    {
        Channel C(long id, string name) => new() { Id = id, Name = name };
        var listed = new[]
        {
            C(1, "CHAMP: WEST BROMWICH ALBION"), C(2, "SKY SPORTS MAIN EVENT SD"), C(3, "SKY SPORTS MAIN EVENT"), C(4, "SKY SPORTS MAIN EVENT"),
            C(5, "SKY SPORTS FOOTBALL"), C(6, "SKY SPORTS FOOTBALL SD"), C(7, "SKY SPORTS ARENA 4K"), C(8, "SKY SPORTS ACTION"), C(9, "SKY SPORTS F1"), C(10, "TNT SPORTS 1 SD"),
        };
        var best = SportsChannelMatcher.BestFew(listed);
        Assert.Equal(5, best.Count);
        Assert.Equal(7, best[0].Id);                                              // 4K first
        Assert.Equal(new long[] { 1, 3, 5, 8 }, best.Skip(1).Select(c => c.Id)); // then HD in the order given; the SD copy and the repeat are gone
        Assert.Equal(2, SportsChannelMatcher.BestFew(listed.Take(4), 2).Count);
    }

    [Fact]
    public void Programme_description_can_name_the_teams_when_the_title_does_not()
    {
        // Sky's entry is only "Live EFL": the teams are in the description, and the guide says "West Brom".
        var game = Fixture("West Bromwich Albion", "Sheffield United");
        Assert.True(SportsChannelMatcher.ProgrammeMatches(game, "Live EFL", "West Brom play host to Sheffield United at the Hawthorns in the Sky Bet Championship."));
        Assert.False(SportsChannelMatcher.ProgrammeMatches(game, "Live EFL"));
        // One team alone is not enough, and the other Sheffield club is a different game.
        Assert.False(SportsChannelMatcher.ProgrammeMatches(game, "Live EFL", "Sheffield United v Leeds."));
        Assert.False(SportsChannelMatcher.ProgrammeMatches(game, "Live EFL", "West Brom play host to Sheffield Wednesday."));
        Assert.Equal(new[] { "brom", "shef" }, SportsChannelMatcher.SearchKeys(game).OrderBy(k => k));
    }

    [Fact]
    public void Finds_channels_by_broadcaster_and_by_programme_title()
    {
        var game = EspnClient.ParseScoreboard(Scoreboard, new League("x", "x", "x"))[0];
        var chs = new[] { new Channel { Id = 1, Name = "UK: Sky Sports Main Event HD" }, new Channel { Id = 2, Name = "BBC One" }, new Channel { Id = 3, Name = "TNT Sports 1 UHD" } };
        Assert.Equal(new long[] { 1, 3 }, SportsChannelMatcher.ByBroadcast(game, chs).Select(c => c.Id).OrderBy(i => i));
        Assert.True(SportsChannelMatcher.ProgrammeMatches(game, "Premier League: Liverpool v Everton"));
        Assert.False(SportsChannelMatcher.ProgrammeMatches(game, "Liverpool v Arsenal"));
    }

    [Fact]
    public void Parses_standings_and_ergast_and_tolerates_junk()
    {
        const string st = """{"children":[{"standings":{"entries":[{"team":{"displayName":"Arsenal"},"stats":[{"name":"rank","displayValue":"1"},{"name":"gamesPlayed","displayValue":"10"},{"name":"wins","displayValue":"8"},{"name":"ties","displayValue":"1"},{"name":"losses","displayValue":"1"},{"name":"points","displayValue":"25"}]}]}}]}""";
        var rows = EspnClient.ParseStandings(st);
        Assert.Single(rows);
        Assert.Equal(("Arsenal", 10, 8, 1, 1, "25"), (rows[0].Team, rows[0].Played, rows[0].Won, rows[0].Drawn, rows[0].Lost, rows[0].Points));
        const string f1 = """{"MRData":{"StandingsTable":{"StandingsLists":[{"DriverStandings":[{"position":"1","points":"200","wins":"5","Driver":{"givenName":"Max","familyName":"V"},"Constructors":[{"name":"RB"}]}]}]}}}""";
        Assert.Equal("Max V (RB)", EspnClient.ParseErgastDrivers(f1)[0].Team);
        Assert.Empty(EspnClient.ParseScoreboard("<html>", new League("x", "x", "x")));
        Assert.Empty(EspnClient.ParseStandings("{}"));
    }
}

public class XtreamClientTests
{
    private sealed class Fake : HttpMessageHandler
    {
        public List<string> Urls { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Urls.Add(req.RequestUri!.ToString());
            var q = req.RequestUri.Query;
            string body = q.Contains("action=get_live_categories") ? """[{"category_id":"1","category_name":"UK"},{"category_id":2,"category_name":"US"}]"""
                : q.Contains("action=get_live_streams") ? """[{"num":"1","name":"BBC One","stream_id":101,"stream_icon":"http://i/b.png","epg_channel_id":"bbc1.uk","category_id":"1","tv_archive":1,"tv_archive_duration":"3"},{"num":2,"name":"X","stream_id":"102","epg_channel_id":"","category_id":"2","tv_archive":0}]"""
                : q.Contains("action=get_vod_streams") ? """[{"stream_id":7,"name":"Film","stream_icon":"p.jpg","rating":"7.5","added":"1700000000","category_id":"3","container_extension":"mkv","year":"1999"}]"""
                : q.Contains("action=get_series_info") ? """{"info":{"plot":"P","backdrop_path":["b.jpg"]},"episodes":{"2":[{"id":"22","episode_num":1,"title":"S2E1","season":2,"container_extension":"mp4","info":{"duration_secs":1500}}],"1":[{"id":"12","episode_num":"2","title":"S1E2","season":"1"},{"id":"11","episode_num":"1","title":"S1E1","season":"1"}]}}"""
                : q.Contains("action=get_vod_info") ? """{"info":{"plot":"Plot","genre":"Drama","backdrop_path":["bd.jpg"],"duration_secs":"5400"}}"""
                : q.Contains("password=bad") ? """{"user_info":{"auth":0}}"""
                : """{"user_info":{"auth":1,"status":"Active","max_connections":"2","active_cons":"1","exp_date":"1900000000","is_trial":"0"},"server_info":{}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static (XtreamClient, Fake) Make(string pass = "pw")
    {
        var f = new Fake();
        return (new XtreamClient(new HttpClient(f), "http://host.example:8080/player_api.php?x=1", "bob", pass), f);
    }

    [Fact]
    public async Task Authenticates_and_reads_connection_limits()
    {
        var (c, f) = Make();
        var a = await c.AuthenticateAsync();
        Assert.True(a.Active);
        Assert.Equal((2, 1), (a.MaxConnections, a.ActiveConnections));
        Assert.NotNull(a.Expires);
        Assert.StartsWith("http://host.example:8080/player_api.php?username=bob&password=pw", f.Urls[0]);
        await Assert.ThrowsAsync<XtreamAuthException>(() => Make("bad").Item1.AuthenticateAsync());
    }

    [Fact]
    public async Task Reads_categories_and_live_channels_tolerating_string_numbers()
    {
        var (c, _) = Make();
        var cats = await c.GetCategoriesAsync(Kind.Live);
        Assert.Equal(new[] { "UK", "US" }, cats.Select(x => x.Name));
        var chs = await c.GetLiveStreamsAsync();
        Assert.Equal(2, chs.Count);
        Assert.Equal(3, chs[0].ArchiveDays);
        Assert.Null(chs[1].ArchiveDays);
        Assert.Null(chs[1].TvgId); // empty epg id
        Assert.Equal($"http://host.example:8080/live/{UrlTokens.User}/{UrlTokens.Pass}/101.ts", chs[0].StreamUrl);
        Assert.DoesNotContain("bob", chs[0].StreamUrl); // no login stored in the URL
        Assert.Equal("http://host.example:8080/live/bob/pw/101.ts", UrlTokens.Resolve(chs[0].StreamUrl, "bob", "pw"));
    }

    [Fact]
    public async Task Reads_movies_series_and_sorted_episodes()
    {
        var (c, _) = Make();
        var m = (await c.GetVodStreamsAsync()).Single();
        Assert.Equal((1999, 7.5, 1_700_000_000_000L), (m.Year, m.Rating, m.AddedAt));
        Assert.EndsWith("/7.mkv", m.StreamUrl);
        await c.GetVodInfoAsync(m);
        Assert.Equal(("Plot", "Drama", "bd.jpg", 5400), (m.Plot, m.Genre, m.Backdrop, m.DurationSecs));
        var (_, eps) = await c.GetSeriesInfoAsync(new Series { RemoteId = "5" });
        Assert.Equal(new[] { "S1E1", "S1E2", "S2E1" }, eps.Select(e => e.Title));
        Assert.Equal(1500, eps[2].DurationSecs);
    }

    [Fact]
    public void Builds_catch_up_and_xmltv_urls()
    {
        var (c, _) = Make();
        Assert.Equal("http://host.example:8080/xmltv.php?username=bob&password=pw", c.XmltvUrl);
        var u = XtreamClient.CatchUpUrl("http://host.example:8080/", "bob", "pw", "101", DateTimeOffset.Parse("2025-01-01T18:30:00Z"), 60);
        Assert.Equal("http://host.example:8080/timeshift/bob/pw/60/2025-01-01:18-30/101.ts", u);
    }
}


public class CatchUpTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2025-03-01T20:00:00Z");
    private static readonly DateTimeOffset Stop = Start.AddMinutes(45);
    private static readonly DateTimeOffset Now = Start.AddHours(3);

    [Fact]
    public void Xtream_url_keeps_login_tokens_and_rounds_minutes_up()
    {
        var p = new Tellie.Core.Models.Provider { Type = Tellie.Core.Models.ProviderType.Xtream, Url = "http://h.example:8080/" };
        var ch = new Tellie.Core.Models.Channel { RemoteId = "42", ArchiveDays = 3 };
        var url = Tellie.Core.Xtream.CatchUp.Build(p, ch, Start, Stop.AddSeconds(10), Now)!;
        Assert.Equal("http://h.example:8080/timeshift/~iptvu~/~iptvp~/46/2025-03-01:20-00/42.ts", url);
        Assert.DoesNotContain("secret", url);
    }

    [Fact]
    public void Not_available_without_an_archive()
    {
        var p = new Tellie.Core.Models.Provider { Type = Tellie.Core.Models.ProviderType.Xtream, Url = "http://h" };
        Assert.Null(Tellie.Core.Xtream.CatchUp.Build(p, new Tellie.Core.Models.Channel { RemoteId = "1" }, Start, Stop, Now));
    }

    [Theory]
    [InlineData("append|?utc=${start}&lutc=${now}", "http://s/1.ts?utc=1740859200&lutc=1740870000")]
    [InlineData("default|http://c/x?s={utc}&d={duration}", "http://c/x?s=1740859200&d=2700")]
    [InlineData("shift|", "http://s/1.ts?utc=1740859200&lutc=1740870000")]
    [InlineData("default|/arch/{Y}{m}{d}-{H}{M}.m3u8", "http://s/1.ts/arch/20250301-2000.m3u8")]
    public void M3u_templates_are_filled(string source, string expected)
    {
        var p = new Tellie.Core.Models.Provider { Type = Tellie.Core.Models.ProviderType.M3u };
        var ch = new Tellie.Core.Models.Channel { StreamUrl = "http://s/1.ts", CatchupSource = source };
        Assert.Equal(expected, Tellie.Core.Xtream.CatchUp.Build(p, ch, Start, Stop, Now));
    }

    [Fact]
    public void Provider_offset_shifts_the_start()
    {
        var p = new Tellie.Core.Models.Provider { Type = Tellie.Core.Models.ProviderType.Xtream, Url = "http://h", CatchUpOffsetMinutes = 60 };
        var ch = new Tellie.Core.Models.Channel { RemoteId = "1", ArchiveDays = 1 };
        Assert.Contains("2025-03-01:21-00", Tellie.Core.Xtream.CatchUp.Build(p, ch, Start, Stop, Now));
    }
}

public class ShortenedGuideNameTests
{
    private static EpgChannel Guide(long source, string id, string name) => new() { SourceId = source, XmltvId = id, DisplayName = name, NormalisedName = NameNormaliser.Normalise(name) };

    [Fact]
    public void A_shortened_guide_name_is_found_when_only_one_fits()
    {
        var channels = new[] { new Channel { Id = 1, Name = "Sky Sports Action HD" }, new Channel { Id = 2, Name = "Sky Sports 1" }, new Channel { Id = 3, Name = "Sky Cinema Comedy" } };
        var guide = new[] { Guide(1, "act", "SkySp Action"), Guide(1, "ten", "SkySp 10"), Guide(1, "c1", "SkyCi Comedy"), Guide(1, "c2", "SkyCi Comet") };
        var links = EpgMatcher.Match(channels, new long[] { 1 }, guide);
        Assert.Equal("act", Assert.Single(links, l => l.ChannelId == 1).XmltvId);
        Assert.DoesNotContain(links, l => l.ChannelId == 2);   // 1 is not the start of 10 as a number
        Assert.Equal("c1", Assert.Single(links, l => l.ChannelId == 3).XmltvId);
    }
}

public class HomeRowTests
{
    [Fact]
    public void Rows_keep_the_saved_order_and_gain_new_ones_at_the_end()
    {
        var order = Tellie.Core.HomeRows.Order(new[] { "recent", "gone", "continue" });
        Assert.Equal(new[] { "recent", "continue", "sport", "favourites", "soon", "tonight" }, order);
        Assert.Equal(new[] { "continue", "recent", "sport" }, Tellie.Core.HomeRows.Move(order, "continue", 1).Take(3));
    }

    [Fact]
    public void Starting_soon_takes_each_channels_first_programme_of_some_length()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        Programme P(int inMinutes, int length, string title) => new()
            { Start = now.AddMinutes(inMinutes).ToUnixTimeMilliseconds(), Stop = now.AddMinutes(inMinutes + length).ToUnixTimeMilliseconds(), Title = title };
        var guide = new Dictionary<long, List<Programme>> { [1] = new() { P(5, 5, "Trailer"), P(30, 60, "Film") }, [2] = new() { P(10, 30, "News") }, [3] = new() { P(90, 30, "Late") } };
        var channels = new[] { new Channel { Id = 1 }, new Channel { Id = 2 }, new Channel { Id = 3 } };
        var soon = Tellie.Core.HomeRows.StartingIn(guide, channels, now, now.AddHours(1));
        Assert.Equal(new[] { "News", "Film" }, soon.Select(x => x.Programme.Title));
    }
}

public class PictureWatchTests
{
    [Fact]
    public void Only_a_picture_that_stops_is_reported()
    {
        var watch = new Tellie.Core.PictureWatch(TimeSpan.FromSeconds(10));
        static TimeSpan At(int s) => TimeSpan.FromSeconds(s);
        Assert.False(watch.Stopped(0, true, At(0)));
        Assert.False(watch.Stopped(50, true, At(2)));
        Assert.False(watch.Stopped(50, true, At(11)));
        Assert.True(watch.Stopped(50, true, At(12)));
        Assert.False(watch.Stopped(50, true, At(14)));   // counts afresh
        Assert.False(watch.Stopped(50, false, At(40)));  // radio
    }
}
