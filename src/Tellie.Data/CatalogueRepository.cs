using Dapper;
using Tellie.Core.Models;
using Microsoft.Data.Sqlite;

namespace Tellie.Data;

public sealed class CatalogueData
{
    public List<Category> Categories { get; set; } = new();
    public List<Channel> Channels { get; set; } = new();
    public List<Movie> Movies { get; set; } = new();
    public List<Series> Series { get; set; } = new();
    /// <summary>Episodes that came with the catalogue (M3U), by their series' remote id; they replace what that series had.</summary>
    public Dictionary<string, List<Episode>> Episodes { get; set; } = new();
    /// <summary>Kinds that were actually fetched. Content of other kinds is left alone.</summary>
    public HashSet<Kind> Kinds { get; set; } = new();
    /// <summary>
    /// Only the first page of each movie and series category was fetched (a Stalker portal): titles already saved from earlier fills
    /// are kept, not deleted for being absent here.
    /// </summary>
    public bool PartialVod { get; set; }
}

/// <summary>Categories, channels, movies, series and episodes, plus the per-channel user edits kept across syncs.</summary>
public sealed class CatalogueRepository
{
    private readonly Database _db;
    private readonly Tellie.Core.Settings.SettingsStore? _settings;
    public CatalogueRepository(Database db, Tellie.Core.Settings.SettingsStore? settings = null) { _db = db; _settings = settings; }
    private int NoAdult => _settings?.Current.HideAdult == true ? 1 : 0;

    // ---------- sync ----------

