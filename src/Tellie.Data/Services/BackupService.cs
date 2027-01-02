using Dapper;
using Tellie.Core.Backup;
using Tellie.Core.Models;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Microsoft.Data.Sqlite;

namespace Tellie.Data.Services;

/// <summary>
/// Builds and restores the backup file. Restoring is two steps because user data refers to channels that only exist
/// after the playlist has been loaded: <see cref="CreateProviderAsync"/>, sync, then <see cref="ApplyUserDataAsync"/>.
/// </summary>
public sealed class BackupService
{
    private readonly Database _db;
    private readonly ProviderRepository _providers;
    private readonly SettingsStore _settings;

    public BackupService(Database db, ProviderRepository providers, SettingsStore settings) { _db = db; _providers = providers; _settings = settings; }

    public async Task<BackupFile> BuildAsync(CancellationToken ct = default, bool includeLogins = false) => await BuildAsync(await _providers.ListAsync(ct), ct, includeLogins: includeLogins);

    /// <summary>The backup of exactly these playlists, in this order (sync pairs each with its login by position).</summary>
    public async Task<BackupFile> BuildAsync(IReadOnlyList<Provider> providers, CancellationToken ct = default, bool forAndroid = false, bool includeLogins = false)
    {
        var file = new BackupFile { Settings = _settings.Current.Clone() };
        await using var c = await _db.OpenAsync(ct);
        // Other playlists' channels are filled in once every playlist is here: each is named as this file has that playlist.
        var made = new Dictionary<long, (BPlaylist Playlist, Func<string, string> Hide)>();
        var others = new List<(BPlaylist In, int Group, int At, long Provider, string Channel)>();
        var included = providers.Select(p => p.Id).ToHashSet();
        foreach (var p in providers)
        {
            var b = new BPlaylist
            {
                Name = p.Name, Type = p.Type.ToString(), UserAgent = p.UserAgent, StreamFormat = p.StreamFormat.ToString(),
                NameStrip = p.NameStrip, CategoryStrip = p.CategoryStrip, ContentOff = p.ContentOff, Enabled = p.Enabled, MergeOn = p.MergeOn, AllowSelfSigned = p.AllowSelfSigned,
                CatchUpOffsetMinutes = p.CatchUpOffsetMinutes, HideNewCategories = p.HideNewCategories,
                // Xtream: the server address only. M3U: the address with username=/password= replaced by tokens.
                Url = p.Type == ProviderType.Xtream ? Tellie.Core.Xtream.XtreamClient.NormaliseBase(p.Url) : UrlLogin.Strip(p.Url),
            };
            var id = new { id = p.Id };
            b.EpgSources = (await c.QueryAsync<EpgRow>(
                "SELECT url AS Url, name AS Name, priority AS Priority, offsetMinutes AS OffsetMinutes FROM epg_source WHERE providerId=@id AND origin='USER'", id))
                .Select(x => new BEpgSource(UrlLogin.Strip(x.Url), x.Name, x.Priority, x.OffsetMinutes)).ToList();
            b.Categories = (await c.QueryAsync<CatRow>(
                "SELECT kind AS Kind, remoteId AS RemoteId, hidden AS Hidden, sortOrder AS SortOrder, pinned AS Pinned, sortBy AS SortBy, parentalLock AS ParentalLock, userOrder AS UserOrder, customName AS CustomName FROM category WHERE providerId=@id ORDER BY kind, userOrder IS NULL, userOrder, sortOrder, name", id))
                // Another box gets every category, so that what was undone here is undone there, numbered as they are shown here.
                .Where(x => forAndroid || x.Hidden || x.Pinned || x.ParentalLock || x.SortBy != 0 || x.UserOrder != null || x.CustomName != null)
                .GroupBy(x => x.Kind)
                .SelectMany(g => g.Select((x, i) => new BCategory(((Kind)x.Kind).ToString(), x.RemoteId, x.Hidden, forAndroid ? i : x.SortOrder, x.Pinned, ((SortBy)x.SortBy).ToString(), x.ParentalLock, x.UserOrder, x.CustomName)))
                .ToList();
            foreach (var g in await c.QueryAsync<CustomGroup>("SELECT * FROM custom_group WHERE providerId=@id ORDER BY sortOrder", id))
            {
                var members = (await c.QueryAsync<(long Provider, string Channel)>("SELECT ch.providerId, ch.remoteId FROM custom_group_channel m JOIN channel ch ON ch.id=m.channelId WHERE m.groupId=@g ORDER BY m.sortOrder", new { g = g.Id }))
                    .Where(m => included.Contains(m.Provider)).ToList();
                others.AddRange(members.Select((m, at) => (In: b, Group: b.Groups.Count, At: at, m.Provider, m.Channel)).Where(m => m.Provider != p.Id));
                b.Groups.Add(new BGroup(g.Name, g.SortOrder, members.Where(m => m.Provider == p.Id).Select(m => m.Channel).ToList(), g.Placement.ToString(), g.SortBy.ToString()));
            }
            b.Favourites.AddRange((await c.QueryAsync<FavRow>("""
                SELECT f.kind AS Kind, COALESCE(ch.remoteId, m.remoteId, s.remoteId) AS RemoteId
                FROM favourite f LEFT JOIN channel ch ON f.kind=0 AND ch.id=f.itemId LEFT JOIN movie m ON f.kind=1 AND m.id=f.itemId LEFT JOIN series s ON f.kind=2 AND s.id=f.itemId
                WHERE f.providerId=@id AND COALESCE(ch.remoteId, m.remoteId, s.remoteId) IS NOT NULL
                ORDER BY f.sortOrder
                """, id)).Select(x => new BFavourite(((Kind)x.Kind).ToString(), x.RemoteId)));
            b.Progress.AddRange((await c.QueryAsync<ProgRow>("""
                SELECT p.kind AS Kind, COALESCE(m.remoteId, s.remoteId) AS RemoteId, p.episode AS Episode,
                  p.positionMs AS PositionMs, p.durationMs AS DurationMs, p.updatedAt AS UpdatedAt, p.completed AS Completed
                FROM progress p LEFT JOIN movie m ON p.kind=1 AND m.id=p.itemId LEFT JOIN series s ON p.kind=2 AND s.id=p.itemId
                WHERE p.providerId=@id AND COALESCE(m.remoteId, s.remoteId) IS NOT NULL
                """, id)).Select(x => new BProgress(((Kind)x.Kind).ToString(), x.RemoteId, x.Episode, x.PositionMs, x.DurationMs, x.UpdatedAt, x.Completed)));
            b.HiddenChannels = (await c.QueryAsync<string>("SELECT remoteId FROM channel WHERE providerId=@id AND hidden=1", id)).ToList();
            b.HiddenTitles = (await c.QueryAsync<FavRow>("""
                SELECT 1 AS Kind, remoteId AS RemoteId FROM movie WHERE providerId=@id AND hidden=1
                UNION ALL SELECT 2, remoteId FROM series WHERE providerId=@id AND hidden=1
                """, id)).Select(x => new BTitle(((Kind)x.Kind).ToString(), x.RemoteId)).ToList();
            b.LockedChannels = (await c.QueryAsync<string>("SELECT remoteId FROM channel WHERE providerId=@id AND parentalLock=1", id)).ToList();
            b.ChannelNumbers = (await c.QueryAsync<NumRow>("SELECT remoteId AS Channel, customNumber AS Number FROM channel WHERE providerId=@id AND customNumber IS NOT NULL", id))
                .Select(x => new BChannelNumber(x.Channel, x.Number)).ToList();
            b.ChannelEdits = (await c.QueryAsync<EditRow>(
                "SELECT remoteId AS RemoteId, customName AS Name, epgOffsetMinutes AS Off, customLogo AS Logo FROM channel WHERE providerId=@id AND (customName IS NOT NULL OR epgOffsetMinutes IS NOT NULL OR customLogo IS NOT NULL)", id))
                // a logo that is a file on this PC cannot travel; only web addresses are kept
                .Select(x => new BChannelEdit(x.RemoteId, x.Name, x.Off, x.Logo != null && x.Logo.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? x.Logo : null)).ToList();
            foreach (var grp in (await c.QueryAsync<(string Cat, string Ch)>("""
                SELECT cat.remoteId AS Cat, ch.remoteId AS Ch FROM channel ch JOIN category cat ON cat.id=ch.categoryId
                WHERE ch.providerId=@id AND ch.sortOrder IS NOT NULL AND cat.sortBy=2 ORDER BY cat.remoteId, ch.sortOrder
                """, id)).GroupBy(x => x.Cat))
                b.ChannelOrder.Add(new BChannelOrder(grp.Key, grp.Select(x => x.Ch).ToList()));
            Func<string, string> hide = x => x;
            if (p.Type == ProviderType.M3u)
            {
                // Ids here can be addresses with the login in them, which no backup may hold. Android knows a channel by its address only.
                var (user, pass) = UrlLogin.Of(p.Url);
                var address = forAndroid ? await AddressesAsync(c, p.Id) : new();
                hide = x => UrlLogin.HideIn(address.GetValueOrDefault(x, x), user, pass);
                b.MapIds(hide, x => UrlLogin.HideIn(forAndroid && !x.StartsWith("series:") ? x.Split('|')[0] : x, user, pass)); // a show's name may hold a "|"
            }
            if (includeLogins)
            {
                // An M3U's login lives inside its address.
                var (user, pass) = p.Type == ProviderType.M3u ? UrlLogin.Of(p.Url) : (p.Username, p.Password);
                b.Username = string.IsNullOrEmpty(user) ? null : user;
                b.Password = string.IsNullOrEmpty(pass) ? null : pass;
            }
            file.Playlists.Add(b);
            made[p.Id] = (b, hide);
        }
        foreach (var o in others)
        {
            var (from, hidden) = made[o.Provider];
            var g = o.In.Groups[o.Group];
            var list = g.Others ?? new List<BOtherChannel>();
            list.Add(new BOtherChannel(o.At, from.Type, from.Url, from.Name, hidden(o.Channel)));
            o.In.Groups[o.Group] = g with { Others = list };
        }
        foreach (var r in await c.QueryAsync<(string Prov, string? ChRid, string ChName, string Title, long S, long E)>("""
            SELECT p.name AS Prov, ch.remoteId AS ChRid, r.channelName AS ChName, r.title AS Title, r.scheduledStart AS S, r.scheduledEnd AS E
            FROM recording r JOIN provider p ON p.id=r.providerId LEFT JOIN channel ch ON ch.id=r.channelId WHERE r.status=0
            """))
        {
            var (user, pass) = UrlLogin.Of(providers.FirstOrDefault(p => p.Name == r.Prov && p.Type == ProviderType.M3u)?.Url ?? "");
            file.Schedules.Add(new BRecordingSchedule(r.Prov, UrlLogin.HideIn(r.ChRid ?? "", user, pass), r.ChName, r.Title, r.S, r.E));
        }
        return file;
    }

