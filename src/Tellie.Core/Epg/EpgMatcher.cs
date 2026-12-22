using System.Text.RegularExpressions;
using Tellie.Core.Models;

namespace Tellie.Core.Epg;

public sealed record EpgLink(long ChannelId, long SourceId, string XmltvId, bool Manual);

/// <summary>
/// Links channels to guide channels. Per channel, in order of source priority:
/// 1. the channel's EPG id / tvg-id equals an XMLTV channel id (case-insensitive),
/// 2. the normalised channel name equals a normalised XMLTV display name,
/// 3. the same after expanding the short forms guides use (see <see cref="GuideNames"/>),
/// 4. the same number of words, each the start of its counterpart, when only one name fits.
/// Channels still without a guide may borrow the link of a sibling with the same normalised name (HD/SD copies).
/// A Pluto TV stream also offers the channel id in its address. Among equally good names, an entry that lists programmes wins.
/// </summary>
public static partial class EpgMatcher
{
    [GeneratedRegex(@"jmp2\.uk/plu-([0-9a-f]{24})\b", RegexOptions.IgnoreCase)] private static partial Regex PlutoAddress();

    /// <summary>The Pluto TV channel id in a stream address, or null for a stream from elsewhere.</summary>
    public static string? PlutoId(string? streamUrl) => PlutoAddress().Match(streamUrl ?? "") is { Success: true } m ? m.Groups[1].Value : null;

    /// <param name="sourcesByPriority">Source ids, best first.</param>
    /// <param name="epgChannels">All guide channels of the enabled sources.</param>
    /// <param name="manual">Links picked or removed by hand; never overwritten.</param>
    public static List<EpgLink> Match(
        IReadOnlyList<Channel> channels,
        IReadOnlyList<long> sourcesByPriority,
        IReadOnlyList<EpgChannel> epgChannels,
        IReadOnlyDictionary<long, EpgLink>? manual = null,
        bool borrowSiblings = true)
    {
        var rank = sourcesByPriority.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        var usable = epgChannels.Where(e => rank.ContainsKey(e.SourceId)).ToList();

        var byId = new Dictionary<string, List<EpgChannel>>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, List<EpgChannel>>();
        var byLooseName = new Dictionary<string, List<EpgChannel>>();
        foreach (var e in usable)
        {
            (byId.TryGetValue(e.XmltvId, out var l1) ? l1 : byId[e.XmltvId] = new()).Add(e);
            if (e.NormalisedName.Length > 0)
                (byName.TryGetValue(e.NormalisedName, out var l2) ? l2 : byName[e.NormalisedName] = new()).Add(e);
        }

        foreach (var e in usable)
        {
            var key = GuideNames.Key(e.DisplayName);
            if (key.Length > 0) (byLooseName.TryGetValue(key, out var l3) ? l3 : byLooseName[key] = new()).Add(e);
        }

        // Built only if some channel matches nothing else.
        var byFirstWord = new Lazy<ILookup<(string, int), (string[] Words, EpgChannel Channel)>>(() => usable
            .Select(e => (Words: GuideNames.Words(e.DisplayName), Channel: e)).Where(x => x.Words != null)
            .ToLookup(x => (x.Words![0], x.Words.Length), x => (x.Words!, x.Channel)));

        var links = new Dictionary<long, EpgLink>();
        foreach (var ch in channels)
        {
            if (manual != null && manual.TryGetValue(ch.Id, out var m)) { links[ch.Id] = m; continue; }
            var pluto = PlutoId(ch.StreamUrl);
            // Pluto's schedule for a show is wrong for anyone else's channel of the same name.
            EpgChannel? Best(List<EpgChannel>? l) => l?.Where(e => pluto != null || !e.PlutoOnly).OrderBy(e => e.NoProgrammes).ThenBy(e => rank[e.SourceId]).FirstOrDefault();

            EpgChannel? hit = null;
            foreach (var id in new[] { ch.EpgChannelId, pluto, ch.TvgId })
                if (!string.IsNullOrEmpty(id) && (hit = Best(byId.GetValueOrDefault(id!))) != null) break;
            hit ??= Best(byName.GetValueOrDefault(NameNormaliser.Normalise(ch.Name)));
            foreach (var key in GuideNames.Candidates(ch.Name))
                if ((hit ??= Best(byLooseName.GetValueOrDefault(key))) != null) break;
            // An id can name an entry that lists nothing (a provider's guide that knows the channel and sends no programmes). Another
            // guide with the same channel under its own spelling is then better; the empty entry stays if there is none.
            if (hit is { NoProgrammes: true })
            {
                var named = new[] { Best(byName.GetValueOrDefault(NameNormaliser.Normalise(ch.Name))) }
                    .Concat(GuideNames.Candidates(ch.Name).Select(k => Best(byLooseName.GetValueOrDefault(k))))
                    .FirstOrDefault(e => e is { NoProgrammes: false });
                if (named != null) hit = named;
            }
            // Last: shortened words, and only when every guide channel that fits is the same name.
            if (hit == null && GuideNames.Words(ch.Name) is { } words)
            {
                var fits = byFirstWord.Value[(words[0], words.Length)].Where(x => GuideNames.WordsFit(x.Words, words)).ToList();
                if (fits.Count > 0 && fits.Select(x => string.Join(' ', x.Words)).Distinct().Count() == 1) hit = Best(fits.Select(x => x.Channel).ToList());
            }
            if (hit != null) links[ch.Id] = new EpgLink(ch.Id, hit.SourceId, hit.XmltvId, false);
        }

        if (borrowSiblings)
        {
            var plutoSources = usable.Where(e => e.PlutoOnly).Select(e => e.SourceId).ToHashSet();
            var groups = channels.GroupBy(c => NameNormaliser.Normalise(c.Name)).Where(g => g.Key.Length > 0);
            foreach (var g in groups)
            {
                var donor = g.Select(c => links.GetValueOrDefault(c.Id)).FirstOrDefault(l => l is { Manual: false });
                if (donor == null) continue;
                foreach (var c in g)
                    if (!links.ContainsKey(c.Id) && (!plutoSources.Contains(donor.SourceId) || PlutoId(c.StreamUrl) != null) && (manual == null || !manual.ContainsKey(c.Id)))
                        links[c.Id] = new EpgLink(c.Id, donor.SourceId, donor.XmltvId, false);
            }
        }
        return links.Values.Where(l => l.XmltvId.Length > 0).ToList();
    }
}