    /// <summary>
    /// Replaces a playlist's catalogue. Rows are upserted by (provider, remote id) so every user edit (custom name,
    /// number, hidden, parental lock, merge, ordering, favourites, progress) survives; rows no longer in the playlist go.
    /// </summary>
    public async Task SaveCatalogueAsync(long providerId, CatalogueData data, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
        var moved = await MovedFromLiveAsync(c, tx, providerId, data); // asked before anything is replaced

        foreach (var kind in data.Kinds)
        {
            var cats = data.Categories.Where(x => x.Kind == kind).DistinctBy(x => x.RemoteId).ToList();
            // Asked before the rows go in: on a first download there is nothing for them to be new against.
            var hideNew = await c.ExecuteScalarAsync<bool>(
                "SELECT COALESCE((SELECT hideNewCategories FROM provider WHERE id=@providerId),0)=1 AND EXISTS(SELECT 1 FROM category WHERE providerId=@providerId AND kind=@k)",
                new { providerId, k = (int)kind }, tx);
            await c.ExecuteAsync("""
                INSERT INTO category(providerId,kind,remoteId,name,sortOrder,hidden) VALUES(@ProviderId,@Kind,@RemoteId,@Name,@SortOrder,@Hidden)
                ON CONFLICT(providerId,kind,remoteId) DO UPDATE SET name=excluded.name, sortOrder=excluded.sortOrder
                """, cats.Select(x => new { ProviderId = providerId, Kind = (int)kind, x.RemoteId, x.Name, x.SortOrder, Hidden = hideNew }), tx);
            await DeleteMissing(c, tx, "category", providerId, cats.Select(x => x.RemoteId), "kind=" + (int)kind);
        }
        var catIds = (await c.QueryAsync<Category>("SELECT * FROM category WHERE providerId=@providerId", new { providerId }, tx))
            .ToDictionary(x => (x.Kind, x.RemoteId), x => x.Id);
        long? Cat(Kind k, string? rid) => rid != null && catIds.TryGetValue((k, rid), out var id) ? id : null;

        if (data.Kinds.Contains(Kind.Live))
        {
            var chs = data.Channels.DistinctBy(x => x.RemoteId).ToList();
            await c.ExecuteAsync("""
                INSERT INTO channel(providerId,categoryId,remoteId,name,logo,number,tvgId,epgChannelId,streamUrl,drmType,drmKey,archiveDays,catchupSource)
                VALUES(@ProviderId,@CategoryId,@RemoteId,@Name,@Logo,@Number,@TvgId,@EpgChannelId,@StreamUrl,@DrmType,@DrmKey,@ArchiveDays,@CatchupSource)
                ON CONFLICT(providerId,remoteId) DO UPDATE SET categoryId=excluded.categoryId, name=excluded.name, logo=excluded.logo,
                  number=excluded.number, tvgId=excluded.tvgId, epgChannelId=excluded.epgChannelId, streamUrl=excluded.streamUrl,
                  drmType=excluded.drmType, drmKey=excluded.drmKey, archiveDays=excluded.archiveDays, catchupSource=excluded.catchupSource
                """, chs.Select(x => new
                {
                    ProviderId = providerId, CategoryId = Cat(Kind.Live, x.CategoryRemoteId), x.RemoteId, x.Name, x.Logo, x.Number,
                    x.TvgId, x.EpgChannelId, x.StreamUrl, x.DrmType, x.DrmKey, x.ArchiveDays, x.CatchupSource,
                }), tx);
            await DeleteMissing(c, tx, "channel", providerId, chs.Select(x => x.RemoteId));
        }
        if (data.Kinds.Contains(Kind.Movie))
        {
            var ms = data.Movies.DistinctBy(x => x.RemoteId).ToList();
            await c.ExecuteAsync("""
                INSERT INTO movie(providerId,categoryId,remoteId,name,poster,year,rating,streamUrl,addedAt)
                VALUES(@ProviderId,@CategoryId,@RemoteId,@Name,@Poster,@Year,@Rating,@StreamUrl,@AddedAt)
                ON CONFLICT(providerId,remoteId) DO UPDATE SET categoryId=excluded.categoryId, name=excluded.name, poster=excluded.poster,
                  year=excluded.year, rating=excluded.rating, streamUrl=excluded.streamUrl, addedAt=excluded.addedAt
                """, ms.Select(x => new { ProviderId = providerId, CategoryId = Cat(Kind.Movie, x.CategoryRemoteId), x.RemoteId, x.Name, x.Poster, x.Year, x.Rating, x.StreamUrl, x.AddedAt }), tx);
            if (!data.PartialVod) await DeleteMissing(c, tx, "movie", providerId, ms.Select(x => x.RemoteId));
        }
        if (data.Kinds.Contains(Kind.Series))
        {
            var ss = data.Series.DistinctBy(x => x.RemoteId).ToList();
            await c.ExecuteAsync("""
                INSERT INTO series(providerId,categoryId,remoteId,name,poster,year,rating,addedAt,backdrop,plot,genre)
                VALUES(@ProviderId,@CategoryId,@RemoteId,@Name,@Poster,@Year,@Rating,@AddedAt,@Backdrop,@Plot,@Genre)
                ON CONFLICT(providerId,remoteId) DO UPDATE SET categoryId=excluded.categoryId, name=excluded.name, poster=excluded.poster,
                  year=excluded.year, rating=excluded.rating, addedAt=excluded.addedAt,
                  backdrop=COALESCE(excluded.backdrop, backdrop), plot=COALESCE(excluded.plot, plot), genre=COALESCE(excluded.genre, genre)
                """, ss.Select(x => new { ProviderId = providerId, CategoryId = Cat(Kind.Series, x.CategoryRemoteId), x.RemoteId, x.Name, x.Poster, x.Year, x.Rating, x.AddedAt, x.Backdrop, x.Plot, x.Genre }), tx);
            if (data.Episodes.Count > 0) await SaveEpisodesAsync(c, tx, providerId, data.Episodes);
            if (!data.PartialVod) await DeleteMissing(c, tx, "series", providerId, ss.Select(x => x.RemoteId));
        }
        if (moved.Count > 0) await CarryFromLiveAsync(c, tx, providerId, moved);
        await c.ExecuteAsync("UPDATE provider SET lastSync=@now WHERE id=@providerId", new { providerId, now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }, tx);
        await tx.CommitAsync(ct);
    }