    /// <summary>A channel id as a backup holds it, turned into the one this playlist uses.</summary>
    private static async Task<Func<string, string>> ChannelHereAsync(SqliteConnection c, Provider p)
    {
        if (p.Type != ProviderType.M3u) return x => x;
        var (user, pass) = UrlLogin.Of(p.Url);
        var here = await AddressesAsync(c, p.Id);
        var byAddress = here.GroupBy(x => x.Value).ToDictionary(g => g.Key, g => g.First().Key);
        return x => { var id = UrlLogin.ShowIn(x, user, pass); return here.ContainsKey(id) ? id : byAddress.GetValueOrDefault(id, id); };
    }

    /// <summary>
    /// Step 3, once every playlist has had step 2: the categories that hold other playlists' channels get them, in their places.
    /// <paramref name="restored"/> is the same playlist objects step 2 was given, each with its id here.
    /// </summary>
    public async Task ApplyOtherPlaylistsAsync(IReadOnlyList<(BPlaylist Playlist, long Id)> restored, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        var here = new Dictionary<long, Func<string, string>>();
        Task<long?> ChannelAsync(long providerId, string remoteId) =>
            c.ExecuteScalarAsync<long?>("SELECT id FROM channel WHERE providerId=@providerId AND remoteId=@remoteId", new { providerId, remoteId });
        async Task<long?> OtherAsync(BOtherChannel o)
        {
            var from = restored.FirstOrDefault(x => x.Playlist.Type == o.Type && x.Playlist.Url == o.Url && x.Playlist.Name == o.Playlist);
            if (from.Playlist == null || await _providers.GetAsync(from.Id, ct) is not { } p) return null; // not restored
            if (!here.TryGetValue(p.Id, out var id)) here[p.Id] = id = await ChannelHereAsync(c, p);
            return await ChannelAsync(p.Id, id(o.Channel));
        }

        foreach (var (b, providerId) in restored)
            foreach (var g in b.Groups.Where(g => g.Others is { Count: > 0 }))
            {
                var gid = await c.ExecuteScalarAsync<long?>("SELECT id FROM custom_group WHERE providerId=@providerId AND name=@n ORDER BY sortOrder<>@so LIMIT 1",
                    new { providerId, n = g.Name, so = g.SortOrder });
                if (gid == null) continue;
                var members = g.Channels.Select(r => (Own: (string?)r, Other: (BOtherChannel?)null)).ToList();
                foreach (var o in g.Others!.OrderBy(o => o.At)) members.Insert(Math.Clamp(o.At, 0, members.Count), (null, o));
                var order = 0;
                foreach (var m in members)
                {
                    var channel = m.Other == null ? await ChannelAsync(providerId, m.Own!) : await OtherAsync(m.Other);
                    if (channel == null) continue;
                    await c.ExecuteAsync("INSERT INTO custom_group_channel(groupId,channelId,sortOrder) VALUES(@gid,@channel,@order) ON CONFLICT(groupId,channelId) DO UPDATE SET sortOrder=excluded.sortOrder",
                        new { gid, channel, order = order++ });
                }
            }
    }

