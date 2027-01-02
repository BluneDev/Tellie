using Dapper;
using Tellie.Core.Epg;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Microsoft.Data.Sqlite;

namespace Tellie.Data;

public sealed class RecordingRepository
{
    private readonly Database _db;
    public RecordingRepository(Database db) => _db = db;

    public async Task<long> SaveAsync(Recording r)
    {
        await using var c = await _db.OpenAsync();
        var args = new
        {
            r.Id, r.ProviderId, r.ChannelId, r.ChannelName, r.ChannelLogo, r.Title, r.Description, r.ScheduledStart, r.ScheduledEnd,
            r.ProgrammeStart, r.ActualStart, r.ActualEnd, Status = (int)r.Status, r.StatusReason, r.Location, r.Bytes, r.PositionMs, r.StreamUrl, r.AgeRating, r.ServerId,
        };
        if (r.Id == 0)
            r.Id = await c.ExecuteScalarAsync<long>("""
                INSERT INTO recording(providerId,channelId,channelName,channelLogo,title,description,scheduledStart,scheduledEnd,programmeStart,actualStart,actualEnd,status,statusReason,location,bytes,positionMs,streamUrl,ageRating,serverId)
                VALUES(@ProviderId,@ChannelId,@ChannelName,@ChannelLogo,@Title,@Description,@ScheduledStart,@ScheduledEnd,@ProgrammeStart,@ActualStart,@ActualEnd,@Status,@StatusReason,@Location,@Bytes,@PositionMs,@StreamUrl,@AgeRating,@ServerId);
                SELECT last_insert_rowid();
                """, args);
        else
            await c.ExecuteAsync("""
                UPDATE recording SET channelName=@ChannelName,channelLogo=@ChannelLogo,title=@Title,description=@Description,scheduledStart=@ScheduledStart,scheduledEnd=@ScheduledEnd,
                  programmeStart=@ProgrammeStart,actualStart=@ActualStart,actualEnd=@ActualEnd,status=@Status,statusReason=@StatusReason,location=@Location,bytes=@Bytes,positionMs=@PositionMs,streamUrl=@StreamUrl,ageRating=@AgeRating,serverId=@ServerId
                WHERE id=@Id
                """, args);
        return r.Id;
    }

    public async Task<Recording?> GetAsync(long id)
    {
        await using var c = await _db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<Recording>("SELECT * FROM recording WHERE id=@id", new { id });
    }

    /// <summary>Recording and scheduled first (soonest first), then the rest newest first.</summary>
    public async Task<List<Recording>> ListAsync()
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Recording>("""
            SELECT * FROM recording ORDER BY CASE WHEN status IN (0,1) THEN 0 ELSE 1 END,
              CASE WHEN status IN (0,1) THEN scheduledStart ELSE -COALESCE(actualStart, scheduledStart) END
            """)).ToList();
    }

    public async Task<List<Recording>> WithStatusAsync(params RecStatus[] statuses)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Recording>("SELECT * FROM recording WHERE status IN @s ORDER BY scheduledStart", new { s = statuses.Select(x => (int)x).ToArray() })).ToList();
    }

    public async Task<HashSet<long>> ScheduledProgrammeStartsAsync(long channelId)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<long>("SELECT programmeStart FROM recording WHERE channelId=@channelId AND status IN (0,1) AND programmeStart IS NOT NULL", new { channelId })).ToHashSet();
    }

    public async Task SetPositionAsync(long id, long ms)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("UPDATE recording SET positionMs=@ms WHERE id=@id", new { id, ms });
    }

    public async Task SetBytesAsync(long id, long bytes)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("UPDATE recording SET bytes=@bytes WHERE id=@id", new { id, bytes });
    }

    public async Task DeleteAsync(long id)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM recording WHERE id=@id", new { id });
    }
}

public sealed record SearchHit(Kind Kind, long ItemId, long ProviderId, string Name);

/// <summary>One FTS5 index over channels, movies and series; programmes are searched separately through <see cref="EpgRepository"/>.</summary>
public sealed class SearchRepository
{
    private readonly Database _db;
    private readonly Tellie.Core.Settings.SettingsStore? _settings;
    public SearchRepository(Database db, Tellie.Core.Settings.SettingsStore? settings = null) { _db = db; _settings = settings; }