    /// <summary>Adds (or refreshes) movies and series in categories that already exist, without touching anything else: the rest of a category a portal gave only a first page of.</summary>
    public async Task AddVodAsync(long providerId, IReadOnlyList<Category> categories, IReadOnlyList<Movie> movies, IReadOnlyList<Series> series, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
        // A category the first page did not have (series found inside a movie list) is made, after the others.
        await c.ExecuteAsync("""
            INSERT INTO category(providerId,kind,remoteId,name,sortOrder)
            VALUES(@ProviderId,@Kind,@RemoteId,@Name,(SELECT COALESCE(MAX(sortOrder),0)+1 FROM category WHERE providerId=@ProviderId AND kind=@Kind))
            ON CONFLICT(providerId,kind,remoteId) DO NOTHING
            """, categories.DistinctBy(x => (x.Kind, x.RemoteId)).Select(x => new { ProviderId = providerId, Kind = (int)x.Kind, x.RemoteId, x.Name }), tx);
        await c.ExecuteAsync("""
            INSERT INTO movie(providerId,categoryId,remoteId,name,poster,year,rating,streamUrl,addedAt)
            VALUES(@ProviderId,(SELECT id FROM category WHERE providerId=@ProviderId AND kind=@Kind AND remoteId=@CategoryRemoteId),@RemoteId,@Name,@Poster,@Year,@Rating,@StreamUrl,@AddedAt)
            ON CONFLICT(providerId,remoteId) DO UPDATE SET categoryId=excluded.categoryId, name=excluded.name, poster=excluded.poster,
              year=excluded.year, rating=excluded.rating, streamUrl=excluded.streamUrl, addedAt=excluded.addedAt
            """, movies.DistinctBy(x => x.RemoteId).Select(x => new { ProviderId = providerId, Kind = (int)Kind.Movie, x.CategoryRemoteId, x.RemoteId, x.Name, x.Poster, x.Year, x.Rating, x.StreamUrl, x.AddedAt }), tx);
        await c.ExecuteAsync("""
            INSERT INTO series(providerId,categoryId,remoteId,name,poster,year,rating,addedAt)
            VALUES(@ProviderId,(SELECT id FROM category WHERE providerId=@ProviderId AND kind=@Kind AND remoteId=@CategoryRemoteId),@RemoteId,@Name,@Poster,@Year,@Rating,@AddedAt)
            ON CONFLICT(providerId,remoteId) DO UPDATE SET categoryId=excluded.categoryId, name=excluded.name, poster=excluded.poster,
              year=excluded.year, rating=excluded.rating, addedAt=excluded.addedAt
            """, series.DistinctBy(x => x.RemoteId).Select(x => new { ProviderId = providerId, Kind = (int)Kind.Series, x.CategoryRemoteId, x.RemoteId, x.Name, x.Poster, x.Year, x.Rating, x.AddedAt }), tx);
        await tx.CommitAsync(ct);
    }

    /// <summary>Removes everything of one kind that a playlist gave (its categories too), when that kind is switched off for it.</summary>
    public async Task ClearKindAsync(long providerId, Kind kind, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
        var table = kind switch { Kind.Live => "channel", Kind.Movie => "movie", _ => "series" };
        await c.ExecuteAsync($"DELETE FROM {table} WHERE providerId=@providerId", new { providerId }, tx);
        await c.ExecuteAsync("DELETE FROM category WHERE providerId=@providerId AND kind=@k", new { providerId, k = (int)kind }, tx);
        await tx.CommitAsync(ct);
    }

    // ---------- video files that were Live TV ----------

    private sealed class LiveMarks
    {
        public string StreamUrl { get; set; } = ""; public bool Locked { get; set; } public long? AddedAt { get; set; } public int SortOrder { get; set; }
        public bool Hidden { get; set; } public bool Pinned { get; set; } public bool GroupLocked { get; set; } public string? CustomName { get; set; }
    }

    private sealed record MovedEntry(Kind Kind, string Item, string? Group, bool NewGroup, LiveMarks Was);

