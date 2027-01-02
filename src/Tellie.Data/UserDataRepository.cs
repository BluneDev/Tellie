using Dapper;
using Tellie.Core.Backup;
using Tellie.Core.Settings;
using Tellie.Core.Models;
using Microsoft.Data.Sqlite;

namespace Tellie.Data;

/// <summary>Favourites, recently watched, resume points, reminders, custom groups.</summary>
public sealed class UserDataRepository
{
    private readonly Database _db;
    private readonly SettingsStore? _settings;
    public UserDataRepository(Database db, SettingsStore? settings = null) { _db = db; _settings = settings; }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // ---------- favourites ----------

    public async Task<bool> IsFavouriteAsync(long providerId, Kind kind, long itemId)
    {
        await using var c = await _db.OpenAsync();
        return await c.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM favourite WHERE providerId=@providerId AND kind=@k AND itemId=@itemId", new { providerId, k = (int)kind, itemId }) > 0;
    }

    /// <summary>Toggles and returns the new state.</summary>
    public async Task<bool> ToggleFavouriteAsync(long providerId, Kind kind, long itemId)
    {
        await using var c = await _db.OpenAsync();
        var args = new { providerId, k = (int)kind, itemId, now = Now };
        if (await c.ExecuteAsync("DELETE FROM favourite WHERE providerId=@providerId AND kind=@k AND itemId=@itemId", args) > 0) return false;
        await c.ExecuteAsync("INSERT INTO favourite(providerId,kind,itemId,addedAt,sortOrder) VALUES(@providerId,@k,@itemId,@now,(SELECT COALESCE(MAX(sortOrder),0)+1 FROM favourite WHERE kind=@k))", args);
        return true;
    }

