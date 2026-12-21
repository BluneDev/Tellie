using Tellie.App.Infrastructure;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Core.Sports;
using Tellie.Data;
using Tellie.Data.Services;
using Microsoft.Extensions.Logging;

namespace Tellie.App.Services;

/// <summary>Background upkeep on a timer: playlist and guide refresh, old-guide purge, reminders.</summary>
public sealed class MaintenanceService : IDisposable
{
    private readonly SettingsStore _settings;
    private readonly ProviderCache _providers;
    private readonly PlaylistSyncService _sync;
    private readonly EpgService _epgSvc;
    private readonly EpgRepository _epg;
    private readonly UserDataRepository _user;
    private readonly ChannelIndex _index;
    private readonly ParentalService _parental;
    private readonly EspnClient _espn;
    private readonly StatusService _status;
    private readonly PlaybackService _play;
    private readonly ILogger<MaintenanceService>? _log;
    private readonly HashSet<string> _fired = new();
    private readonly SemaphoreSlim _busy = new(1, 1);
    private Timer? _fast, _slow;
    private bool _firstRun = true;
    private DateTime _lastSports = DateTime.MinValue, _lastPurge = DateTime.MinValue;

    public MaintenanceService(SettingsStore settings, ProviderCache providers, PlaylistSyncService sync, EpgService epgSvc, EpgRepository epg, UserDataRepository user,
        ChannelIndex index, ParentalService parental, EspnClient espn, StatusService status, PlaybackService play, ILogger<MaintenanceService>? log = null)
    {
        _settings = settings; _providers = providers; _sync = sync; _epgSvc = epgSvc; _epg = epg; _user = user; _index = index; _parental = parental; _espn = espn; _status = status; _play = play; _log = log;
    }