    /// <summary>
    /// Earlier versions listed an M3U playlist's video files as Live TV. These are the channels that this download turns
    /// into films and episodes, with what was marked on them. Once they have moved there is nothing left to find.
    /// </summary>
    private static async Task<List<MovedEntry>> MovedFromLiveAsync(SqliteConnection c, SqliteTransaction tx, long providerId, CatalogueData data)
    {
        var lands = new Dictionary<string, (Kind Kind, string Item, string? Group)>();
        if (data.Kinds.Contains(Kind.Movie))
            foreach (var m in data.Movies)
                if (!string.IsNullOrEmpty(m.StreamUrl)) lands[m.StreamUrl] = (Kind.Movie, m.RemoteId, m.CategoryRemoteId);
        if (data.Kinds.Contains(Kind.Series) && data.Episodes.Count > 0)
        {
            var groups = data.Series.DistinctBy(x => x.RemoteId).ToDictionary(x => x.RemoteId, x => x.CategoryRemoteId);
            foreach (var (show, episodes) in data.Episodes)
                foreach (var e in episodes)
                    if (!string.IsNullOrEmpty(e.StreamUrl) && groups.TryGetValue(show, out var group)) lands[e.StreamUrl] = (Kind.Series, show, group);
        }
        foreach (var channel in data.Channels) lands.Remove(channel.StreamUrl); // still on Live TV
        var found = new List<MovedEntry>();
        if (lands.Count == 0) return found;

        var there = (await c.QueryAsync<(long Kind, string RemoteId)>("SELECT kind, remoteId FROM category WHERE providerId=@providerId", new { providerId }, tx))
            .Select(x => ((Kind)x.Kind, x.RemoteId)).ToHashSet();
        var channels = await c.QueryAsync<LiveMarks>("""
            SELECT ch.streamUrl AS StreamUrl, ch.parentalLock AS Locked, f.addedAt AS AddedAt, COALESCE(f.sortOrder,0) AS SortOrder,
              COALESCE(g.hidden,0) AS Hidden, COALESCE(g.pinned,0) AS Pinned, COALESCE(g.parentalLock,0) AS GroupLocked, g.customName AS CustomName
            FROM channel ch LEFT JOIN favourite f ON f.providerId=ch.providerId AND f.kind=@live AND f.itemId=ch.id
              LEFT JOIN category g ON g.id=ch.categoryId
            WHERE ch.providerId=@providerId
            """, new { providerId, live = (int)Kind.Live }, tx);
        foreach (var was in channels)
            if (lands.TryGetValue(was.StreamUrl, out var to))
                found.Add(new MovedEntry(to.Kind, to.Item, to.Group, to.Group != null && !there.Contains((to.Kind, to.Group)), was));
        return found;
    }

    /// <summary>
    /// A group made by the move takes what its Live TV group had. A film or show has no PIN lock of its own, so a locked
    /// entry locks the group it lands in: nothing locked comes into view. (Films have no hidden mark of their own either.)
    /// </summary>
    private static async Task CarryFromLiveAsync(SqliteConnection c, SqliteTransaction tx, long providerId, List<MovedEntry> moved)
    {
        foreach (var g in moved.Where(x => x.Group != null).GroupBy(x => (x.Kind, x.Group)))
        {
            var args = new { providerId, kind = (int)g.Key.Kind, group = g.Key.Group, g.First().Was.Hidden, g.First().Was.Pinned, g.First().Was.CustomName };
            if (g.First().NewGroup)
                await c.ExecuteAsync("UPDATE category SET hidden=@Hidden, pinned=@Pinned, customName=@CustomName WHERE providerId=@providerId AND kind=@kind AND remoteId=@group", args, tx);
            if (g.Any(x => x.Was.Locked || x.Was.GroupLocked))
                await c.ExecuteAsync("UPDATE category SET parentalLock=1 WHERE providerId=@providerId AND kind=@kind AND remoteId=@group", args, tx);
        }
        foreach (var x in moved.Where(x => x.Was.AddedAt != null).OrderBy(x => x.Was.SortOrder))
            await c.ExecuteAsync($"""
                INSERT OR IGNORE INTO favourite(providerId,kind,itemId,addedAt,sortOrder)
                SELECT providerId, @kind, id, @AddedAt, @SortOrder FROM {(x.Kind == Kind.Movie ? "movie" : "series")} WHERE providerId=@providerId AND remoteId=@item
                """, new { providerId, kind = (int)x.Kind, item = x.Item, x.Was.AddedAt, x.Was.SortOrder }, tx);
    }