    public async Task RebuildAsync(long providerId)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        await c.ExecuteAsync("DELETE FROM search_fts WHERE providerId=@providerId", new { providerId }, tx);
        await c.ExecuteAsync("INSERT INTO search_fts(name,kind,itemId,providerId) SELECT COALESCE(customName,name),0,id,providerId FROM channel WHERE providerId=@providerId AND mergedInto IS NULL", new { providerId }, tx);
        await c.ExecuteAsync("INSERT INTO search_fts(name,kind,itemId,providerId) SELECT name,1,id,providerId FROM movie WHERE providerId=@providerId", new { providerId }, tx);
        await c.ExecuteAsync("INSERT INTO search_fts(name,kind,itemId,providerId) SELECT name,2,id,providerId FROM series WHERE providerId=@providerId", new { providerId }, tx);
        await tx.CommitAsync();
    }

    /// <summary>Prefix search on every word ("sky spo" finds "Sky Sports"), best matches first.</summary>
    /// <summary>The category of a search row, whichever table it is from.</summary>
    private const string CategoryOf = "CASE f.kind WHEN 0 THEN (SELECT categoryId FROM channel WHERE id=f.itemId) WHEN 1 THEN (SELECT categoryId FROM movie WHERE id=f.itemId) ELSE (SELECT categoryId FROM series WHERE id=f.itemId) END";

    public async Task<List<SearchHit>> SearchAsync(string text, IReadOnlyCollection<Kind>? kinds = null, int limit = 80)
    {
        var match = ToMatch(text);
        if (match == null) return new();
        await using var c = await _db.OpenAsync();
        var kindList = (kinds ?? new[] { Kind.Live, Kind.Movie, Kind.Series }).Select(k => (int)k).ToArray();
        var rows = await c.QueryAsync<HitRow>($"""
            SELECT f.kind AS Kind, f.itemId AS ItemId, f.providerId AS ProviderId, f.name AS Name
            FROM search_fts f JOIN provider p ON p.id=f.providerId
            WHERE search_fts MATCH @match AND p.enabled=1 AND f.kind IN @kinds
              AND NOT EXISTS (SELECT 1 FROM category cc WHERE cc.hidden=1 AND cc.id = {CategoryOf})
              AND NOT (f.kind=0 AND EXISTS (SELECT 1 FROM channel hc WHERE hc.id=f.itemId AND hc.hidden=1))
              AND NOT (f.kind=1 AND EXISTS (SELECT 1 FROM movie hm WHERE hm.id=f.itemId AND hm.hidden=1))
              AND NOT (f.kind=2 AND EXISTS (SELECT 1 FROM series hs WHERE hs.id=f.itemId AND hs.hidden=1))
              AND (@noAdult=0 OR (NOT {AdultFilter.Title("f.name")} AND NOT EXISTS (SELECT 1 FROM category cc WHERE {AdultFilter.Category("cc.name")} AND cc.id = {CategoryOf})))
            ORDER BY rank LIMIT @limit
            """, new { match, kinds = kindList, limit, noAdult = _settings?.Current.HideAdult == true ? 1 : 0 });
        return rows.Select(r => new SearchHit((Kind)r.Kind, r.ItemId, r.ProviderId, r.Kind == (int)Kind.Live ? Tellie.Core.Channels.NameCase.Shown(r.Name) : r.Name)).ToList();
    }

    private sealed class HitRow { public int Kind { get; set; } public long ItemId { get; set; } public long ProviderId { get; set; } public string Name { get; set; } = ""; }

    /// <summary>Turns user text into a safe FTS5 query: quoted prefix terms joined by AND. Null if nothing searchable.</summary>
    public static string? ToMatch(string text)
    {
        var terms = text.Split(new[] { ' ', '\t', '"', '*', '(', ')', ':', '^', '-', '+', ',', '.' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 0).Take(8).ToList();
        return terms.Count == 0 ? null : string.Join(" AND ", terms.Select(t => $"\"{t}\"*"));
    }
}

public sealed class RecordingRuleRepository
{
    private readonly Database _db;
    public RecordingRuleRepository(Database db) => _db = db;

    private sealed class Row { public long Id { get; set; } public int Kind { get; set; } public string Text { get; set; } = ""; public long? ChannelId { get; set; } public int? StartMinute { get; set; } public bool Enabled { get; set; } public bool Server { get; set; } }
    private static RecordingRule ToRule(Row r) => new(r.Id, (RuleKind)r.Kind, r.Text, r.ChannelId, r.StartMinute, r.Enabled, r.Server);

    public async Task<List<RecordingRule>> ListAsync()
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Row>("SELECT id, kind, text, channelId, startMinute, enabled, server FROM recording_rule ORDER BY id")).Select(ToRule).ToList();
    }

    public async Task<long> SaveAsync(RecordingRule r)
    {
        await using var c = await _db.OpenAsync();
        var args = new { r.Id, Kind = (int)r.Kind, r.Text, r.ChannelId, StartMinute = r.StartMinuteOfDay, r.Enabled, r.Server };
        if (r.Id == 0) return await c.ExecuteScalarAsync<long>("INSERT INTO recording_rule(kind,text,channelId,startMinute,enabled,server) VALUES(@Kind,@Text,@ChannelId,@StartMinute,@Enabled,@Server); SELECT last_insert_rowid();", args);
        await c.ExecuteAsync("UPDATE recording_rule SET kind=@Kind,text=@Text,channelId=@ChannelId,startMinute=@StartMinute,enabled=@Enabled,server=@Server WHERE id=@Id", args);
        return r.Id;
    }

    public async Task DeleteAsync(long id)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM recording_rule WHERE id=@id", new { id });
    }
}