    public void Start()
    {
        _fast = new Timer(async _ => await Safe(RemindersAsync), null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30));
        _slow = new Timer(async _ => await Safe(UpkeepAsync), null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(20));
    }

    private async Task Safe(Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex) { _log?.LogWarning(ex, "Background upkeep step failed"); }
    }

    private async Task UpkeepAsync()
    {
        if (!await _busy.WaitAsync(0)) return;
        try
        {
            var s = _settings.Current;
            var changed = false;

            if (s.PlaylistUpdateHours > 0)
            {
                foreach (var p in await _providers.AllAsync())
                {
                    if (!p.Enabled) continue;
                    var age = p.LastSync is long t ? DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeMilliseconds(t) : TimeSpan.MaxValue;
                    if (age < TimeSpan.FromHours(s.PlaylistUpdateHours)) continue;
                    try { await _sync.SyncAsync(p.Id); changed = true; _log?.LogInformation("Refreshed playlist {Name}", p.Name); }
                    catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException or System.Text.Json.JsonException or Core.Xtream.XtreamAuthException)
                    { _log?.LogWarning(ex, "Scheduled refresh of {Name} failed", p.Name); }
                }
            }
            if (changed)
            {
                _providers.Invalidate(); _index.Invalidate(); _parental.InvalidateLocks();
                Ui.Post(_index.NotifyCatalogueChanged);
            }

            // Guide: on start (when asked) and then each interval. RefreshAsync itself skips sources fetched recently.
            if (s.EpgUpdateIntervalHours > 0 || (_firstRun && s.EpgUpdateOnStart))
            {
                try
                {
                    var updated = await _epgSvc.RefreshAsync(force: false);
                    _index.Invalidate();
                    if (updated) Ui.Post(_index.NotifyGuideChanged);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) { _log?.LogWarning(ex, "Scheduled guide refresh failed"); }
            }

            if (DateTime.UtcNow - _lastPurge > TimeSpan.FromHours(6))
            {
                _lastPurge = DateTime.UtcNow;
                await _epg.PurgeOldAsync(DateTimeOffset.UtcNow.AddDays(-Math.Max(1, s.EpgPastDays)));
            }

            if (s.SportsReminders && s.SportsTeams.Count > 0 && DateTime.UtcNow - _lastSports > TimeSpan.FromHours(3))
            {
                _lastSports = DateTime.UtcNow;
                await QueueSportsRemindersAsync();
            }
            _firstRun = false;
        }
        finally { _busy.Release(); }
    }

    /// <summary>Adds a reminder for each upcoming game (today and tomorrow) of a followed team in a favourite league.</summary>
    private async Task QueueSportsRemindersAsync()
    {
        var s = _settings.Current;
        var existing = (await _user.GetRemindersAsync()).Where(r => r.ChannelId == 0).Select(r => (r.ProgrammeStart, r.Title)).ToHashSet();
        // The followed competitions, and wherever a searched-for team plays.
        var leagues = EspnClient.Leagues.Where(l => s.SportsLeagues.Contains(l.Key))
            .Concat(s.SportsTeamRefs.Where(r => s.SportsTeams.Contains(r.Key)).Select(r => EspnClient.LeagueFor(r.Value.League)))
            .DistinctBy(l => l.Key).ToList();
        foreach (var league in leagues)
        {
            foreach (var day in new[] { 0, 1 })
                foreach (var g in await _espn.GetGamesAsync(league, DateOnly.FromDateTime(DateTime.Today.AddDays(day))))
                {
                    if (g.State != GameState.Pre || g.Start <= DateTimeOffset.UtcNow) continue;
                    if (!s.SportsTeams.Contains(g.Home.Name) && !s.SportsTeams.Contains(g.Away.Name)) continue;
                    var title = g.ReminderTitle;
                    var start = g.Start.ToUnixTimeMilliseconds();
                    if (existing.Add((start, title))) await _user.AddReminderAsync(new Reminder { ChannelId = 0, ProgrammeStart = start, Title = title });
                }
        }

        // Each followed team's next game wherever it plays, so a club outside the favourite competitions is still found.
        var next = await _espn.GetNextGamesAsync(s.SportsTeams.ToList(), s.SportsLeagues, DateTimeOffset.UtcNow, default,
            s.SportsTeamRefs.Where(r => s.SportsTeams.Contains(r.Key)).Select(r => r.Value.League));
        foreach (var g in next.Values)
        {
            if (g == null || g.State != GameState.Pre || g.Start <= DateTimeOffset.UtcNow || g.Start > DateTimeOffset.UtcNow.AddDays(2)) continue;
            var start = g.Start.ToUnixTimeMilliseconds();
            if (existing.Add((start, g.ReminderTitle))) await _user.AddReminderAsync(new Reminder { ChannelId = 0, ProgrammeStart = start, Title = g.ReminderTitle });
        }
    }

    private async Task RemindersAsync()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var r in await _user.GetRemindersAsync())
        {
            var key = r.ChannelId + ":" + r.ProgrammeStart;
            if (now - r.ProgrammeStart > 10 * 60_000) { await _user.RemoveReminderAsync(r.ChannelId, r.ProgrammeStart); _fired.Remove(key); continue; }
            await SwitchIfStartedAsync(r, key, now);
            if (!ReminderTiming.IsDue(r, now, _settings.Current.SportsReminderMinutes) || !_fired.Add(key)) continue;
            var channel = r.ChannelId > 0 ? (await _index.ByIdAsync(r.ChannelId))?.DisplayName : null;
            var mins = (int)Math.Round((r.ProgrammeStart - now) / 60000.0);
            var when = mins <= 0 ? "is starting now" : $"starts in {mins} min";
            Ui.Post(() => _status.Reminder(channel != null ? $"{r.Title} {when} on {channel}" : $"{r.Title} {when}"));
        }
    }


    private readonly HashSet<string> _switched = new();

    /// <summary>At the programme's start, with the setting on, changes to its channel (not over a movie, episode or recording).</summary>
    private async Task SwitchIfStartedAsync(Reminder r, string key, long now)
    {
        if (now < r.ProgrammeStart || now - r.ProgrammeStart > 2 * 60_000 || _switched.Contains(key)) return; // not for one that began long ago (the app was closed)
        _switched.Add(key);
        var onDemand = _play.Current?.Kind is PlaybackKind.Movie or PlaybackKind.Episode or PlaybackKind.Recording or PlaybackKind.CatchUp;
        if (!ReminderTiming.ShouldSwitch(r, _settings.Current.ReminderSwitchesChannel, onDemand)) return;
        var channel = await _index.ByIdAsync(r.ChannelId);
        if (channel == null) return; // removed in a later update: the notice alone
        Ui.Post(async () => { try { await _play.PlayChannelAsync(channel); } catch { } });
    }
    public void Dispose() { _fast?.Dispose(); _slow?.Dispose(); }
}
