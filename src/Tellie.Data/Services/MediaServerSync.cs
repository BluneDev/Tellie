using Microsoft.Extensions.Logging;
using Tellie.Core.Jellyfin;
using Tellie.Core.Models;

namespace Tellie.Data.Services;

/// <summary>
/// Continue watching shared with Jellyfin and Emby: what the server says is part watched comes in, and where a title was left
/// goes back. Playlists are never asked or told. A server that does not answer only logs.
/// </summary>
public sealed class MediaServerSync(HttpClient http, ProviderRepository providers, CatalogueRepository cat, UserDataRepository user,
    ILogger<MediaServerSync>? log = null)
{
    private static readonly long Gap = 5 * 60_000;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, long> _asked = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(long, string), bool> _watched = new();

    /// <summary>Places came in from a server: Continue watching is out of date. Raised off the UI thread.</summary>
    public event Action? Changed;

    private static bool IsServer(Provider p) => p.Type is ProviderType.Jellyfin or ProviderType.Emby;

    /// <summary>Each server at most every five minutes, unless <paramref name="force"/> (its library has just been loaded).</summary>
    public Task ImportResumeAsync(bool force = false, CancellationToken ct = default) => Task.Run(async () =>
    {
        var changed = false;
        foreach (var p in (await providers.ListAsync(ct).ConfigureAwait(false)).Where(p => p.Enabled && IsServer(p)))
        {
            var now = Environment.TickCount64;
            if (!force && _asked.TryGetValue(p.Id, out var last) && now - last < Gap) continue;
            _asked[p.Id] = now;
            try
            {
                var points = await StreamLinks.MediaServerFor(http, p).ResumePointsAsync(StreamLinks.SessionFor(p), ct).ConfigureAwait(false);
                changed |= await user.MergeResumeAsync(p.Id, points).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { log?.LogWarning(ex, "No resume list from the server"); }
        }
        if (changed) Changed?.Invoke();
    }, ct); // off the screen's thread: SQLite waits on whoever calls it

    /// <summary>Tells the title's server where it was left, or that it was watched.</summary>
    public Task ReportAsync(long providerId, Kind kind, long itemId, string episode, long positionMs, bool watched, CancellationToken ct = default) => Task.Run(async () =>
    {
        try
        {
            var p = await providers.GetAsync(providerId, ct).ConfigureAwait(false);
            if (p == null || !IsServer(p)) return;
            var id = kind == Kind.Movie ? (await cat.GetMovieAsync(itemId).ConfigureAwait(false))?.RemoteId : episode;
            if (string.IsNullOrEmpty(id)) return;
            // The player saves several times as a title ends; the server counts a play each time it is told.
            if (!watched) _watched.TryRemove((providerId, id), out _);
            else if (!_watched.TryAdd((providerId, id), true)) return;
            await StreamLinks.MediaServerFor(http, p).ReportProgressAsync(StreamLinks.SessionFor(p), id, positionMs, watched, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { log?.LogWarning(ex, "The server was not told where the title was left"); }
    }, ct);
}
