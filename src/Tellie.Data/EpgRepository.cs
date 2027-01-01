using Dapper;
using Tellie.Core.Channels;
using Tellie.Core.Epg;
using Tellie.Core.Models;
using Tellie.Core.Parsing;

namespace Tellie.Data;

/// <summary>Guide sources, channels, programmes and channel links. Programmes carry an import generation so a refresh never shows half a guide.</summary>
public sealed class EpgRepository
{
    private readonly Database _db;
    public EpgRepository(Database db) => _db = db;

    // ---------- sources ----------

    public async Task<List<EpgSource>> GetSourcesAsync(long? providerId = null)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<EpgSource>("SELECT * FROM epg_source WHERE (@pid IS NULL OR providerId=@pid) ORDER BY priority, id", new { pid = providerId })).ToList();
    }

    public async Task<long> SaveSourceAsync(EpgSource s)
    {
        await using var c = await _db.OpenAsync();
        if (s.Id == 0)
            s.Id = await c.ExecuteScalarAsync<long>("""
                INSERT INTO epg_source(providerId,url,priority,offsetMinutes,name,origin,enabled) VALUES(@ProviderId,@Url,@Priority,@OffsetMinutes,@Name,@Origin,@Enabled);
                SELECT last_insert_rowid();
                """, s);
        else
            await c.ExecuteAsync("UPDATE epg_source SET url=@Url,priority=@Priority,offsetMinutes=@OffsetMinutes,name=@Name,origin=@Origin,enabled=@Enabled WHERE id=@Id", s);
        return s.Id;
    }

    public async Task DeleteSourceAsync(long id)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM programme WHERE sourceId=@id", new { id });
        await c.ExecuteAsync("DELETE FROM epg_source WHERE id=@id", new { id });
    }

    public async Task SetStatusAsync(long sourceId, string status)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("UPDATE epg_source SET lastStatus=@status WHERE id=@sourceId", new { sourceId, status });
    }

    // ---------- import ----------

    /// <summary>What an import stored; From and To are the times its programmes span (Unix ms, null when it held none).</summary>
    public sealed record ImportResult(int Channels, int Programmes, long? From, long? To);

    /// <summary>
    /// Streams an XMLTV document into the next generation in short transactions, then flips the source to it and drops
    /// the old one. A failure part-way removes the half-written generation and leaves the shown guide untouched.
    /// </summary>
    public Task<ImportResult> ImportAsync(EpgSource src, Stream xml, XmltvParser.Options options, IProgress<int>? progress = null, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            var newGen = src.Gen + 1;
            var opts = options with { OffsetMinutes = src.OffsetMinutes };
            using var c = _db.Open();
            var chBatch = new List<EpgChannel>();
            var prBatch = new List<Programme>(5000);
            int chTotal = 0, prTotal = 0;
            long? first = null, last = null;
            c.Execute("DELETE FROM programme WHERE sourceId=@id AND gen=@gen", new { id = src.Id, gen = newGen });

            void Flush()
            {
                ct.ThrowIfCancellationRequested();
                using var tx = c.BeginTransaction();
                if (prBatch.Count > 0)
                {
                    c.Execute("""INSERT INTO programme(sourceId,xmltvId,start,stop,title,"desc",episodeNum,icon,ageRating,gen) VALUES(@SourceId,@XmltvId,@Start,@Stop,@Title,@Desc,@EpisodeNum,@Icon,@AgeRating,@Gen)""",
                        prBatch.Select(p => new { p.SourceId, p.XmltvId, p.Start, p.Stop, p.Title, p.Desc, p.EpisodeNum, p.Icon, p.AgeRating, Gen = newGen }), tx);
                    prBatch.Clear();
                }
                tx.Commit();
                progress?.Report(prTotal);
            }

            var partial = false;
            try
            {
                try
                {
                    XmltvParser.Parse(xml,
                        ch => { ch.SourceId = src.Id; chBatch.Add(ch); chTotal++; },
                        p =>
                        {
                            p.SourceId = src.Id; prBatch.Add(p); prTotal++;
                            if (first == null || p.Start < first) first = p.Start;
                            if (last == null || p.Stop > last) last = p.Stop;
                            if (prBatch.Count >= 5000) Flush();
                        },
                        opts);
                }
                catch (System.Xml.XmlException) when (prTotal > 0)
                {
                    partial = true; // a download cut short still gives the guide read so far
                }
                Flush();
                // A server that answers with an empty guide must not take away one that still has something to show.
                if (prTotal == 0 && c.ExecuteScalar<bool>("SELECT EXISTS(SELECT 1 FROM programme WHERE sourceId=@id AND gen=@gen AND stop>@now)",
                        new { id = src.Id, gen = src.Gen, now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }))
                    throw new InvalidDataException("the new guide had no programmes, so the saved one was kept");
            }
            catch
            {
                // Leave the shown generation alone; remove what was half written.
                c.Execute("DELETE FROM programme WHERE sourceId=@id AND gen=@gen", new { id = src.Id, gen = newGen });
                throw;
            }
            // Flip: the new generation becomes the one shown, the old one is removed. The guide's channel list changes only
            // here, so a download that fails leaves the old one for channels to be matched against.
            using (var tx = c.BeginTransaction())
            {
                c.Execute("DELETE FROM epg_channel WHERE sourceId=@id", new { id = src.Id }, tx);
                c.Execute("INSERT OR IGNORE INTO epg_channel(sourceId,xmltvId,displayName,normalisedName,icon) VALUES(@SourceId,@XmltvId,@DisplayName,@NormalisedName,@Icon)", chBatch, tx);
                c.Execute("UPDATE epg_source SET gen=@newGen, lastFetched=@now, lastStatus=@status WHERE id=@id",
                    new { id = src.Id, newGen, now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), status = (partial ? "Partial (file was cut short), " : "OK, ") + $"{prTotal:N0} programmes" }, tx);
                c.Execute("DELETE FROM programme WHERE sourceId=@id AND gen<>@newGen", new { id = src.Id, newGen }, tx);
                tx.Commit();
            }
            src.Gen = newGen;
            return new ImportResult(chTotal, prTotal, first, last);
        }, ct);

    // ---------- channels and links ----------

    public async Task<List<EpgChannel>> GetEpgChannelsAsync(IEnumerable<long> sourceIds)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<EpgChannel>("""
            SELECT e.*, s.origin = 'PLUTO' AS PlutoOnly,
                   NOT EXISTS (SELECT 1 FROM programme p WHERE p.sourceId = e.sourceId AND p.xmltvId = e.xmltvId) AS NoProgrammes
            FROM epg_channel e JOIN epg_source s ON s.id = e.sourceId
            WHERE e.sourceId IN @ids
            """, new { ids = sourceIds.ToArray() })).ToList();

    }

    public async Task<Dictionary<long, EpgLink>> GetManualLinksAsync(long providerId)
    {
        await using var c = await _db.OpenAsync();
        var rows = await c.QueryAsync<(long ChannelId, long SourceId, string XmltvId)>(
            "SELECT l.channelId AS ChannelId, l.sourceId AS SourceId, l.xmltvId AS XmltvId FROM epg_link l JOIN channel ch ON ch.id=l.channelId WHERE l.manual=1 AND ch.providerId=@providerId", new { providerId });
        return rows.ToDictionary(r => r.ChannelId, r => new EpgLink(r.ChannelId, r.SourceId, r.XmltvId, true));
    }

    public async Task SetManualLinkAsync(long channelId, long sourceId, string xmltvId)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("INSERT INTO epg_link(channelId,sourceId,xmltvId,manual) VALUES(@channelId,@sourceId,@xmltvId,1) ON CONFLICT(channelId) DO UPDATE SET sourceId=@sourceId, xmltvId=@xmltvId, manual=1", new { channelId, sourceId, xmltvId });
    }

    public async Task ClearManualLinkAsync(long channelId)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM epg_link WHERE channelId=@channelId AND manual=1", new { channelId });
    }

    /// <summary>Stores matcher results for a playlist; manual links are never touched.</summary>
    public async Task ReplaceAutoLinksAsync(long providerId, IEnumerable<EpgLink> links)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        await c.ExecuteAsync("DELETE FROM epg_link WHERE manual=0 AND channelId IN (SELECT id FROM channel WHERE providerId=@providerId)", new { providerId }, tx);
        await c.ExecuteAsync("INSERT OR IGNORE INTO epg_link(channelId,sourceId,xmltvId,manual) VALUES(@ChannelId,@SourceId,@XmltvId,0)", links.Where(l => !l.Manual), tx);
        // The guide's icon is the lowest-priority logo; keep a copy on the channel for fast listing.
        await c.ExecuteAsync("""
            UPDATE channel SET epgLogo=(SELECT e.icon FROM epg_link l JOIN epg_channel e ON e.sourceId=l.sourceId AND e.xmltvId=l.xmltvId
              WHERE l.channelId=channel.id AND e.icon IS NOT NULL LIMIT 1) WHERE providerId=@providerId
            """, new { providerId }, tx);
        await tx.CommitAsync();
    }

    // ---------- programmes ----------

    private static void Shift(Programme p)
    {
        if (p.OffsetMinutes == 0) return;
        p.Start += p.OffsetMinutes * 60_000L;
        p.Stop += p.OffsetMinutes * 60_000L;
    }

    /// <summary>Programmes overlapping [from, to) for the channels, in start order.</summary>
    public async Task<Dictionary<long, List<Programme>>> GetProgrammesAsync(IReadOnlyCollection<long> channelIds, DateTimeOffset from, DateTimeOffset to)
    {
        var result = new Dictionary<long, List<Programme>>();
        if (channelIds.Count == 0) return result;
        await using var c = await _db.OpenAsync();
        var f = from.ToUnixTimeMilliseconds(); var t = to.ToUnixTimeMilliseconds();
        const long Slack = 12 * 3600_000L; // allows for channel offsets of up to +/-12 h
        foreach (var chunk in channelIds.Chunk(400))
        {
            var rows = await c.QueryAsync<Programme>("""
                SELECT p.*, l.channelId AS ChannelId, COALESCE(ch.epgOffsetMinutes,0) AS OffsetMinutes
                FROM epg_link l JOIN channel ch ON ch.id=l.channelId
                JOIN epg_source s ON s.id=l.sourceId
                JOIN programme p ON p.sourceId=l.sourceId AND p.xmltvId=l.xmltvId AND p.gen=s.gen
                WHERE l.channelId IN @ids AND p.stop>@f-@slack AND p.start<@t+@slack
                ORDER BY l.channelId, p.start
                """, new { ids = chunk, f, t, slack = Slack });
            foreach (var p in rows)
            {
                Shift(p);
                if (p.Stop <= f || p.Start >= t) continue;
                (result.TryGetValue(p.ChannelId, out var l) ? l : result[p.ChannelId] = new()).Add(p);
            }
        }
        foreach (var id in result.Keys.ToList()) result[id] = Schedule.WithoutOverlaps(result[id]);
        return result;
    }

    public async Task<(Programme? Now, Programme? Next)> NowNextAsync(long channelId, DateTimeOffset at)
    {
        var map = await GetProgrammesAsync(new[] { channelId }, at.AddMinutes(-1), at.AddHours(12));
        if (!map.TryGetValue(channelId, out var list)) return (null, null);
        var now = list.FirstOrDefault(p => p.IsOn(at));
        var next = list.Where(p => p.Start >= (now?.Stop ?? at.ToUnixTimeMilliseconds())).OrderBy(p => p.Start).FirstOrDefault();
        return (now, next);
    }

    public async Task<List<Programme>> SearchProgrammesAsync(string text, DateTimeOffset from, DateTimeOffset to, int limit = 60)
    {
        if (string.IsNullOrWhiteSpace(text)) return new();
        await using var c = await _db.OpenAsync();
        var q = "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var rows = await c.QueryAsync<Programme>("""
            SELECT p.*, l.channelId AS ChannelId, COALESCE(ch.epgOffsetMinutes,0) AS OffsetMinutes
            FROM programme p JOIN epg_source s ON s.id=p.sourceId AND s.gen=p.gen
            JOIN epg_link l ON l.sourceId=p.sourceId AND l.xmltvId=p.xmltvId JOIN channel ch ON ch.id=l.channelId
            WHERE p.title LIKE @q ESCAPE '\' AND p.stop>@f AND p.start<@t ORDER BY p.start LIMIT @limit
            """, new { q, f = from.ToUnixTimeMilliseconds(), t = to.ToUnixTimeMilliseconds(), limit });
        var list = rows.ToList();
        list.ForEach(Shift);
        return list;
    }

    /// <summary>Programmes in a window whose title and description together contain every piece of text in <paramref name="allOf"/>.</summary>
    public async Task<List<Programme>> SearchProgrammesContainingAllAsync(IReadOnlyList<string> allOf, DateTimeOffset from, DateTimeOffset to, int limit = 200)
    {
        var keys = allOf.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => "%" + k.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%").ToList();
        if (keys.Count == 0) return new();
        var where = string.Join(" AND ", keys.Select((_, i) => $"(p.title || ' ' || COALESCE(p.desc,'')) LIKE @k{i} ESCAPE '\\'"));
        var args = new DynamicParameters(new { f = from.ToUnixTimeMilliseconds(), t = to.ToUnixTimeMilliseconds(), limit });
        for (var i = 0; i < keys.Count; i++) args.Add($"k{i}", keys[i]);
        await using var c = await _db.OpenAsync();
        var rows = await c.QueryAsync<Programme>($"""
            SELECT p.*, l.channelId AS ChannelId, COALESCE(ch.epgOffsetMinutes,0) AS OffsetMinutes
            FROM programme p JOIN epg_source s ON s.id=p.sourceId AND s.gen=p.gen
            JOIN epg_link l ON l.sourceId=p.sourceId AND l.xmltvId=p.xmltvId JOIN channel ch ON ch.id=l.channelId
            WHERE {where} AND p.stop>@f AND p.start<@t ORDER BY p.start LIMIT @limit
            """, args);
        var list = rows.ToList();
        list.ForEach(Shift);
        return list;
    }

    public async Task PurgeOldAsync(DateTimeOffset before)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM programme WHERE stop<@t", new { t = before.ToUnixTimeMilliseconds() });
    }

    public async Task ClearAllAsync()
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM programme; DELETE FROM epg_channel; DELETE FROM epg_link; UPDATE epg_source SET gen=0, lastFetched=NULL, lastStatus=NULL");
    }
}
