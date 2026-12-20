using Tellie.Core.Models;
using Tellie.Core.Recording;

namespace Tellie.Tests;

public sealed class RecordingRulesTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static long At(int hour, int minute = 0, int day = 21) => new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private static Programme Prog(string title, long start, long channel = 1, string? desc = null) => new() { Title = title, Desc = desc, Start = start, Stop = start + 3_600_000, ChannelId = channel };
    private static RecordingRule Series(string title, long? channel = 1, int? minute = null) => new(1, RuleKind.Series, title, channel, minute);
    private static RecordingRule Keyword(string text, int? minute = null) => new(2, RuleKind.Keyword, text, null, minute);

    [Fact] public void Series_rule_matches_the_same_title_ignoring_case_and_accents() => Assert.True(RecordingRules.Matches(Series("Café Noir"), Prog("  CAFE noir ", At(20)), Utc));
    [Fact] public void Series_rule_does_not_match_another_channel() => Assert.False(RecordingRules.Matches(Series("News"), Prog("News", At(20), channel: 2), Utc));
    [Fact] public void Series_rule_needs_the_whole_title() => Assert.False(RecordingRules.Matches(Series("News"), Prog("News at Ten", At(20)), Utc));
    [Fact] public void Keyword_matches_the_description() => Assert.True(RecordingRules.Matches(Keyword("snooker"), Prog("Sport Tonight", At(20), desc: "Live Snooker from Sheffield"), Utc));
    [Fact] public void Keyword_matches_on_any_channel() => Assert.True(RecordingRules.Matches(Keyword("snooker"), Prog("Snooker", At(20), channel: 99), Utc));
    [Fact] public void Start_time_must_match_when_set() { var r = Series("News", 1, 20 * 60); Assert.True(RecordingRules.Matches(r, Prog("News", At(20)), Utc)); Assert.False(RecordingRules.Matches(r, Prog("News", At(21)), Utc)); }
    [Fact] public void A_disabled_rule_matches_nothing() => Assert.False(RecordingRules.Matches(Series("News") with { Enabled = false }, Prog("News", At(20)), Utc));

    [Fact]
    public void PlanNew_skips_already_scheduled()
    {
        var p = Prog("News", At(20));
        Assert.Empty(RecordingRules.PlanNew(new[] { Series("News") }, new[] { p }, new HashSet<(long, long)> { (1, p.Start) }, Now, Utc));
    }

    [Fact] public void PlanNew_skips_programmes_that_have_started() => Assert.Empty(RecordingRules.PlanNew(new[] { Series("News") }, new[] { Prog("News", Now.AddMinutes(-5).ToUnixTimeMilliseconds()) }, new HashSet<(long, long)>(), Now, Utc));

    [Fact]
    public void PlanNew_records_a_programme_on_two_channels_once()
    {
        var a = Prog("Snooker", At(20), channel: 1); var b = Prog("Snooker", At(20), channel: 2);
        var plan = RecordingRules.PlanNew(new[] { Keyword("snooker") }, new[] { a, b }, new HashSet<(long, long)>(), Now, Utc);
        Assert.Single(plan); Assert.Equal(1, plan[0].ChannelId);
    }

    [Fact]
    public void PlanNew_two_rules_matching_one_programme_record_it_once()
    {
        var p = Prog("Snooker", At(20));
        Assert.Single(RecordingRules.PlanNew(new[] { Series("Snooker"), Keyword("snooker") }, new[] { p }, new HashSet<(long, long)>(), Now, Utc));
    }
}

public sealed class RecordingRulesAcrossRunsTests
{
    [Fact]
    public void PlanNew_skips_a_showing_already_held_from_another_channel()
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var start = new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var onTwo = new Programme { Title = "Snooker", Start = start, Stop = start + 1, ChannelId = 2 };
        var rule = new RecordingRule(1, RuleKind.Keyword, "snooker");
        var held = new[] { ("Snooker", start) }; // recorded on channel 1 by an earlier run
        Assert.Empty(RecordingRules.PlanNew(new[] { rule }, new[] { onTwo }, new HashSet<(long, long)>(), now, TimeZoneInfo.Utc, held));
    }
}
