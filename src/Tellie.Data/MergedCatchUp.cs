using Dapper;
using Microsoft.Data.Sqlite;
using Tellie.Core.Models;

namespace Tellie.Data;

/// <summary>A merged channel shows catch-up when any copy merged into it has it, whichever copy is on top.</summary>
internal static class MergedCatchUp
{
    /// <summary>Gives each merged channel without catch-up of its own the longest archive among its copies. In memory only: nothing saves it.</summary>
    public static async Task<List<Channel>> LendAsync(SqliteConnection c, IEnumerable<Channel> channels)
    {
        var list = channels.ToList();
        var borrowers = list.Where(x => x.MergeHead && !x.HasCatchUp).ToList();
        if (borrowers.Count == 0) return list;
        var days = (await c.QueryAsync<(long Head, long Days)>("""
            SELECT mergedInto, MAX(COALESCE(archiveDays, 7)) FROM channel
            WHERE mergedInto IS NOT NULL AND (archiveDays > 0 OR COALESCE(catchupSource, '') <> '') GROUP BY mergedInto
            """)).ToDictionary(x => x.Head, x => (int)x.Days);
        foreach (var head in borrowers)
            if (days.TryGetValue(head.Id, out var d)) head.ArchiveDays = d;
        return list;
    }
}