    /// <summary>
    /// This list's channels by the id used here, each with the id Android gives it: its address (without any "|Header=" ending), and
    /// "address#in=category" for the same address listed again in another category.
    /// </summary>
    private static async Task<Dictionary<string, string>> AddressesAsync(SqliteConnection c, long providerId)
    {
        var rows = await c.QueryAsync<(string Id, string Url, string? Group)>("""
            SELECT ch.remoteId, ch.streamUrl, cat.remoteId FROM channel ch LEFT JOIN category cat ON cat.id=ch.categoryId
            WHERE ch.providerId=@providerId ORDER BY ch.id
            """, new { providerId });
        var first = new Dictionary<string, string?>(StringComparer.Ordinal); // address -> the category that has the plain one
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, url, group) in rows)
        {
            var address = url.Split('|')[0];
            var named = id.IndexOf("#in=", StringComparison.Ordinal);
            if (named >= 0) { ids[id] = address + id[named..]; continue; }
            if (!first.TryGetValue(address, out var plain)) first[address] = plain = group;
            ids[id] = plain == group ? address : $"{address}#in={(group == "Uncategorised" ? "" : group)}";
        }
        return ids;
    }

    // Plain classes with setters: Dapper maps them whatever type SQLite infers for expression columns.
    private sealed class EpgRow { public string Url { get; set; } = ""; public string? Name { get; set; } public int Priority { get; set; } public int OffsetMinutes { get; set; } }
    private sealed class CatRow { public int Kind { get; set; } public string RemoteId { get; set; } = ""; public bool Hidden { get; set; } public int SortOrder { get; set; } public bool Pinned { get; set; } public int SortBy { get; set; } public bool ParentalLock { get; set; } public int? UserOrder { get; set; } public string? CustomName { get; set; } }
    private sealed class FavRow { public int Kind { get; set; } public string RemoteId { get; set; } = ""; }
    private sealed class ProgRow { public int Kind { get; set; } public string RemoteId { get; set; } = ""; public string Episode { get; set; } = ""; public long PositionMs { get; set; } public long DurationMs { get; set; } public long UpdatedAt { get; set; } public bool Completed { get; set; } }
    private sealed class NumRow { public string Channel { get; set; } = ""; public int Number { get; set; } }
    private sealed class EditRow { public string RemoteId { get; set; } = ""; public string? Name { get; set; } public int? Off { get; set; } public string? Logo { get; set; } }

    public async Task SaveToFileAsync(string path, CancellationToken ct = default, bool includeLogins = false)
    {
        var json = BackupFile.Encode(await BuildAsync(ct, includeLogins));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, json, ct);
    }

    /// <summary>Writes the backup in the Android app's format: playlists only, logins only when asked for, and the Android box keeps its own settings. Returns the playlists that cannot go (Jellyfin, Emby).</summary>
    public async Task<List<string>> SaveForAndroidAsync(string path, CancellationToken ct = default, bool includeLogins = false)
    {
        var skipped = new List<string>();
        var json = Tellie.Core.Sync.SyncConverter.ToAndroidBackupJson(await BuildAsync(await _providers.ListAsync(ct), ct, forAndroid: true, includeLogins), skipped);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await File.WriteAllTextAsync(path, json, ct);
        return skipped;
    }

    /// <summary>Step 1 of a restore: the playlist row, with the login the user typed (Xtream) or filled into the address (M3U).</summary>
    public async Task<long> CreateProviderAsync(BPlaylist b, string? username, string? password, CancellationToken ct = default)
    {
        var type = Enum.TryParse<ProviderType>(b.Type, out var t) ? t : ProviderType.M3u;
        var url = b.Url;
        if (type == ProviderType.M3u && UrlLogin.HasTokens(url)) url = UrlLogin.Fill(url, username ?? "", password ?? "");
        var p = new Provider
        {
            Name = b.Name, Type = type, Url = url, Username = type is not (ProviderType.M3u or ProviderType.Dispatcharr) ? username : null, Password = type is ProviderType.Xtream or ProviderType.Jellyfin or ProviderType.Emby or ProviderType.Dispatcharr ? password : null,
            UserAgent = b.UserAgent, StreamFormat = Enum.TryParse<StreamFormat>(b.StreamFormat, out var f) ? f : StreamFormat.Ts,
            NameStrip = b.NameStrip, CategoryStrip = b.CategoryStrip, ContentOff = b.ContentOff, Enabled = b.Enabled, MergeOn = b.MergeOn, AllowSelfSigned = b.AllowSelfSigned,
            CatchUpOffsetMinutes = b.CatchUpOffsetMinutes, HideNewCategories = b.HideNewCategories, EpgUrls = string.Join('\n', b.EpgSources.Select(e => UrlLogin.Fill(e.Url, username ?? "", password ?? ""))),
        };
        return await _providers.SaveAsync(p, ct);
    }

    /// <summary>Step 2: categories, groups, favourites, progress and per-channel edits, matched by remote id.</summary>
    /// <param name="replace">What the playlist already has is dropped first, so that it ends up as <paramref name="b"/> says (sync).</param>
    public async Task ApplyUserDataAsync(long providerId, BPlaylist b, CancellationToken ct = default, bool replace = false)
    {
        await using var c = await _db.OpenAsync(ct);
        if (await _providers.GetAsync(providerId, ct) is { Type: ProviderType.M3u } own)
        {
            // The login goes back into the ids, and a channel named by its address is found under the id used here.
            var (user, pass) = UrlLogin.Of(own.Url);
            b.MapIds(await ChannelHereAsync(c, own), x => UrlLogin.ShowIn(x, user, pass));
        }
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
        var pid = new { providerId };

        if (replace)
        {
            // With Hide New Categories on, one the master has not seen yet stays as it arrived here: switched off.
            await c.ExecuteAsync("""
                UPDATE category SET hidden=CASE WHEN (SELECT hideNewCategories FROM provider WHERE id=@providerId)=1 THEN hidden ELSE 0 END,
                  pinned=0, parentalLock=0, sortBy=0, userOrder=NULL, customName=NULL WHERE providerId=@providerId
                """, pid, tx);
            // A logo that is a file on this PC never came from the other box, so it stays.
            await c.ExecuteAsync("""
                UPDATE channel SET hidden=0, parentalLock=0, customName=NULL, customNumber=NULL, epgOffsetMinutes=NULL, sortOrder=NULL,
                  customLogo=CASE WHEN customLogo LIKE 'http%' THEN NULL ELSE customLogo END WHERE providerId=@providerId
                """, pid, tx);
            await c.ExecuteAsync("DELETE FROM favourite WHERE providerId=@providerId", pid, tx);
            if (b.HiddenTitles != null)
                await c.ExecuteAsync("UPDATE movie SET hidden=0 WHERE providerId=@providerId; UPDATE series SET hidden=0 WHERE providerId=@providerId", pid, tx);
        }

        foreach (var cat in b.Categories)
        {
            var kind = Enum.TryParse<Kind>(cat.Kind, out var k) ? (int)k : 0;
            var sortBy = Enum.TryParse<SortBy>(cat.SortBy, out var sb) ? (int)sb : 0;
            await c.ExecuteAsync("UPDATE category SET hidden=@h, pinned=@p, parentalLock=@l, sortBy=@sb, sortOrder=@so, userOrder=@uo, customName=@cn WHERE providerId=@providerId AND kind=@kind AND remoteId=@rid",
                new { providerId, kind, rid = cat.RemoteId, h = cat.Hidden, p = cat.Pinned, l = cat.ParentalLock, sb = sortBy, so = cat.SortOrder, uo = cat.UserOrder, cn = cat.CustomName }, tx);
        }
        await c.ExecuteAsync("UPDATE channel SET hidden=1 WHERE providerId=@providerId AND remoteId=@r", b.HiddenChannels.Select(r => new { providerId, r }), tx);
        await c.ExecuteAsync("UPDATE channel SET parentalLock=1 WHERE providerId=@providerId AND remoteId=@r", b.LockedChannels.Select(r => new { providerId, r }), tx);
        foreach (var t in b.HiddenTitles ?? new())
            await c.ExecuteAsync($"UPDATE {(t.Kind == "Movie" ? "movie" : "series")} SET hidden=1 WHERE providerId=@providerId AND remoteId=@r", new { providerId, r = t.RemoteId }, tx);
        await c.ExecuteAsync("UPDATE channel SET customNumber=@n WHERE providerId=@providerId AND remoteId=@r", b.ChannelNumbers.Select(x => new { providerId, r = x.Channel, n = x.Number }), tx);
        await c.ExecuteAsync("UPDATE channel SET customName=@n, epgOffsetMinutes=@o, customLogo=@l WHERE providerId=@providerId AND remoteId=@r", b.ChannelEdits.Select(x => new { providerId, r = x.Channel, n = x.Name, o = x.OffsetMinutes, l = x.Logo }), tx);
        foreach (var order in b.ChannelOrder)
            await c.ExecuteAsync("UPDATE channel SET sortOrder=@o WHERE providerId=@providerId AND remoteId=@r", order.Channels.Select((r, o) => new { providerId, r, o }), tx);

        await c.ExecuteAsync("DELETE FROM custom_group WHERE providerId=@providerId", pid, tx);
        foreach (var g in b.Groups)
        {
            var gid = await c.ExecuteScalarAsync<long>("INSERT INTO custom_group(providerId,name,sortOrder,placement,sortBy) VALUES(@providerId,@n,@so,@pl,@sb); SELECT last_insert_rowid();",
                new { providerId, n = g.Name, so = g.SortOrder, pl = (int)(Enum.TryParse<GroupPlacement>(g.Placement, out var gp) ? gp : GroupPlacement.Normal), sb = (int)(Enum.TryParse<SortBy>(g.SortBy, out var gs) ? gs : SortBy.Playlist) }, tx);
            await c.ExecuteAsync("INSERT OR IGNORE INTO custom_group_channel(groupId,channelId,sortOrder) SELECT @gid, id, @o FROM channel WHERE providerId=@providerId AND remoteId=@r",
                g.Channels.Select((r, o) => new { gid, providerId, r, o }), tx);
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var (f, order) in b.Favourites.Select((f, i) => (f, i)))
        {
            var (kind, table) = f.Kind switch { "Live" => (0, "channel"), "Movie" => (1, "movie"), _ => (2, "series") };
            await c.ExecuteAsync($"INSERT OR IGNORE INTO favourite(providerId,kind,itemId,addedAt,sortOrder) SELECT @providerId,@kind,id,@now,@order FROM {table} WHERE providerId=@providerId AND remoteId=@r",
                new { providerId, kind, now, order, r = f.RemoteId }, tx);
        }
        foreach (var p in b.Progress)
        {
            var (kind, table) = p.Kind == "Movie" ? (1, "movie") : (2, "series");
            await c.ExecuteAsync($"""
                INSERT INTO progress(providerId,kind,itemId,episode,positionMs,durationMs,updatedAt,completed)
                SELECT @providerId,@kind,id,@ep,@pos,@dur,@upd,@done FROM {table} WHERE providerId=@providerId AND remoteId=@r
                ON CONFLICT(providerId,kind,itemId,episode) DO UPDATE SET positionMs=excluded.positionMs, durationMs=excluded.durationMs, updatedAt=excluded.updatedAt, completed=excluded.completed
                WHERE excluded.updatedAt > progress.updatedAt
                """, new { providerId, kind, r = p.RemoteId, ep = p.Episode, pos = p.PositionMs, dur = p.DurationMs, upd = p.UpdatedAt, done = p.Completed }, tx);
        }
        await tx.CommitAsync(ct);
    }
}