    private static async Task DeleteMissing(SqliteConnection c, SqliteTransaction tx, string table, long providerId, IEnumerable<string> keep, string? extra = null)
    {
        await c.ExecuteAsync("CREATE TEMP TABLE IF NOT EXISTS keep_ids(remoteId TEXT PRIMARY KEY) WITHOUT ROWID; DELETE FROM keep_ids;", transaction: tx);
        await c.ExecuteAsync("INSERT OR IGNORE INTO keep_ids(remoteId) VALUES(@r)", keep.Select(r => new { r }), tx);
        var where = $"providerId=@providerId AND remoteId NOT IN (SELECT remoteId FROM keep_ids)" + (extra != null ? $" AND {extra}" : "");
        await c.ExecuteAsync($"DELETE FROM {table} WHERE {where}", new { providerId }, tx);
    }

    // ---------- categories ----------

    public async Task<List<Category>> GetCategoriesAsync(long? providerId, Kind kind, bool includeHidden = false, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        // Films and series run to hundreds of thousands and have no index on the category alone, so they are
        // counted once and matched up; counting category by category read the whole table each time.
        var (count, join) = kind == Kind.Live
            ? ("(SELECT COUNT(*) FROM channel x WHERE x.categoryId=c.id AND x.mergedInto IS NULL AND (@all=1 OR x.hidden=0))", "")
            : ("COALESCE(n.titles,0)", $"LEFT JOIN (SELECT categoryId, COUNT(*) AS titles FROM {(kind == Kind.Movie ? "movie" : "series")} WHERE hidden=0 GROUP BY categoryId) n ON n.categoryId=c.id");
        var rows = await c.QueryAsync<Category>($"""
            SELECT c.*, {count} AS Count FROM category c JOIN provider p ON p.id=c.providerId {join}
            WHERE c.kind=@kind AND p.enabled=1 AND (@pid IS NULL OR c.providerId=@pid) AND (@all=1 OR c.hidden=0)
              AND (@noAdult=0 OR NOT {AdultFilter.Category("c.name")})
            ORDER BY c.pinned DESC, c.providerId, c.userOrder IS NULL, c.userOrder, c.sortOrder, c.name
            """, new { kind = (int)kind, pid = providerId, all = includeHidden ? 1 : 0, noAdult = NoAdult });
        return rows.Where(r => includeHidden || r.Count > 0).ToList();
    }

