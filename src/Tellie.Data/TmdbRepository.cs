using Dapper;
using Tellie.Core.Models;

namespace Tellie.Data;

/// <summary><see cref="TmdbId"/> 0: looked up and not found. <see cref="Year"/> 0: no year known.</summary>
public sealed record TmdbRow(Kind Kind, string Title, int Year, int TmdbId, double Rating, IReadOnlyList<int> Genres, long CheckedAt);

/// <summary>A film or series of a playlist, as much as looking it up needs.</summary>
public sealed record VodName(long Id, long ProviderId, string Name, int? Year);

public sealed class TmdbRepository
{
    private readonly Database _db;
    public TmdbRepository(Database db) => _db = db;

    public async Task<List<TmdbRow>> AllAsync()
    {
        await using var c = await _db.OpenAsync();
        var rows = await c.QueryAsync<(long Kind, string Title, long Year, long TmdbId, double Rating, string Genres, long CheckedAt)>("SELECT kind,title,year,tmdbId,rating,genres,checkedAt FROM tmdb");
        return rows.Select(r => new TmdbRow((Kind)r.Kind, r.Title, (int)r.Year, (int)r.TmdbId, r.Rating,
            r.Genres.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList(), r.CheckedAt)).ToList();
    }

    public async Task SaveAsync(TmdbRow row)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("INSERT OR REPLACE INTO tmdb(kind,title,year,tmdbId,rating,genres,checkedAt) VALUES(@kind,@Title,@Year,@TmdbId,@Rating,@genres,@CheckedAt)",
            new { kind = (int)row.Kind, row.Title, row.Year, row.TmdbId, row.Rating, genres = string.Join(',', row.Genres), row.CheckedAt });
    }

    /// <summary>Whether one title's name may be sent: the same rule as <see cref="NamesAsync"/>.</summary>
    public async Task<bool> MayBeSentAsync(Kind kind, long id)
    {
        var table = kind == Kind.Movie ? "movie" : "series";
        await using var c = await _db.OpenAsync();
        return await c.ExecuteScalarAsync<long>($"""
            SELECT COUNT(*) FROM {table} t LEFT JOIN category g ON g.id=t.categoryId
            WHERE t.id=@id AND t.hidden=0 AND COALESCE(g.hidden,0)=0 AND COALESCE(g.parentalLock,0)=0
              AND NOT {AdultFilter.Title("t.name")} AND (g.id IS NULL OR NOT {AdultFilter.Category("g.name")})
            """, new { id }) > 0;
    }

    /// <summary>
    /// Every film or series in the playlists in use that may be looked up, newest added first. Nothing from a hidden, locked or
    /// adult category: its name is not sent anywhere.
    /// </summary>
    public async Task<List<VodName>> NamesAsync(Kind kind)
    {
        var table = kind == Kind.Movie ? "movie" : "series";
        await using var c = await _db.OpenAsync();
        var rows = await c.QueryAsync<(long Id, long ProviderId, string Name, long? Year)>($"""
            SELECT t.id, t.providerId, t.name, t.year FROM {table} t JOIN provider p ON p.id=t.providerId LEFT JOIN category g ON g.id=t.categoryId
            WHERE p.enabled=1 AND t.hidden=0 AND COALESCE(g.hidden,0)=0 AND COALESCE(g.parentalLock,0)=0
              AND NOT {AdultFilter.Title("t.name")} AND (g.id IS NULL OR NOT {AdultFilter.Category("g.name")})
            ORDER BY {(kind == Kind.Movie ? "t.addedAt DESC," : "")} t.id DESC
            """);
        return rows.Select(r => new VodName(r.Id, r.ProviderId, r.Name, (int?)r.Year)).ToList();
    }
}
