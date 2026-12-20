using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Tellie.App.Infrastructure;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Tellie.Core.Settings;
using Tellie.Data;
using Tellie.Data.Services;
using Tellie.Playback;
using Microsoft.Extensions.Logging;
using Rec = Tellie.Core.Models.Recording;

namespace Tellie.App.Services;

/// <summary>Starts scheduled recordings on time, runs them in the background and records how each one ended.</summary>
public sealed class RecordingService : IDisposable
{
    private readonly RecordingRepository _repo;
    private readonly RecordingRuleRepository _rules;
    private readonly DispatcherTimer _rulesTimer = new() { Interval = TimeSpan.FromMinutes(30) };
    private readonly SemaphoreSlim _rulesGate = new(1, 1);
    private readonly CatalogueRepository _cat;
    private readonly EpgRepository _epg;
    private readonly ProviderCache _providers;
    private readonly ChannelIndex _channels;
    private readonly SettingsStore _settings;
    private readonly StatusService _status;
    private readonly StreamRecorder _recorder;
    private readonly StreamLinks _links;
    private readonly ILogger<RecordingService>? _log;
    private readonly ConcurrentDictionary<long, CancellationTokenSource> _running = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly SemaphoreSlim _gate = new(1, 1);

    public event Action? Changed;

    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);
    private const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;

    public RecordingService(RecordingRepository repo, RecordingRuleRepository rules, CatalogueRepository cat, EpgRepository epg, ProviderCache providers, ChannelIndex channels,
        SettingsStore settings, StatusService status, HttpClient http, StreamLinks links, ILogger<RecordingService>? log = null)
    {
        _repo = repo; _rules = rules; _cat = cat; _epg = epg; _providers = providers; _channels = channels; _settings = settings; _status = status; _log = log; _links = links;
        _recorder = new StreamRecorder(http, log);
        _timer.Tick += async (_, _) => await TickAsync();
        _rulesTimer.Tick += async (_, _) => await ApplyRulesAsync();
    }

    public int ActiveFor(long providerId) => _running.Keys.Count(id => _active.TryGetValue(id, out var p) && p == providerId);
    private readonly ConcurrentDictionary<long, long> _active = new(); // recording id -> provider id
    public int AnyActive => _running.Count;
    public bool IsRecording(long id) => _running.ContainsKey(id);
    public bool IsRecordingChannel(long channelId) => _activeChannels.Values.Contains(channelId);
    public IEnumerable<long> ActiveRecordingIds(long channelId) => _activeChannels.Where(kv => kv.Value == channelId).Select(kv => kv.Key).ToList();
    private readonly ConcurrentDictionary<long, long> _activeChannels = new();

    /// <summary>
    /// The recordings running of what this channel is showing now. A playlist often lists a channel more than once, so a recording
    /// made from another entry of it (same playlist, same programme) counts: it holds the playlist's connection all the same.
    /// </summary>
    public async Task<List<long>> RunningForAsync(Channel ch)
    {
        var ids = ActiveRecordingIds(ch.Id).ToList();
        if (ids.Count > 0 || _running.IsEmpty) return ids;
        var (now, _) = await _epg.NowNextAsync(ch.Id, DateTimeOffset.UtcNow);
        if (now == null) return ids;
        foreach (var r in await _repo.WithStatusAsync(RecStatus.Recording))
            if (_running.ContainsKey(r.Id) && r.ProviderId == ch.ProviderId && string.Equals(r.Title, now.Title, StringComparison.OrdinalIgnoreCase)) ids.Add(r.Id);
        return ids;
    }

    public static string Folder(AppSettings s) => string.IsNullOrWhiteSpace(s.RecordFolder) ? AppPaths.DefaultRecordings : s.RecordFolder;

    public async Task StartAsync()
    {
        // Anything that was mid-recording when the app last closed is marked, and windows still open are resumed.
        var (changed, startNow) = RecordingPlanner.Reconcile(await _repo.ListAsync(), DateTimeOffset.UtcNow);
        foreach (var r in changed) await _repo.SaveAsync(r);
        _timer.Start();
        _rulesTimer.Start();
        _ = ApplyRulesAsync();
        Changed?.Invoke();
        await TickAsync();
        UpdateAwake();
    }

    public async Task<Rec> ScheduleAsync(Rec r)
    {
        r.Id = await _repo.SaveAsync(r);
        Changed?.Invoke(); UpdateAwake();
        _ = TickAsync();
        return r;
    }

    public async Task<Rec> ScheduleProgrammeAsync(Channel ch, Programme p)
    {
        var s = _settings.Current;
        var r = RecordingPlanner.ForProgramme(ch, p, s.StartEarlyMin, s.EndLateMin);
        return await ScheduleAsync(r);
    }

    // ---- Rules: a whole series, or a keyword ------------------------------------------------------------------

    public Task<List<RecordingRule>> ListRulesAsync() => _rules.ListAsync();

    public async Task AddRuleAsync(RecordingRule rule)
    {
        await _rules.SaveAsync(rule);
        await ApplyRulesAsync();
        Changed?.Invoke();
    }

    public async Task DeleteRuleAsync(long id) { await _rules.DeleteAsync(id); Changed?.Invoke(); }

    /// <summary>Schedules what the rules match in the next seven days of guide. Run at start, every half hour, and when a rule is added.</summary>
    public async Task<int> ApplyRulesAsync()
    {
        if (!await _rulesGate.WaitAsync(0)) return 0;
        try
        {
            var rules = (await _rules.ListAsync()).Where(r => r.Enabled).ToList();
            if (rules.Count == 0) return 0;
            var now = DateTimeOffset.UtcNow;
            var found = new Dictionary<(long, long), Programme>();
            foreach (var text in rules.Select(r => r.Text).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (var p in await _epg.SearchProgrammesContainingAllAsync(new[] { text }, now, now.AddDays(7), 500)) found[(p.ChannelId, p.Start)] = p;
            var have = (await _repo.ListAsync()).Where(r => r.ChannelId != null && r.ProgrammeStart != null).ToList();
            var plan = RecordingRules.PlanNew(rules, found.Values,
                have.Select(r => (r.ChannelId!.Value, r.ProgrammeStart!.Value)).ToHashSet(), now, TimeZoneInfo.Local,
                have.Select(r => (r.Title, r.ProgrammeStart!.Value)));
            var made = 0;
            foreach (var p in plan)
            {
                var ch = await _channels.ByIdAsync(p.ChannelId);
                if (ch == null || ch.IsDrm) continue;
                await ScheduleProgrammeAsync(ch, p); made++;
            }
            if (made > 0) Ui.Post(() => _status.Info(made == 1 ? "Scheduled 1 recording from your rules" : $"Scheduled {made} recordings from your rules"));
            return made;
        }
        catch (Exception ex) { _log?.LogError(ex, "Applying recording rules failed"); return 0; }
        finally { _rulesGate.Release(); }
    }

    public async Task<Rec> RecordNowAsync(Channel ch)
    {
        var (now, _) = await _epg.NowNextAsync(ch.Id, DateTimeOffset.UtcNow);
        var r = RecordingPlanner.RecordNow(ch, now, DateTimeOffset.UtcNow, _settings.Current.EndLateMin);
        return await ScheduleAsync(r);
    }

    /// <summary>Warns about overlapping recordings on a playlist that allows fewer connections.</summary>
    public async Task<string?> ConflictAsync(Rec r)
    {
        var p = await _providers.GetAsync(r.ProviderId);
        var max = p?.MaxConnections;
        if (max is not > 0) return null;
        var overlapping = (await _repo.WithStatusAsync(RecStatus.Scheduled, RecStatus.Recording))
            .Count(o => o.Id != r.Id && o.ProviderId == r.ProviderId && RecordingPlanner.Overlaps(o, r));
        return overlapping + 1 > max ? $"This overlaps {overlapping} other recording(s) on \"{p!.Name}\", which allows {max} connection(s) at once. Some will be skipped." : null;
    }

    private async Task TickAsync()
    {
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var r in await _repo.WithStatusAsync(RecStatus.Scheduled))
            {
                if (r.ScheduledEnd <= now)
                {
                    r.Status = RecStatus.Missed; r.StatusReason = "The app was not running at that time."; await _repo.SaveAsync(r); Changed?.Invoke();
                }
                else if (r.ScheduledStart <= now && !_running.ContainsKey(r.Id)) await BeginAsync(r);
            }
        }
        catch (Exception ex) { _log?.LogError(ex, "Recording scheduler failed"); }
        finally { _gate.Release(); }
    }

    private async Task BeginAsync(Rec r)
    {
        var provider = await _providers.GetAsync(r.ProviderId);
        string? url = r.StreamUrl;
        Channel? ch = r.ChannelId is long cid ? await _channels.ByIdAsync(cid) : null;
        if (url == null && ch != null) url = ch.StreamUrl;
        if (provider == null || string.IsNullOrEmpty(url)) { await Fail(r, RecStatus.Failed, "The channel or playlist is no longer there."); return; }
        if (ch?.IsDrm == true) { await Fail(r, RecStatus.Failed, "This channel is copy-protected and cannot be recorded."); return; }
        PlayTarget target;
        try { target = await _links.ResolveAsync(url, provider); }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
        { await Fail(r, RecStatus.Failed, "Could not get the stream address: " + ex.Message); return; }
        url = target.Url;

        // Connection limit: the live viewer counts as one.
        if (provider.MaxConnections is > 0 and var max && ActiveFor(provider.Id) + 1 > max)
        { await Fail(r, RecStatus.Skipped, $"Skipped: \"{provider.Name}\" allows {max} connection(s) and they were in use."); return; }

        var folder = Folder(_settings.Current);
        try
        {
            Directory.CreateDirectory(folder);
            var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
            if (free < 1L << 30) { await Fail(r, RecStatus.Failed, "Less than 1 GB free in the recordings folder."); return; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { await Fail(r, RecStatus.Failed, "The recordings folder cannot be used: " + ex.Message); return; }

        var path = UniquePath(Path.Combine(folder, RecordingPlanner.FileName(r)));
        var cts = new CancellationTokenSource();
        _running[r.Id] = cts; _active[r.Id] = r.ProviderId; if (r.ChannelId is long c2) _activeChannels[r.Id] = c2;
        r.Status = RecStatus.Recording; r.ActualStart = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); r.Location = path; r.StatusReason = null;
        await _repo.SaveAsync(r);
        Changed?.Invoke(); UpdateAwake();
        _status.Info($"Recording started: {r.Title}");
        _ = Task.Run(() => RunAsync(r, target.Url, path, target.UserAgent, cts));
    }

    private async Task RunAsync(Rec r, string url, string path, string? ua, CancellationTokenSource cts)
    {
        var lastSaved = Environment.TickCount64; long lastBytes = 0;
        RecordOutcome outcome;
        try
        {
            outcome = await _recorder.RecordAsync(url, path, DateTimeOffset.FromUnixTimeMilliseconds(r.ScheduledEnd), ua, cts.Token, bytes =>
            {
                lastBytes = bytes;
                if (Environment.TickCount64 - lastSaved > 5000) { lastSaved = Environment.TickCount64; _ = _repo.SetBytesAsync(r.Id, bytes); }
            });
        }
        catch (Exception ex) { _log?.LogError(ex, "Recording crashed"); outcome = new RecordOutcome(lastBytes, 0, false, ex.Message); }

        var stoppedByUser = cts.IsCancellationRequested;
        r.Bytes = outcome.Bytes; r.ActualEnd = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (outcome.Problem != null && outcome.Bytes == 0) { r.Status = RecStatus.Failed; r.StatusReason = outcome.Problem; }
        else if (stoppedByUser) { r.Status = RecStatus.Stopped; r.StatusReason = "Stopped by you."; }
        else if (outcome.Problem != null) { r.Status = RecStatus.Failed; r.StatusReason = outcome.Problem; }
        else if (r.ActualEnd + 15_000 < r.ScheduledEnd) { r.Status = RecStatus.Stopped; r.StatusReason = "The stream ended early."; }
        else { r.Status = RecStatus.Done; r.StatusReason = outcome.Reconnects > 0 ? $"Done. The connection was re-opened {outcome.Reconnects} time(s)." : null; }
        if (r.Bytes == 0) TryDelete(path);
        await _repo.SaveAsync(r);
        _running.TryRemove(r.Id, out _); _active.TryRemove(r.Id, out _); _activeChannels.TryRemove(r.Id, out _);
        cts.Dispose();
        Ui.Post(() => { Changed?.Invoke(); UpdateAwake(); _status.Info(r.Status == RecStatus.Done ? $"Recording finished: {r.Title}" : $"Recording ended ({r.Status}): {r.Title}"); });
    }

    private async Task Fail(Rec r, RecStatus status, string reason)
    {
        r.Status = status; r.StatusReason = reason; await _repo.SaveAsync(r);
        Ui.Post(() => { Changed?.Invoke(); _status.Error(reason); });
    }

    public void Stop(long id) { if (_running.TryGetValue(id, out var c)) c.Cancel(); }

    public async Task DeleteAsync(Rec r, bool deleteFile)
    {
        Stop(r.Id);
        for (var i = 0; i < 50 && _running.ContainsKey(r.Id); i++) await Task.Delay(100);
        if (deleteFile && !string.IsNullOrEmpty(r.Location)) TryDelete(r.Location);
        await _repo.DeleteAsync(r.Id);
        Changed?.Invoke(); UpdateAwake();
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!; var name = Path.GetFileNameWithoutExtension(path); var ext = Path.GetExtension(path);
        for (var i = 2; ; i++) { var p = Path.Combine(dir, $"{name} ({i}){ext}"); if (!File.Exists(p)) return p; }
    }

    private async void UpdateAwake()
    {
        if (!_settings.Current.KeepAwake) { SetThreadExecutionState(EsContinuous); return; }
        try
        {
            var soon = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeMilliseconds();
            var need = !_running.IsEmpty || (await _repo.WithStatusAsync(RecStatus.Scheduled)).Any(r => r.ScheduledStart <= soon);
            SetThreadExecutionState(need ? EsContinuous | EsSystemRequired : EsContinuous);
        }
        catch (Exception ex) { _log?.LogDebug(ex, "Keep-awake update failed"); }
    }

    public void Dispose()
    {
        _timer.Stop();
        foreach (var c in _running.Values) c.Cancel();
        SetThreadExecutionState(EsContinuous);
    }
}
