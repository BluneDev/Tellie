using Tellie.App.Infrastructure;
using Tellie.Core.Settings;
using Tellie.Data.Services;
using Microsoft.Extensions.Logging;

namespace Tellie.App.Services;

/// <summary>The part of the background upkeep that brings playlists and their guides up to date.</summary>
public sealed class CatalogueUpkeep
{
    private readonly SettingsStore _settings;
    private readonly ProviderCache _providers;
    private readonly PlaylistSyncService _sync;
    private readonly EpgService _epgSvc;
    private readonly ChannelIndex _index;
    private readonly ParentalService _parental;
    private readonly ILogger? _log;

    public CatalogueUpkeep(SettingsStore settings, ProviderCache providers, PlaylistSyncService sync, EpgService epgSvc, ChannelIndex index, ParentalService parental, ILogger? log = null)
    {
        _settings = settings; _providers = providers; _sync = sync; _epgSvc = epgSvc; _index = index; _parental = parental; _log = log;
        // Also covers Update Now and other refreshes: each playlist's guide is drawn as it arrives.
        _epgSvc.PlaylistGuideReady += ShowGuide;
    }

    private void ShowGuide()
    {
        _index.Invalidate();
        Ui.Post(_index.NotifyGuideChanged);
    }

    public async Task RunAsync(bool firstRun)
    {
        var s = _settings.Current;
        // Guide: on start (when asked) and then each interval. RefreshAsync itself skips sources fetched recently.
        var guide = s.EpgUpdateIntervalHours > 0 || (firstRun && s.EpgUpdateOnStart);
        // The guides of playlists already set up come first: a large playlist takes minutes to download.
        if (guide) await RefreshGuideAsync();

        var synced = new List<long>();

        if (s.PlaylistUpdateHours > 0)
        {
            foreach (var p in await _providers.AllAsync())
            {
                if (!p.Enabled) continue;
                var age = p.LastSync is long t ? DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(t) : TimeSpan.MaxValue;
                if (age < TimeSpan.FromHours(s.PlaylistUpdateHours)) continue;
                try { await _sync.SyncAsync(p.Id); synced.Add(p.Id); _log?.LogInformation("Refreshed playlist {Name}", p.Name); }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException or System.Text.Json.JsonException or Core.Xtream.XtreamAuthException)
                { _log?.LogWarning(ex, "Scheduled refresh of {Name} failed", p.Name); }
            }
        }
        if (synced.Count == 0) return;
        _providers.Invalidate(); _index.Invalidate(); _parental.InvalidateLocks();
        Ui.Post(_index.NotifyCatalogueChanged);
        if (!guide) return;

        // New channels are matched against the guides already held, then any guide the update added is fetched.
        foreach (var id in synced) await _epgSvc.RelinkAsync(id);
        ShowGuide();
        await RefreshGuideAsync();
    }

    private async Task RefreshGuideAsync()
    {
        try { await _epgSvc.RefreshAsync(force: false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { _log?.LogWarning(ex, "Scheduled guide refresh failed"); }
    }
}
