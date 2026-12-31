using Dapper;
using Tellie.Core.Models;
using Tellie.Core.Security;

namespace Tellie.Data;

/// <summary>Playlists. Address, username and password are protected at rest and decrypted on read.</summary>
public sealed class ProviderRepository
{
    private readonly Database _db;
    private readonly ICredentialProtector _protector;

    public ProviderRepository(Database db, ICredentialProtector protector) { _db = db; _protector = protector; }

    /// <summary>For what else holds a login at rest (a guide link with one of its own).</summary>
    internal ICredentialProtector Protector => _protector;

    private Provider Unprotect(Provider p)
    {
        p.Url = _protector.Unprotect(p.Url);
        p.Username = p.Username == null ? null : _protector.Unprotect(p.Username);
        p.Password = p.Password == null ? null : _protector.Unprotect(p.Password);
        return p;
    }

    public async Task<List<Provider>> ListAsync(CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        var rows = await c.QueryAsync<Provider>("SELECT * FROM provider ORDER BY position, id");
        return rows.Select(Unprotect).ToList();
    }

    /// <summary>Moves a playlist one place up (-1) or down (+1) in the list. At either end, or for an unknown id, nothing happens.</summary>
    public async Task MoveAsync(long id, int direction)
    {
        await using var c = await _db.OpenAsync();
        await using var tx = await c.BeginTransactionAsync();
        var order = (await c.QueryAsync<long>("SELECT id FROM provider ORDER BY position, id", transaction: tx)).ToList();
        var i = order.IndexOf(id);
        var j = i + Math.Sign(direction);
        if (i < 0 || j < 0 || j >= order.Count) return;
        (order[i], order[j]) = (order[j], order[i]);
        for (var n = 0; n < order.Count; n++) await c.ExecuteAsync("UPDATE provider SET position=@n WHERE id=@id", new { n = n + 1, id = order[n] }, tx);
        await tx.CommitAsync();
    }

    public async Task<Provider?> GetAsync(long id, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        var p = await c.QuerySingleOrDefaultAsync<Provider>("SELECT * FROM provider WHERE id=@id", new { id });
        await TrustAsync(c);
        return p == null ? null : Unprotect(p);
    }

    /// <summary>The hosts whose own certificates are accepted: those of the playlists that say so.</summary>
    private async Task TrustAsync(System.Data.IDbConnection c)
    {
        var allowed = (await c.QueryAsync<Provider>("SELECT * FROM provider WHERE allowSelfSigned=1")).Select(Unprotect);
        Tellie.Core.Net.CertificateTrust.Set(_db, allowed.SelectMany(p => p.EpgUrls.Split('\n').Append(p.Url)));
    }

    public async Task<long> SaveAsync(Provider p, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        var args = new
        {
            p.Id, p.Name, Type = (int)p.Type, Url = _protector.Protect(p.Url),
            Username = p.Username == null ? null : _protector.Protect(p.Username),
            Password = p.Password == null ? null : _protector.Protect(p.Password),
            p.UserAgent, StreamFormat = (int)p.StreamFormat, p.EpgUrls, p.LastSync, p.NameStrip, p.CategoryStrip,
            p.MaxConnections, p.ContentOff, p.Enabled, p.MergeOn, p.CatchUpOffsetMinutes, p.HideNewCategories, p.AllowSelfSigned,
        };
        if (p.Id == 0)
        {
            p.Id = await c.ExecuteScalarAsync<long>("""
                INSERT INTO provider(name,type,url,username,password,userAgent,streamFormat,epgUrls,lastSync,nameStrip,categoryStrip,maxConnections,contentOff,enabled,mergeOn,catchUpOffsetMinutes,hideNewCategories,allowSelfSigned,position)
                VALUES(@Name,@Type,@Url,@Username,@Password,@UserAgent,@StreamFormat,@EpgUrls,@LastSync,@NameStrip,@CategoryStrip,@MaxConnections,@ContentOff,@Enabled,@MergeOn,@CatchUpOffsetMinutes,@HideNewCategories,@AllowSelfSigned,(SELECT COALESCE(MAX(position),0)+1 FROM provider));
                SELECT last_insert_rowid();
                """, args);
        }
        else
        {
            await c.ExecuteAsync("""
                UPDATE provider SET name=@Name,type=@Type,url=@Url,username=@Username,password=@Password,userAgent=@UserAgent,
                  streamFormat=@StreamFormat,epgUrls=@EpgUrls,lastSync=@LastSync,nameStrip=@NameStrip,categoryStrip=@CategoryStrip,
                  maxConnections=@MaxConnections,contentOff=@ContentOff,enabled=@Enabled,mergeOn=@MergeOn,catchUpOffsetMinutes=@CatchUpOffsetMinutes,
                  hideNewCategories=@HideNewCategories,allowSelfSigned=@AllowSelfSigned
                WHERE id=@Id
                """, args);
        }
        await TrustAsync(c);
        return p.Id;
    }

    public async Task DeleteAsync(long id, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        await c.ExecuteAsync("DELETE FROM provider WHERE id=@id", new { id });
        await c.ExecuteAsync("DELETE FROM search_fts WHERE providerId=@id", new { id });
        await TrustAsync(c);
    }

    public async Task SetMaxConnectionsAsync(long id, int? max)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("UPDATE provider SET maxConnections=@max WHERE id=@id", new { id, max });
    }
}