    public async Task UpdateCategoryAsync(long id, bool? hidden = null, bool? pinned = null, bool? parentalLock = null, SortBy? sortBy = null, int? sortOrder = null)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("""
            UPDATE category SET hidden=COALESCE(@hidden,hidden), pinned=COALESCE(@pinned,pinned), parentalLock=COALESCE(@lock,parentalLock),
              sortBy=COALESCE(@sortBy,sortBy), sortOrder=COALESCE(@sortOrder,sortOrder) WHERE id=@id
            """, new { id, hidden, pinned, @lock = parentalLock, sortBy = (int?)sortBy, sortOrder });
    }

    /// <summary>Gives a category your own name; an empty one goes back to the playlist's.</summary>
    public async Task RenameCategoryAsync(long id, string? name)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("UPDATE category SET customName=@name WHERE id=@id", new { id, name = string.IsNullOrWhiteSpace(name) ? null : name.Trim() });
    }

    /// <summary>Switches several categories off or on in one write.</summary>
    public async Task SetCategoriesHiddenAsync(IReadOnlyCollection<long> ids, bool hidden)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        await c.ExecuteAsync("UPDATE category SET hidden=@hidden WHERE id=@id", ids.Select(id => new { id, hidden }), tx);
        await tx.CommitAsync();
    }

    /// <summary>Puts categories in this order, for good. Any the provider adds later come after them.</summary>
    public async Task SetCategoryOrderAsync(IReadOnlyList<long> orderedIds)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        await c.ExecuteAsync("UPDATE category SET userOrder=@o WHERE id=@id", orderedIds.Select((id, o) => new { id, o }), tx);
        await tx.CommitAsync();
    }

    // ---------- channels ----------

    public async Task<List<Channel>> GetChannelsAsync(long categoryId, bool includeHidden = false, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        return await MergedCatchUp.LendAsync(c, await c.QueryAsync<Channel>(
            "SELECT * FROM channel WHERE categoryId=@categoryId AND mergedInto IS NULL AND (@all=1 OR hidden=0) ORDER BY COALESCE(customNumber,number,2147483647), id",
            new { categoryId, all = includeHidden ? 1 : 0 }));
    }

    public async Task<List<Channel>> GetAllChannelsAsync(long? providerId = null, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        return await MergedCatchUp.LendAsync(c, await c.QueryAsync<Channel>(
            "SELECT ch.* FROM channel ch JOIN provider p ON p.id=ch.providerId WHERE p.enabled=1 AND (@pid IS NULL OR ch.providerId=@pid)", new { pid = providerId }));
    }

    public async Task<Channel?> GetChannelAsync(long id)
    {
        await using var c = await _db.OpenAsync();
        var found = await c.QuerySingleOrDefaultAsync<Channel>("SELECT * FROM channel WHERE id=@id", new { id });
        return found == null ? null : (await MergedCatchUp.LendAsync(c, new[] { found }))[0];
    }

    /// <summary>The channel whose catch-up [ch] plays: its own, or for a merged channel the copy with the longest archive.</summary>
    public async Task<Channel> CatchUpSourceAsync(Channel ch)
    {
        await using var c = await _db.OpenAsync();
        var own = await c.QuerySingleOrDefaultAsync<Channel>("SELECT * FROM channel WHERE id=@Id", new { ch.Id }); // as saved: nothing lent
        if (own == null || own.HasCatchUp || !own.MergeHead) return own ?? ch;
        return (await c.QueryAsync<Channel>("SELECT * FROM channel WHERE mergedInto=@Id ORDER BY COALESCE(archiveDays, 7) DESC, id", new { own.Id }))
            .FirstOrDefault(m => m.HasCatchUp) ?? own;
    }

    /// <summary>Sources merged into a head channel, best quality first (the head plays first, then these as fallbacks).</summary>
    public async Task<List<Channel>> GetMergeSourcesAsync(long headId)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Channel>("SELECT * FROM channel WHERE mergedInto=@headId", new { headId })).ToList();
    }

    public async Task UpdateChannelAsync(Channel ch)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("""
            UPDATE channel SET customName=@CustomName, customLogo=@CustomLogo, customNumber=@CustomNumber, hidden=@Hidden,
              epgOffsetMinutes=@EpgOffsetMinutes, sortOrder=@SortOrder, parentalLock=@ParentalLock, builtinLogo=@BuiltinLogo, epgLogo=@EpgLogo
            WHERE id=@Id
            """, ch);
    }

    public async Task SetMergesAsync(long providerId, IEnumerable<(long Member, long Head)> merges)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        await c.ExecuteAsync("UPDATE channel SET mergedInto=NULL, mergeHead=0 WHERE providerId=@providerId", new { providerId }, tx);
        var list = merges.ToList();
        await c.ExecuteAsync("UPDATE channel SET mergedInto=@Head WHERE id=@Member", list.Select(m => new { m.Member, m.Head }), tx);
        await c.ExecuteAsync("UPDATE channel SET mergeHead=1 WHERE id=@Head", list.Select(m => new { m.Head }).Distinct(), tx);
        await tx.CommitAsync();
    }

    public async Task SetChannelOrderAsync(IReadOnlyList<long> orderedIds)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        await c.ExecuteAsync("UPDATE channel SET sortOrder=@o WHERE id=@id", orderedIds.Select((id, o) => new { id, o }), tx);
        await tx.CommitAsync();
    }

    // ---------- movies and series ----------

    private static string Order(VodSortKey s) => s switch
    {
        VodSortKey.Az => "name COLLATE NOCASE",
        VodSortKey.Added => "addedAt DESC",
        VodSortKey.Rating => "CAST(rating AS REAL) DESC, name COLLATE NOCASE",
        // The year of release, or failing that the one in the title, as in "Name (2025)".
        VodSortKey.Year => """
            COALESCE(NULLIF(year, 0), CASE WHEN instr(name, '(20') > 0 THEN CAST(substr(name, instr(name, '(20') + 1, 4) AS INTEGER)
                                            WHEN instr(name, '(19') > 0 THEN CAST(substr(name, instr(name, '(19') + 1, 4) AS INTEGER) END) DESC, addedAt DESC
            """,
        _ => "id",
    };

    public enum VodSortKey { Playlist, Az, Added, Rating, Year }

    // "All" leaves out what is in a hidden category; asked for by name, a category still gives what is in it.
    // A title hidden on its own is in no list but Hidden.
    private const string NotHidden = "hidden=0 AND (@cat IS NOT NULL OR categoryId IS NULL OR categoryId NOT IN (SELECT id FROM category WHERE hidden=1))";
    private static readonly string NotAdult = $"(@noAdult=0 OR (NOT {AdultFilter.Title("name")} AND (categoryId IS NULL OR categoryId NOT IN (SELECT id FROM category WHERE {AdultFilter.Category("name")}))))";

    /// <summary>A name typed in a search box as a LIKE pattern (anywhere in the name), or null for no filter.</summary>
    private static string? NameLike(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    public async Task<List<Movie>> GetMoviesAsync(long? categoryId, long? providerId, VodSortKey sort, int limit = 5000, string? name = null)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Movie>($"""
            SELECT * FROM movie
            WHERE providerId IN (SELECT id FROM provider WHERE enabled=1) AND (@cat IS NULL OR categoryId=@cat) AND (@pid IS NULL OR providerId=@pid)
              AND (@name IS NULL OR name LIKE @name ESCAPE '\')
              AND {NotHidden}
              AND {NotAdult}
            ORDER BY {Order(sort)} LIMIT @limit
            """, new { cat = categoryId, pid = providerId, limit, noAdult = NoAdult, name = NameLike(name) })).ToList();
    }

    public async Task<List<Series>> GetSeriesAsync(long? categoryId, long? providerId, VodSortKey sort, int limit = 5000, string? name = null)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Series>($"""
            SELECT * FROM series
            WHERE providerId IN (SELECT id FROM provider WHERE enabled=1) AND (@cat IS NULL OR categoryId=@cat) AND (@pid IS NULL OR providerId=@pid)
              AND (@name IS NULL OR name LIKE @name ESCAPE '\')
              AND {NotHidden}
              AND {NotAdult}
            ORDER BY {Order(sort)} LIMIT @limit
            """, new { cat = categoryId, pid = providerId, limit, noAdult = NoAdult, name = NameLike(name) })).ToList();
    }

    // ---------- titles hidden one by one ----------

    public async Task SetTitleHiddenAsync(Kind kind, long id, bool hidden)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync($"UPDATE {(kind == Kind.Movie ? "movie" : "series")} SET hidden=@hidden WHERE id=@id", new { id, hidden });
    }

    public Task<List<Movie>> GetHiddenMoviesAsync(long? providerId) => HiddenAsync<Movie>("movie", providerId);

    public Task<List<Series>> GetHiddenSeriesAsync(long? providerId) => HiddenAsync<Series>("series", providerId);

    private async Task<List<T>> HiddenAsync<T>(string table, long? providerId)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<T>($"""
            SELECT * FROM {table}
            WHERE hidden=1 AND providerId IN (SELECT id FROM provider WHERE enabled=1) AND (@pid IS NULL OR providerId=@pid) AND {NotAdult}
            ORDER BY name COLLATE NOCASE
            """, new { pid = providerId, noAdult = NoAdult })).ToList();
    }

    public async Task<Movie?> GetMovieAsync(long id)
    {
        await using var c = await _db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<Movie>("SELECT * FROM movie WHERE id=@id", new { id });
    }

    public async Task<Series?> GetSeriesByIdAsync(long id)
    {
        await using var c = await _db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<Series>("SELECT * FROM series WHERE id=@id", new { id });
    }

    public async Task SaveMovieDetailAsync(Movie m)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("""UPDATE movie SET backdrop=@Backdrop, plot=@Plot, genre=@Genre, director=@Director, "cast"=@Cast, durationSecs=@DurationSecs, poster=COALESCE(poster,@Poster), year=COALESCE(year,@Year) WHERE id=@Id""", m);
    }

    private static async Task SaveEpisodesAsync(SqliteConnection c, SqliteTransaction tx, long providerId, Dictionary<string, List<Episode>> episodes)
    {
        var ids = (await c.QueryAsync<(string RemoteId, long Id)>("SELECT remoteId, id FROM series WHERE providerId=@providerId", new { providerId }, tx))
            .ToDictionary(x => x.RemoteId, x => x.Id);
        // Earlier versions saved every episode as a series of its own, known by its address: a favourite on one moves to its show.
        var starred = (await c.QueryAsync<(long ItemId, string RemoteId)>(
            "SELECT f.itemId, s.remoteId FROM favourite f JOIN series s ON s.id=f.itemId WHERE f.providerId=@providerId AND f.kind=@kind",
            new { providerId, kind = (int)Kind.Series }, tx)).ToList();
        if (starred.Count > 0)
        {
            var showOf = episodes.SelectMany(x => x.Value.Select(e => (Url: e.StreamUrl, Show: x.Key))).GroupBy(x => x.Url).ToDictionary(g => g.Key!, g => g.First().Show);
            foreach (var (itemId, remoteId) in starred)
                if (showOf.TryGetValue(remoteId, out var show) && ids.TryGetValue(show, out var to))
                    await c.ExecuteAsync("UPDATE OR IGNORE favourite SET itemId=@to WHERE providerId=@providerId AND kind=@kind AND itemId=@itemId",
                        new { to, providerId, kind = (int)Kind.Series, itemId }, tx);
        }
        foreach (var (show, list) in episodes)
        {
            if (!ids.TryGetValue(show, out var seriesId)) continue;
            await c.ExecuteAsync("DELETE FROM episode WHERE seriesId=@seriesId", new { seriesId }, tx);
            await c.ExecuteAsync("""
                INSERT INTO episode(seriesId,remoteId,season,number,title,plot,thumb,durationSecs,streamUrl)
                VALUES(@SeriesId,@RemoteId,@Season,@Number,@Title,@Plot,@Thumb,@DurationSecs,@StreamUrl)
                """, list.Select(e => new { SeriesId = seriesId, e.RemoteId, e.Season, e.Number, e.Title, e.Plot, e.Thumb, e.DurationSecs, e.StreamUrl }), tx);
        }
    }

    public async Task SaveSeriesDetailAsync(Series s, IReadOnlyList<Episode> episodes)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        await c.ExecuteAsync("UPDATE series SET backdrop=@Backdrop, plot=@Plot, genre=@Genre, poster=COALESCE(poster,@Poster) WHERE id=@Id", s, tx);
        await c.ExecuteAsync("DELETE FROM episode WHERE seriesId=@id", new { id = s.Id }, tx);
        await c.ExecuteAsync("""
            INSERT INTO episode(seriesId,remoteId,season,number,title,plot,thumb,durationSecs,streamUrl)
            VALUES(@SeriesId,@RemoteId,@Season,@Number,@Title,@Plot,@Thumb,@DurationSecs,@StreamUrl)
            """, episodes.Select(e => new { SeriesId = s.Id, e.RemoteId, e.Season, e.Number, e.Title, e.Plot, e.Thumb, e.DurationSecs, e.StreamUrl }), tx);
        await tx.CommitAsync();
    }

    public async Task<List<Episode>> GetEpisodesAsync(long seriesId)
    {
        await using var c = await _db.OpenAsync();
        return (await c.QueryAsync<Episode>("SELECT * FROM episode WHERE seriesId=@seriesId ORDER BY season, number", new { seriesId })).ToList();
    }
}
