using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Epg;
using Tellie.Core.Models;
using Tellie.Core.Parsing;
using Tellie.Core.Recording;
using Tellie.Data.Services;
using Tellie.Playback;

namespace Tellie.Tests;

public class AgeRatingTests
{
    private static (ParentalService Parental, List<string> Asked) Make(Fixture f, string? entry = "1234", int limit = 12, bool setPin = true)
    {
        var parental = new ParentalService(f.Settings, f.Cat);
        if (setPin) parental.SetPin("1234");
        f.Settings.Update(s => s.AgeLimit = limit);
        var asked = new List<string>();
        parental.AskPin = reason => { asked.Add(reason); var e = entry; entry = e == "1234" ? e : null; return e; };
        return (parental, asked);
    }

    [Fact]
    public void Only_a_rating_over_the_limit_counts()
    {
        using var f = new Fixture();
        var (p, _) = Make(f);
        Assert.True(p.OverAge(15));
        Assert.False(p.OverAge(12));
        Assert.False(p.OverAge(null));
    }

    [Fact]
    public void A_limit_of_off_locks_nothing_rated()
    {
        using var f = new Fixture();
        var (p, _) = Make(f, limit: 0);
        Assert.False(p.OverAge(18));
    }

    [Fact]
    public void Nothing_is_asked_without_a_pin()
    {
        using var f = new Fixture();
        var (p, asked) = Make(f, setPin: false);
        Assert.True(p.AllowRated("a", 18, "\"Film\""));
        Assert.Empty(asked);
    }

    [Fact]
    public void The_pin_opens_that_one_programme_and_nothing_else()
    {
        using var f = new Fixture();
        var (p, asked) = Make(f);
        Assert.True(p.AllowRated("a", 18, "\"Film\""));
        Assert.True(p.AllowRated("a", 18, "\"Film\""));
        Assert.Single(asked);
        Assert.Contains("18", asked[0]);
        Assert.False(p.IsUnlocked); // locked channels and settings still ask
        Assert.True(p.AllowRated("b", 18, "\"Other\""));
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public void A_wrong_or_cancelled_pin_keeps_it_shut()
    {
        using var f = new Fixture();
        var (p, _) = Make(f, entry: "0000");
        Assert.False(p.AllowRated("a", 18, "\"Film\""));
    }

    [Fact]
    public void Lock_now_forgets_what_was_opened()
    {
        using var f = new Fixture();
        var (p, asked) = Make(f);
        p.AllowRated("a", 18, "\"Film\"");
        p.Lock();
        p.AllowRated("a", 18, "\"Film\"");
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public async Task Tuning_to_an_over_age_programme_is_refused_without_the_pin()
    {
        using var f = new Fixture();
        var pid = await f.AddProvider();
        await f.Cat.SaveCatalogueAsync(pid, Fixture.Data("BBC One"));
        var src = new EpgSource { ProviderId = pid, Url = "http://epg" };
        await f.Epg.SaveSourceAsync(src);
        var now = DateTimeOffset.UtcNow;
        string At(DateTimeOffset t) => t.UtcDateTime.ToString("yyyyMMddHHmmss") + " +0000";
        var xml = $"<tv><programme channel=\"id1\" start=\"{At(now.AddMinutes(-10))}\" stop=\"{At(now.AddMinutes(50))}\"><title>Late film</title><rating><value>18</value></rating></programme></tv>";
        await f.Epg.ImportAsync(src, new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml)), new XmltvParser.Options());
        var channel = (await f.Cat.GetAllChannelsAsync(pid)).Single();
        await f.Epg.ReplaceAutoLinksAsync(pid, new[] { new EpgLink(channel.Id, src.Id, "id1", false) });

        var (parental, asked) = Make(f, entry: null); // the prompt is cancelled
        var http = new HttpClient();
        var providers = new ProviderCache(f.Providers);
        var index = new ChannelIndex(f.Cat);
        var status = new StatusService();
        var links = new StreamLinks(http);
        var recordings = new RecordingService(f.Rec, f.Rules, f.Cat, f.Epg, providers, index, f.Settings, status, http, links, new ServerRecorder(f.Rec, f.Providers, f.Cat));
        using var play = new PlaybackService(new PlayerService(), providers, index, f.Cat, f.User, parental, recordings, f.Settings, status, links, f.Epg);

        Assert.True(await play.RatedNowAsync(channel));
        Assert.False(await play.PlayChannelAsync(channel)); // refused before anything is opened
        Assert.Null(play.Current);
        Assert.Contains("\"Late film\" is rated 18", Assert.Single(asked));
    }

    [Fact]
    public async Task A_recording_keeps_the_rating_of_what_was_recorded()
    {
        using var f = new Fixture();
        var id = await f.AddProvider();
        var ch = new Channel { Id = 1, ProviderId = id, Name = "One" };
        var programme = new Programme { Title = "Late film", Start = 1000, Stop = 2000, AgeRating = 18 };
        Assert.Equal(18, RecordingPlanner.ForProgramme(ch, programme, 0, 0).AgeRating);
        var made = RecordingPlanner.RecordNow(ch, programme, DateTimeOffset.UtcNow, 0);
        made.Id = await f.Rec.SaveAsync(made);
        Assert.Equal(18, (await f.Rec.GetAsync(made.Id))!.AgeRating);
    }
}
