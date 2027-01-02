using Dapper;
using Microsoft.Data.Sqlite;

namespace Tellie.Data;

/// <summary>SQLite file with versioned migrations (PRAGMA user_version). Each connection gets WAL and foreign keys.</summary>
public sealed class Database
{
    private readonly string _connectionString;
    public string Path { get; }

    public Database(string path)
    {
        Path = path;
        var dir = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true }.ToString();
        Migrate();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        c.Execute("PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;");
        return c;
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken ct = default)
    {
        var c = new SqliteConnection(_connectionString);
        await c.OpenAsync(ct).ConfigureAwait(false);
        await c.ExecuteAsync("PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;").ConfigureAwait(false);
        return c;
    }

    private void Migrate()
    {
        using var c = new SqliteConnection(_connectionString);
        c.Open();
        c.Execute("PRAGMA journal_mode=WAL;");
        var version = c.ExecuteScalar<long>("PRAGMA user_version;");
        for (var i = (int)version; i < Migrations.Length; i++)
        {
            using var tx = c.BeginTransaction();
            c.Execute(Migrations[i], transaction: tx);
            c.Execute($"PRAGMA user_version = {i + 1};", transaction: tx);
            tx.Commit();
        }
    }

    public const int SchemaVersion = 7;

    /// <summary>Append new migrations; never edit a released one.</summary>
    private static readonly string[] Migrations =
    {
        // 1
        """
        CREATE TABLE provider(
          id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, type INTEGER NOT NULL, url TEXT NOT NULL,
          username TEXT, password TEXT, userAgent TEXT, streamFormat INTEGER NOT NULL DEFAULT 0, epgUrls TEXT NOT NULL DEFAULT '',
          lastSync INTEGER, nameStrip TEXT NOT NULL DEFAULT '', categoryStrip TEXT NOT NULL DEFAULT '', maxConnections INTEGER,
          contentOff TEXT NOT NULL DEFAULT '', enabled INTEGER NOT NULL DEFAULT 1, mergeOn INTEGER NOT NULL DEFAULT 1,
          catchUpOffsetMinutes INTEGER NOT NULL DEFAULT 0);

        CREATE TABLE category(
          id INTEGER PRIMARY KEY AUTOINCREMENT, providerId INTEGER NOT NULL REFERENCES provider(id) ON DELETE CASCADE,
          kind INTEGER NOT NULL, remoteId TEXT NOT NULL, name TEXT NOT NULL, sortOrder INTEGER NOT NULL DEFAULT 0,
          hidden INTEGER NOT NULL DEFAULT 0, pinned INTEGER NOT NULL DEFAULT 0, parentalLock INTEGER NOT NULL DEFAULT 0,
          sortBy INTEGER NOT NULL DEFAULT 0);
        CREATE UNIQUE INDEX ux_category ON category(providerId, kind, remoteId);

        CREATE TABLE channel(
          id INTEGER PRIMARY KEY AUTOINCREMENT, providerId INTEGER NOT NULL REFERENCES provider(id) ON DELETE CASCADE,
          categoryId INTEGER REFERENCES category(id) ON DELETE SET NULL, remoteId TEXT NOT NULL, name TEXT NOT NULL,
          customName TEXT, logo TEXT, customLogo TEXT, builtinLogo TEXT, epgLogo TEXT, number INTEGER, customNumber INTEGER,
          hidden INTEGER NOT NULL DEFAULT 0, tvgId TEXT, epgChannelId TEXT, epgOffsetMinutes INTEGER, streamUrl TEXT NOT NULL,
          drmType TEXT, drmKey TEXT, sortOrder INTEGER, archiveDays INTEGER, catchupSource TEXT,
          mergedInto INTEGER, mergeHead INTEGER NOT NULL DEFAULT 0, parentalLock INTEGER NOT NULL DEFAULT 0);
        CREATE UNIQUE INDEX ux_channel ON channel(providerId, remoteId);
        CREATE INDEX ix_channel_cat ON channel(categoryId);

        CREATE TABLE movie(
          id INTEGER PRIMARY KEY AUTOINCREMENT, providerId INTEGER NOT NULL REFERENCES provider(id) ON DELETE CASCADE,
          categoryId INTEGER REFERENCES category(id) ON DELETE SET NULL, remoteId TEXT NOT NULL, name TEXT NOT NULL,
          poster TEXT, year INTEGER, rating REAL, streamUrl TEXT, addedAt INTEGER NOT NULL DEFAULT 0,
          backdrop TEXT, plot TEXT, genre TEXT, director TEXT, "cast" TEXT, durationSecs INTEGER);
        CREATE UNIQUE INDEX ux_movie ON movie(providerId, remoteId);
        CREATE INDEX ix_movie_cat ON movie(providerId, categoryId);

        CREATE TABLE series(
          id INTEGER PRIMARY KEY AUTOINCREMENT, providerId INTEGER NOT NULL REFERENCES provider(id) ON DELETE CASCADE,
          categoryId INTEGER REFERENCES category(id) ON DELETE SET NULL, remoteId TEXT NOT NULL, name TEXT NOT NULL,
          poster TEXT, year INTEGER, rating REAL, addedAt INTEGER NOT NULL DEFAULT 0, backdrop TEXT, plot TEXT, genre TEXT);
        CREATE UNIQUE INDEX ux_series ON series(providerId, remoteId);
        CREATE INDEX ix_series_cat ON series(providerId, categoryId);

        CREATE TABLE episode(
          id INTEGER PRIMARY KEY AUTOINCREMENT, seriesId INTEGER NOT NULL REFERENCES series(id) ON DELETE CASCADE,
          remoteId TEXT NOT NULL, season INTEGER NOT NULL, number INTEGER NOT NULL, title TEXT NOT NULL, plot TEXT,
          thumb TEXT, durationSecs INTEGER, streamUrl TEXT NOT NULL);
        CREATE UNIQUE INDEX ux_episode ON episode(seriesId, remoteId);

        CREATE TABLE epg_source(
          id INTEGER PRIMARY KEY AUTOINCREMENT, providerId INTEGER NOT NULL REFERENCES provider(id) ON DELETE CASCADE,
          url TEXT NOT NULL, priority INTEGER NOT NULL DEFAULT 0, offsetMinutes INTEGER NOT NULL DEFAULT 0,
          lastFetched INTEGER, name TEXT, lastStatus TEXT, origin TEXT NOT NULL DEFAULT 'PLAYLIST',
          enabled INTEGER NOT NULL DEFAULT 1, gen INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX ix_epg_source_provider ON epg_source(providerId);

        CREATE TABLE epg_channel(
          sourceId INTEGER NOT NULL REFERENCES epg_source(id) ON DELETE CASCADE, xmltvId TEXT NOT NULL,
          displayName TEXT NOT NULL, normalisedName TEXT NOT NULL, icon TEXT, PRIMARY KEY(sourceId, xmltvId, displayName));
        CREATE INDEX ix_epg_channel_id ON epg_channel(xmltvId);

        CREATE TABLE programme(
          id INTEGER PRIMARY KEY AUTOINCREMENT, sourceId INTEGER NOT NULL, xmltvId TEXT NOT NULL,
          start INTEGER NOT NULL, stop INTEGER NOT NULL, title TEXT NOT NULL, desc TEXT, episodeNum TEXT, icon TEXT,
          ageRating INTEGER, gen INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX ix_programme ON programme(sourceId, xmltvId, start);

        CREATE TABLE epg_link(
          channelId INTEGER PRIMARY KEY REFERENCES channel(id) ON DELETE CASCADE, sourceId INTEGER NOT NULL,
          xmltvId TEXT NOT NULL, manual INTEGER NOT NULL DEFAULT 0);

        CREATE TABLE favourite(
          providerId INTEGER NOT NULL, kind INTEGER NOT NULL, itemId INTEGER NOT NULL, addedAt INTEGER NOT NULL,
          sortOrder INTEGER NOT NULL DEFAULT 0, PRIMARY KEY(providerId, kind, itemId));

        CREATE TABLE progress(
          providerId INTEGER NOT NULL, kind INTEGER NOT NULL, itemId INTEGER NOT NULL, episode TEXT NOT NULL DEFAULT '',
          positionMs INTEGER NOT NULL, durationMs INTEGER NOT NULL, updatedAt INTEGER NOT NULL, completed INTEGER NOT NULL DEFAULT 0,
          PRIMARY KEY(providerId, kind, itemId, episode));

        CREATE TABLE recent_channel(
          providerId INTEGER NOT NULL, channelId INTEGER NOT NULL REFERENCES channel(id) ON DELETE CASCADE,
          watchedAt INTEGER NOT NULL, PRIMARY KEY(providerId, channelId));

        CREATE TABLE reminder(
          id INTEGER PRIMARY KEY AUTOINCREMENT, channelId INTEGER NOT NULL REFERENCES channel(id) ON DELETE CASCADE,
          programmeStart INTEGER NOT NULL, title TEXT NOT NULL);

        CREATE TABLE custom_group(
          id INTEGER PRIMARY KEY AUTOINCREMENT, providerId INTEGER NOT NULL REFERENCES provider(id) ON DELETE CASCADE,
          name TEXT NOT NULL, sortOrder INTEGER NOT NULL DEFAULT 0, placement INTEGER NOT NULL DEFAULT 1, sortBy INTEGER NOT NULL DEFAULT 0);

        CREATE TABLE custom_group_channel(
          groupId INTEGER NOT NULL REFERENCES custom_group(id) ON DELETE CASCADE,
          channelId INTEGER NOT NULL REFERENCES channel(id) ON DELETE CASCADE,
          sortOrder INTEGER NOT NULL DEFAULT 0, PRIMARY KEY(groupId, channelId));

        CREATE TABLE recording(
          id INTEGER PRIMARY KEY AUTOINCREMENT, providerId INTEGER NOT NULL, channelId INTEGER, channelName TEXT NOT NULL,
          channelLogo TEXT, title TEXT NOT NULL, description TEXT, scheduledStart INTEGER NOT NULL, scheduledEnd INTEGER NOT NULL,
          programmeStart INTEGER, actualStart INTEGER, actualEnd INTEGER, status INTEGER NOT NULL DEFAULT 0, statusReason TEXT,
          location TEXT, bytes INTEGER NOT NULL DEFAULT 0, positionMs INTEGER NOT NULL DEFAULT 0, streamUrl TEXT);
        CREATE INDEX ix_recording_status ON recording(status, scheduledStart);

        CREATE VIRTUAL TABLE search_fts USING fts5(name, kind UNINDEXED, itemId UNINDEXED, providerId UNINDEXED, tokenize='unicode61 remove_diacritics 2');
        """,
        // 2: your own order for categories, kept apart from the provider's, which every refresh rewrites
        "ALTER TABLE category ADD COLUMN userOrder INTEGER;",
        // 3: a reminder for a game names no channel. SQLite cannot relax a column, so the table is made again.
        """
        CREATE TABLE reminder_new(
          id INTEGER PRIMARY KEY AUTOINCREMENT, channelId INTEGER REFERENCES channel(id) ON DELETE CASCADE,
          programmeStart INTEGER NOT NULL, title TEXT NOT NULL);
        INSERT INTO reminder_new(id,channelId,programmeStart,title) SELECT id,channelId,programmeStart,title FROM reminder;
        DROP TABLE reminder;
        ALTER TABLE reminder_new RENAME TO reminder;
        """,
        // 4: your own name for a category, kept apart from the provider's, which every refresh rewrites
        "ALTER TABLE category ADD COLUMN customName TEXT;",
        // 5: your own order for playlists
        "ALTER TABLE provider ADD COLUMN position INTEGER NOT NULL DEFAULT 0; UPDATE provider SET position = id;",
        // 6: recording rules (a whole series, or a keyword)
        """
        CREATE TABLE recording_rule(
          id INTEGER PRIMARY KEY AUTOINCREMENT, kind INTEGER NOT NULL, text TEXT NOT NULL,
          channelId INTEGER, startMinute INTEGER, enabled INTEGER NOT NULL DEFAULT 1);
        """,
        // 7: the age rating of what was recorded, so playing it can ask for the PIN
        "ALTER TABLE recording ADD COLUMN ageRating INTEGER;",
        // 8: what TMDB said about each film and series, by title so that a playlist refresh keeps it
        """
        CREATE TABLE tmdb(
          kind INTEGER NOT NULL, title TEXT NOT NULL, year INTEGER NOT NULL, tmdbId INTEGER NOT NULL, rating REAL NOT NULL, genres TEXT NOT NULL,
          checkedAt INTEGER NOT NULL, PRIMARY KEY(kind, title, year));
        """,
        // 9: recordings and series rules that live on a Dispatcharr server
        "ALTER TABLE recording ADD COLUMN serverId INTEGER; ALTER TABLE recording_rule ADD COLUMN server INTEGER NOT NULL DEFAULT 0;",
        // 10: a playlist whose new categories arrive switched off
        "ALTER TABLE provider ADD COLUMN hideNewCategories INTEGER NOT NULL DEFAULT 0;",
        // 11: a playlist whose server's own certificate is accepted
        "ALTER TABLE provider ADD COLUMN allowSelfSigned INTEGER NOT NULL DEFAULT 0;",
        // 12: films and series hidden one by one
        "ALTER TABLE movie ADD COLUMN hidden INTEGER NOT NULL DEFAULT 0; ALTER TABLE series ADD COLUMN hidden INTEGER NOT NULL DEFAULT 0;",
    };
}