    public async Task SetFavouriteOrderAsync(Kind kind, IReadOnlyList<long> orderedItemIds)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        await c.ExecuteAsync("UPDATE favourite SET sortOrder=@o WHERE kind=@k AND itemId=@id", orderedItemIds.Select((id, o) => new { id, o, k = (int)kind }), tx);
        await tx.CommitAsync();
    }

    public async Task<HashSet<long>> GetFavouriteIdsAsync(Kind kind)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<long>("SELECT itemId FROM favourite WHERE kind=@k", new { k = (int)kind })).ToHashSet();
    }

    public async Task<List<Channel>> GetFavouriteChannelsAsync(long? providerId = null)
    {
        await using var c = await _db.OpenAsync();
        return await MergedCatchUp.LendAsync(c, await c.QueryAsync<Channel>("""
            SELECT ch.* FROM favourite f JOIN channel ch ON ch.id=f.itemId JOIN provider p ON p.id=ch.providerId
            WHERE f.kind=0 AND p.enabled=1 AND ch.mergedInto IS NULL AND (@pid IS NULL OR ch.providerId=@pid) ORDER BY f.sortOrder, f.addedAt DESC
            """, new { pid = providerId }));
    }

    public async Task<List<Movie>> GetFavouriteMoviesAsync(long? providerId = null)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Movie>("SELECT m.* FROM favourite f JOIN movie m ON m.id=f.itemId WHERE f.kind=1 AND m.hidden=0 AND (@pid IS NULL OR m.providerId=@pid) ORDER BY f.addedAt DESC", new { pid = providerId })).ToList();
    }

    public async Task<List<Series>> GetFavouriteSeriesAsync(long? providerId = null)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Series>("SELECT s.* FROM favourite f JOIN series s ON s.id=f.itemId WHERE f.kind=2 AND s.hidden=0 AND (@pid IS NULL OR s.providerId=@pid) ORDER BY f.addedAt DESC", new { pid = providerId })).ToList();
    }

    // ---------- recents ----------

    public async Task MarkWatchedAsync(Channel ch)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("INSERT INTO recent_channel(providerId,channelId,watchedAt) VALUES(@ProviderId,@Id,@now) ON CONFLICT(providerId,channelId) DO UPDATE SET watchedAt=@now", new { ch.ProviderId, ch.Id, now = Now });
        await c.ExecuteAsync("DELETE FROM recent_channel WHERE channelId NOT IN (SELECT channelId FROM recent_channel ORDER BY watchedAt DESC LIMIT 50)");
    }

    public async Task<List<Channel>> GetRecentChannelsAsync(int limit = 30)
    {
        await using var c = await _db.OpenAsync();
        return await MergedCatchUp.LendAsync(c, await c.QueryAsync<Channel>("SELECT ch.* FROM recent_channel r JOIN channel ch ON ch.id=r.channelId ORDER BY r.watchedAt DESC LIMIT @limit", new { limit }));
    }

    // ---------- history shared with another box ----------

    /// <summary>Positions in this playlist's films and series changed after <paramref name="since"/>, by the provider's ids.</summary>
    public async Task<List<BProgress>> ProgressSinceAsync(long providerId, long since)
    {
        await using var c = await _db.OpenAsync();
        var rows = await c.QueryAsync<(long Kind, string RemoteId, string Episode, long PositionMs, long DurationMs, long UpdatedAt, long Completed)>("""
            SELECT p.kind, COALESCE(m.remoteId, s.remoteId), p.episode, p.positionMs, p.durationMs, p.updatedAt, p.completed
            FROM progress p LEFT JOIN movie m ON p.kind=1 AND m.id=p.itemId LEFT JOIN series s ON p.kind=2 AND s.id=p.itemId
            WHERE p.providerId=@providerId AND p.updatedAt>@since AND COALESCE(m.remoteId, s.remoteId) IS NOT NULL
            """, new { providerId, since });
        return rows.Select(x => new BProgress(((Kind)x.Kind).ToString(), x.RemoteId, x.Episode, x.PositionMs, x.DurationMs, x.UpdatedAt, x.Completed != 0)).ToList();
    }

    public async Task<List<(string Channel, long WatchedAt)>> RecentSinceAsync(long providerId, long since)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<(string, long)>(
            "SELECT ch.remoteId, r.watchedAt FROM recent_channel r JOIN channel ch ON ch.id=r.channelId WHERE r.providerId=@providerId AND r.watchedAt>@since ORDER BY r.watchedAt DESC",
            new { providerId, since })).ToList();
    }

    /// <summary>Takes in what was watched on another box. Where both have an entry, the newer one stays. True when something changed.</summary>
    public async Task<bool> MergeHistoryAsync(long providerId, IReadOnlyList<BProgress> progress, IReadOnlyList<(string Channel, long WatchedAt)> recent)
    {
        if (progress.Count == 0 && recent.Count == 0) return false;
        await using var c = await _db.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        var changed = 0;
        foreach (var p in progress)
        {
            if (p.Kind is not ("Movie" or "Series")) continue;
            var (kind, table) = p.Kind == "Movie" ? (1, "movie") : (2, "series");
            changed += await c.ExecuteAsync($"""
                INSERT INTO progress(providerId,kind,itemId,episode,positionMs,durationMs,updatedAt,completed)
                SELECT @providerId,@kind,id,@ep,@pos,@dur,@upd,@done FROM {table} WHERE providerId=@providerId AND remoteId=@r
                ON CONFLICT(providerId,kind,itemId,episode) DO UPDATE SET positionMs=excluded.positionMs, durationMs=excluded.durationMs, updatedAt=excluded.updatedAt, completed=excluded.completed
                WHERE excluded.updatedAt > progress.updatedAt
                """, new { providerId, kind, r = p.RemoteId, ep = p.Episode, pos = p.PositionMs, dur = p.DurationMs, upd = p.UpdatedAt, done = p.Completed }, tx);
        }
        foreach (var (channel, at) in recent)
            changed += await c.ExecuteAsync("""
                INSERT INTO recent_channel(providerId,channelId,watchedAt) SELECT @providerId,id,@at FROM channel WHERE providerId=@providerId AND remoteId=@channel LIMIT 1
                ON CONFLICT(providerId,channelId) DO UPDATE SET watchedAt=excluded.watchedAt WHERE excluded.watchedAt > recent_channel.watchedAt
                """, new { providerId, channel, at }, tx);
        if (recent.Count > 0)
            await c.ExecuteAsync("DELETE FROM recent_channel WHERE channelId NOT IN (SELECT channelId FROM recent_channel ORDER BY watchedAt DESC LIMIT 50)", transaction: tx);
        await tx.CommitAsync();
        return changed > 0;
    }

    // ---------- progress ----------

    public async Task SaveProgressAsync(Progress p)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("""
            INSERT INTO progress(providerId,kind,itemId,episode,positionMs,durationMs,updatedAt,completed) VALUES(@ProviderId,@Kind,@ItemId,@Episode,@PositionMs,@DurationMs,@now,@Completed)
            ON CONFLICT(providerId,kind,itemId,episode) DO UPDATE SET positionMs=@PositionMs, durationMs=@DurationMs, updatedAt=@now, completed=@Completed
            """, new { p.ProviderId, Kind = (int)p.Kind, p.ItemId, p.Episode, p.PositionMs, p.DurationMs, p.Completed, now = Now });
    }

    /// <summary>A media server's part-watched titles, matched to the library by the server's ids. A place of ours that is newer
    /// stays. True when anything changed.</summary>
    public async Task<bool> MergeResumeAsync(long providerId, IReadOnlyList<Tellie.Core.Jellyfin.JellyfinResume> points)
    {
        if (points.Count == 0) return false;
        await using var c = await _db.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        var changed = 0;
        foreach (var r in points)
        {
            var table = r.Kind == Kind.Movie ? "movie" : "series";
            changed += await c.ExecuteAsync($"""
                INSERT INTO progress(providerId,kind,itemId,episode,positionMs,durationMs,updatedAt,completed)
                SELECT @providerId,@kind,id,@episode,@position,@duration,@at,0 FROM {table} WHERE providerId=@providerId AND remoteId=@item LIMIT 1
                ON CONFLICT(providerId,kind,itemId,episode) DO UPDATE SET positionMs=excluded.positionMs, durationMs=excluded.durationMs, updatedAt=excluded.updatedAt, completed=0
                WHERE excluded.updatedAt > progress.updatedAt
                """, new { providerId, kind = (int)r.Kind, item = r.ItemRemoteId, episode = r.EpisodeRemoteId, position = r.PositionMs, duration = r.DurationMs, at = r.UpdatedAt }, tx);
        }
        await tx.CommitAsync();
        return changed > 0;
    }

    public async Task<Progress?> GetProgressAsync(long providerId, Kind kind, long itemId, string episode = "")
    {
        await using var c = await _db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<Progress>("SELECT * FROM progress WHERE providerId=@providerId AND kind=@k AND itemId=@itemId AND episode=@episode", new { providerId, k = (int)kind, itemId, episode });
    }

    public async Task<List<Progress>> GetSeriesProgressAsync(long providerId, long seriesId)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Progress>("SELECT * FROM progress WHERE providerId=@providerId AND kind=2 AND itemId=@seriesId", new { providerId, seriesId })).ToList();
    }

    /// <summary>Part-watched films and series, newest first (Continue watching). Adult titles are left out while Hide Adult Content is on.</summary>
    public async Task<List<Progress>> GetContinueWatchingAsync(int limit = 30)
    {
        await using var c = await _db.OpenAsync();
        var noAdult = _settings?.Current.HideAdult == true ? 1 : 0;
        string Hidden(string table) => $"(NOT {AdultFilter.Title("name")} AND (categoryId IS NULL OR categoryId NOT IN (SELECT id FROM category WHERE {AdultFilter.Category("name")})))";
        return (await c.QueryAsync<Progress>($"""
            SELECT p.* FROM progress p WHERE p.completed=0 AND p.positionMs>10000 AND (p.durationMs<=0 OR p.positionMs<p.durationMs*0.95)
              AND NOT (p.kind=1 AND EXISTS (SELECT 1 FROM movie h WHERE h.id=p.itemId AND h.hidden=1))
              AND NOT (p.kind=2 AND EXISTS (SELECT 1 FROM series h WHERE h.id=p.itemId AND h.hidden=1))
              AND (@noAdult=0 OR (
                    (p.kind<>1 OR p.itemId IN (SELECT id FROM movie WHERE {Hidden("movie")}))
                AND (p.kind<>2 OR p.itemId IN (SELECT id FROM series WHERE {Hidden("series")}))))
            ORDER BY p.updatedAt DESC LIMIT @limit
            """, new { limit, noAdult })).ToList();
    }

    /// <summary>Takes one film or series off Continue watching. Its rows stay, back at the start and newer than before, so that
    /// another box or a media server with the old place does not bring it back. Finished episodes stay marked as watched.</summary>
    public async Task RemoveFromContinueWatchingAsync(long providerId, Kind kind, long itemId)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("UPDATE progress SET positionMs=0, updatedAt=@now WHERE providerId=@providerId AND kind=@k AND itemId=@itemId AND completed=0",
            new { providerId, k = (int)kind, itemId, now = Now });
    }

    /// <summary>Empties Continue watching: forgets the place in every part-watched film and episode. Finished ones stay marked as watched.</summary>
    public async Task<int> ClearContinueWatchingAsync()
    {
        await using var c = await _db.OpenAsync();
        return await c.ExecuteAsync("DELETE FROM progress WHERE completed=0");
    }

    // ---------- reminders ----------

    public async Task<long> AddReminderAsync(Reminder r)
    {
        await using var c = await _db.OpenAsync();
        return await c.ExecuteScalarAsync<long>("INSERT INTO reminder(channelId,programmeStart,title) VALUES(NULLIF(@ChannelId,0),@ProgrammeStart,@Title); SELECT last_insert_rowid();", r);
    }

    public async Task RemoveReminderAsync(long channelId, long programmeStart)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM reminder WHERE IFNULL(channelId,0)=@channelId AND programmeStart=@programmeStart", new { channelId, programmeStart });
    }

    public async Task<List<Reminder>> GetRemindersAsync()
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM reminder WHERE programmeStart<@t", new { t = Now - 3600_000 });
        return (await c.QueryAsync<Reminder>("SELECT id, IFNULL(channelId,0) AS channelId, programmeStart, title FROM reminder ORDER BY programmeStart")).ToList();
    }

    // ---------- custom groups ----------

    public async Task<List<CustomGroup>> GetGroupsAsync(long? providerId = null)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<CustomGroup>("SELECT * FROM custom_group WHERE (@pid IS NULL OR providerId=@pid) ORDER BY placement, sortOrder, name", new { pid = providerId })).ToList();
    }

    public async Task<long> SaveGroupAsync(CustomGroup g)
    {
        await using var c = await _db.OpenAsync();
        if (g.Id == 0)
            g.Id = await c.ExecuteScalarAsync<long>("INSERT INTO custom_group(providerId,name,sortOrder,placement,sortBy) VALUES(@ProviderId,@Name,@SortOrder,@Placement,@SortBy); SELECT last_insert_rowid();",
                new { g.ProviderId, g.Name, g.SortOrder, Placement = (int)g.Placement, SortBy = (int)g.SortBy });
        else
            await c.ExecuteAsync("UPDATE custom_group SET name=@Name,sortOrder=@SortOrder,placement=@Placement,sortBy=@SortBy WHERE id=@Id", new { g.Id, g.Name, g.SortOrder, Placement = (int)g.Placement, SortBy = (int)g.SortBy });
        return g.Id;
    }

    public async Task DeleteGroupAsync(long id)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM custom_group WHERE id=@id", new { id });
    }

    public async Task AddToGroupAsync(long groupId, IEnumerable<long> channelIds)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("INSERT OR IGNORE INTO custom_group_channel(groupId,channelId,sortOrder) VALUES(@groupId,@id,(SELECT COALESCE(MAX(sortOrder),0)+1 FROM custom_group_channel WHERE groupId=@groupId))",
            channelIds.Select(id => new { groupId, id }));
    }

    public async Task RemoveFromGroupAsync(long groupId, long channelId)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("DELETE FROM custom_group_channel WHERE groupId=@groupId AND channelId=@channelId", new { groupId, channelId });
    }

    public async Task<List<Channel>> GetGroupChannelsAsync(long groupId)
    {
        await using var c = await _db.OpenAsync();
        return await MergedCatchUp.LendAsync(c, await c.QueryAsync<Channel>("SELECT ch.* FROM custom_group_channel g JOIN channel ch ON ch.id=g.channelId WHERE g.groupId=@groupId AND ch.mergedInto IS NULL ORDER BY g.sortOrder", new { groupId }));
    }

    public async Task<List<long>> GroupsContainingAsync(long channelId)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<long>("SELECT groupId FROM custom_group_channel WHERE channelId=@channelId", new { channelId })).ToList();
    }

    public async Task SetGroupOrderAsync(long groupId, IReadOnlyList<long> orderedChannelIds)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        await c.ExecuteAsync("UPDATE custom_group_channel SET sortOrder=@o WHERE groupId=@groupId AND channelId=@id", orderedChannelIds.Select((id, o) => new { groupId, id, o }), tx);
        await tx.CommitAsync();
    }
}
