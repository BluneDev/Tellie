using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Web;
using Makaretu.Dns;
using Tellie.App.Infrastructure;
using Tellie.Core.Backup;
using Tellie.Core.Models;
using Tellie.Core.Security;
using Tellie.Core.Sync;
using Tellie.Data;
using Tellie.Data.Services;

namespace Tellie.App.Services;

/// <summary>A master seen on the network.</summary>
public sealed record FoundMaster(string ServiceName, string DisplayName, IReadOnlyList<IPAddress> Addresses, int Port);

/// <summary>
/// Sync between Tellie boxes on one network (the Android app speaks the same protocol): one box is the master and shows a code once;
/// followers pair with it, then take its playlists at start, every six hours and on request. Playlists, categories, favourites, groups
/// and watch progress travel (what is watched on either box reaches the other within a few minutes); settings, PIN and recordings stay on each box. A follower is a copy of its master:
/// what is changed, undone or removed there is changed, undone or removed here, until the follower forgets it.
/// </summary>
public sealed class SyncService : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    private readonly SyncStateFile _file;
    private readonly ProviderRepository _repo;
    private readonly BackupService _backup;
    private readonly PlaylistSyncService _playlistSync;
    private readonly EpgService _epg;
    private readonly EpgRepository _guides;
    private readonly UserDataRepository _user;
    private static readonly TimeSpan HistoryEvery = TimeSpan.FromMinutes(5);
    private Timer? _historyTimer;
    private readonly ProviderCache _cache;
    private readonly ChannelIndex _index;
    private readonly ParentalService _parental;
    private readonly StatusService _status;
    private readonly SyncClient _client;
    private readonly object _gate = new();
    private readonly Dictionary<string, FoundMaster> _found = new();
    private readonly SemaphoreSlim _pulling = new(1, 1);
    private SyncServer? _server;
    private ServiceDiscovery? _mdns;
    private ServiceProfile? _profile;
    private Timer? _timer;

    public SyncService(SyncStateFile file, ProviderRepository repo, BackupService backup, PlaylistSyncService playlistSync, ProviderCache cache, ChannelIndex index,
                       ParentalService parental, StatusService status, HttpClient http, EpgService epg, EpgRepository guides, UserDataRepository user)
    {
        _epg = epg; _guides = guides; _user = user;
        _file = file; _repo = repo; _backup = backup; _playlistSync = playlistSync; _cache = cache; _index = index; _parental = parental; _status = status;
        _client = new SyncClient(http);
    }

    public event Action? Changed;
    public string Status { get; private set; } = "";
    public string DeviceName => Environment.MachineName;
    public SyncRole Role => _file.Load().Role;
    public SyncState State => _file.Load();
    public Pairing? OpenPairing => _server?.Pairing is { IsOpen: true } p ? p : null;
    /// <summary>"192.168.1.20:51234" for a follower to type when the master is not found by name.</summary>
    public string? MyAddress => _server == null ? null : $"{LocalAddresses().FirstOrDefault()?.ToString() ?? "this PC"}:{_server.Port}";

    /// <summary>What a phone scans to fill that address in by itself; null when there is none to give.</summary>
    public string? PairLink => MyAddress is { } a ? Core.Sync.PairLink.For(a, DeviceName) : null;

    public IReadOnlyList<FoundMaster> Found { get { lock (_gate) return _found.Values.OrderBy(f => f.DisplayName).ToList(); } }

    private void Say(string text) { Status = text; Changed?.Invoke(); }

    // ---- Role ---------------------------------------------------------------------------------------------------------

    public void Start()
    {
        switch (Role)
        {
            case SyncRole.Master: StartMaster(); break;
            case SyncRole.Follower: StartFollower(); break;
        }
    }

    public void SetRole(SyncRole role)
    {
        Stop();
        _file.Update(s => s.Role = role);
        Status = "";
        Start();
        Changed?.Invoke();
    }

    private void Stop()
    {
        _timer?.Dispose(); _timer = null;
        _historyTimer?.Dispose(); _historyTimer = null;
        if (_profile != null) { try { _mdns?.Unadvertise(_profile); } catch (Exception ex) when (ex is SocketException or InvalidOperationException) { } _profile = null; }
        try { _mdns?.Dispose(); } catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
        _mdns = null;
        _server?.Dispose(); _server = null;
        lock (_gate) _found.Clear();
    }

    private static IReadOnlyList<IPAddress> LocalAddresses()
    {
        try
        {
            return LanAddresses.Usable(NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => n.GetIPProperties())
                .SelectMany(p =>
                {
                    var routed = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    return p.UnicastAddresses.Select(u => u.Address)
                        .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254", StringComparison.Ordinal))
                        .Select(a => new LanAdapter(a, routed));
                }));
        }
        catch (NetworkInformationException) { return []; }
    }

    // ---- Master -------------------------------------------------------------------------------------------------------

    private void StartMaster()
    {
        try
        {
            _server = new SyncServer(
                id => { var f = _file.Load().Followers.FirstOrDefault(x => x.Id == id); return f == null ? null : SyncProtocol.FromHex(f.Key); },
                (id, key, name) => _file.Update(s => s.Followers.Add(new PairedFollower { Id = id, Name = name, Key = SyncProtocol.ToHex(key) })),
                BuildSnapshotJson,
                history: MergeFromFollowerAsync);
            _server.PairingStarted += _ => Say("Another box asked to pair. Read it the code shown here.");
            _server.FollowerPaired += n => { _status.Info($"{n} is paired"); Say($"{n} is paired. It can now take your lists."); };
            _server.Start(SyncProtocol.Port);
            _mdns = new ServiceDiscovery();
            _profile = new ServiceProfile(SyncProtocol.CleanName(DeviceName) + SyncProtocol.ServiceSuffix, SyncProtocol.Service, (ushort)_server.Port, LocalAddresses() is { Count: > 0 } mine ? mine : null);
            _mdns.Advertise(_profile);
            Say("Ready. On the other box, choose this PC to pair.");
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException or IOException)
        {
            Say("Could not start sharing: " + ex.Message);
        }
    }

    private async Task<string> BuildSnapshotJson(CancellationToken ct)
    {
        var list = await _repo.ListAsync(ct);
        var file = await _backup.BuildAsync(list, ct, forAndroid: true);
        var left = new List<string>();
        var json = SyncConverter.ToAndroid(file, list.Select(Login).ToList(), left).Encode();
        if (left.Count > 0) Say($"Lists sent. Not shared: {string.Join(", ", left)} (Jellyfin and Emby stay on this PC).");
        return json;
    }

    /// <summary>The login a follower needs for this playlist: Xtream and portal fields, or the ones inside an M3U address.</summary>
    internal static (string? User, string? Pass) Login(Provider p)
    {
        if (p.Type == ProviderType.M3u)
        {
            if (!Uri.TryCreate(p.Url, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Query)) return (null, null);
            var q = HttpUtility.ParseQueryString(u.Query);
            string? Get(string k) => q.AllKeys.Where(x => x != null).Where(x => x!.Equals(k, StringComparison.OrdinalIgnoreCase)).Select(x => q[x!]).FirstOrDefault();
            return (Get("username"), Get("password"));
        }
        return (p.Username, p.Password);
    }

    public void ForgetFollower(string id)
    {
        _file.Update(s => s.Followers.RemoveAll(f => f.Id == id));
        Say("Removed. That box will have to pair again.");
    }

    // ---- Follower -----------------------------------------------------------------------------------------------------

    private void StartFollower()
    {
        try
        {
            _mdns = new ServiceDiscovery();
            _mdns.ServiceInstanceDiscovered += (_, e) => Learn(e.Message, e.ServiceInstanceName.ToString());
            _mdns.Mdns.AnswerReceived += (_, e) => Learn(e.Message, null);
            _mdns.QueryServiceInstances(SyncProtocol.Service);
        }
        catch (Exception ex) when (ex is SocketException or InvalidOperationException) { Say("Could not look for other boxes: " + ex.Message); }
        _timer = new Timer(_ => { _ = PullAllAsync(quiet: true); }, null, TimeSpan.FromSeconds(8), Every);
        _historyTimer = new Timer(_ => { _ = ShareHistoryWithAllAsync(); }, null, HistoryEvery, HistoryEvery);
    }

    /// <summary>Takes what an answer says about boxes offering the service: their name, port and address.</summary>
    private void Learn(Message m, string? instance)
    {
        try
        {
            var records = m.Answers.Concat(m.AdditionalRecords).ToList();
            foreach (var srv in records.OfType<SRVRecord>().Where(r => r.Name.ToString().Contains(SyncProtocol.Service, StringComparison.OrdinalIgnoreCase)))
            {
                var addrs = records.OfType<AddressRecord>().Where(a => a.Name.Equals(srv.Target) && a.Address.AddressFamily == AddressFamily.InterNetwork).Select(a => a.Address).Distinct().ToList();
                var full = srv.Name.ToString();
                var display = System.Text.RegularExpressions.Regex.Replace(full.Split('.')[0], @"\\(\d{3})", m => ((char)int.Parse(m.Groups[1].Value)).ToString());
                bool changed;
                lock (_gate)
                {
                    var had = _found.TryGetValue(full, out var old);
                    if (!had || old!.Addresses.Count == 0) addrs = addrs.Count > 0 ? addrs : (old?.Addresses.ToList() ?? addrs);
                    var next = new FoundMaster(full, display, addrs, srv.Port);
                    changed = !had || old!.Port != srv.Port || old.Addresses.Count != addrs.Count;
                    _found[full] = next;
                }
                if (addrs.Count == 0) { try { _mdns?.Mdns.SendQuery(srv.Target, type: DnsType.A); } catch (Exception ex) when (ex is SocketException or InvalidOperationException) { } }
                if (changed) Changed?.Invoke();
            }
            foreach (var ptr in records.OfType<PTRRecord>().Where(r => r.Name.ToString().Contains(SyncProtocol.Service, StringComparison.OrdinalIgnoreCase)))
                try { _mdns?.Mdns.SendQuery(ptr.DomainName, type: DnsType.SRV); } catch (Exception ex) when (ex is SocketException or InvalidOperationException) { }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException) { }
    }

    /// <summary>The address of the master that answers: a box lists every adapter it has, including virtual ones, so each is tried briefly, home-network ranges first.</summary>
    private static async Task<string?> ReachableAsync(FoundMaster f, CancellationToken ct)
    {
        static int Rank(IPAddress a) { var s = a.ToString(); return s.StartsWith("192.168.", StringComparison.Ordinal) ? 0 : s.StartsWith("10.", StringComparison.Ordinal) ? 1 : 2; }
        foreach (var a in f.Addresses.OrderBy(Rank))
        {
            try
            {
                using var probe = CancellationTokenSource.CreateLinkedTokenSource(ct); probe.CancelAfter(2000);
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(a, f.Port, probe.Token);
                return $"http://{a}:{f.Port}/";
            }
            catch (Exception ex) when ((ex is SocketException or OperationCanceledException) && !ct.IsCancellationRequested) { }
        }
        return null;
    }

    /// <summary>Pairs with a master found on the network. <paramref name="askCode"/> shows its code prompt after the master has put one up.</summary>
    public async Task<bool> PairAsync(FoundMaster master, Func<string?> askCode, CancellationToken ct = default)
    {
        var b = await ReachableAsync(master, ct);
        if (b == null) { Say("That box was found but its address is not known yet. Try again in a moment, or add it by address."); return false; }
        return await PairAtAsync(new Uri(b), master.ServiceName, master.DisplayName, null, askCode, ct);
    }

    /// <summary>Pairs with a master typed in as "host:port" (shown on the master's screen).</summary>
    public async Task<bool> PairByAddressAsync(string hostPort, Func<string?> askCode, CancellationToken ct = default)
    {
        var text = hostPort.Trim();
        if (!Uri.TryCreate("http://" + text + "/", UriKind.Absolute, out var u) || u.IsDefaultPort) { Say("Type the address as shown on the other box, like 192.168.1.20:51234."); return false; }
        return await PairAtAsync(u, "address:" + text, text, text, askCode, ct);
    }

    private async Task<bool> PairAtAsync(Uri master, string serviceName, string name, string? address, Func<string?> askCode, CancellationToken ct)
    {
        try
        {
            Say($"Asking {name} to show a code…");
            await _client.HelloAsync(master, DeviceName, ct);
            var code = askCode();
            if (string.IsNullOrWhiteSpace(code)) { Say("Pairing cancelled."); return false; }
            var (id, key) = await _client.PairAsync(master, code, DeviceName, ct);
            _file.Update(s =>
            {
                // Pairing again with the same master must not forget what it gave; another master starts afresh.
                var gave = s.Masters.FirstOrDefault(m => m.ServiceName == serviceName || m.Name == name)?.Playlists;
                s.Masters.Clear(); // a box copies one master
                s.Masters.Add(new PairedMaster { ServiceName = serviceName, Name = name, FollowerId = id, Key = SyncProtocol.ToHex(key), Address = address, Playlists = gave });
            });
            Say($"Paired with {name}. Taking its lists…");
            await PullAsync(serviceName, ct);
            return true;
        }
        catch (SyncException ex) { Say(ex.Message); _status.Error(ex.Message); return false; }
    }

    public void ForgetMaster(string serviceName)
    {
        _file.Update(s => s.Masters.RemoveAll(m => m.ServiceName == serviceName));
        Say("Removed. Pair again to take its lists.");
    }

    public async Task PullAllAsync(bool quiet = false, CancellationToken ct = default)
    {
        foreach (var m in _file.Load().Masters.ToList()) await PullAsync(m.ServiceName, ct, quiet);
    }

    /// <summary>Takes the lists from one master and applies them. A master that cannot be reached is not an error when <paramref name="quiet"/>.</summary>
    public async Task PullAsync(string serviceName, CancellationToken ct = default, bool quiet = false)
    {
        var m = _file.Load().Masters.FirstOrDefault(x => x.ServiceName == serviceName);
        if (m == null) return;
        if (!await _pulling.WaitAsync(0, ct)) return;
        try
        {
            var at = await AddressOfAsync(m, ct);
            if (at == null) { if (!quiet) Say($"{m.Name} is not on the network right now."); return; }
            // Before the lists: the master's then already hold what was watched here.
            await ShareHistoryAsync(m, at, ct);

            // Asked for by hand, or first run of a version that applies lists differently: take everything again.
            var repair = m.Rev < ApplyRevision;
            // With nothing noted yet, take the lists even if unchanged, so that what this master gave gets noted.
            var (snap, hash) = await _client.PullAsync(at, m.FollowerId, SyncProtocol.FromHex(m.Key), repair || !quiet || m.Playlists == null ? null : m.Hash, ct);
            if (snap == null) { _file.Update(s => { var x = s.Masters.FirstOrDefault(y => y.ServiceName == serviceName); if (x != null) x.LastSyncUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }); if (!quiet) Say($"{m.Name} has nothing new."); else Changed?.Invoke(); return; }

            Say($"Taking lists from {m.Name}…");
            var got = SyncConverter.FromAndroid(snap);
            // Pairings made before a box copied one master only may hold several: nothing is taken away for those.
            var came = new HashSet<long>(m.Playlists ?? new());
            var (added, updated, removed, failed) = await ApplyAsync(got, ct, reload: repair, exact: _file.Load().Masters.Count == 1, came: came);
            _file.Update(s => { var x = s.Masters.FirstOrDefault(y => y.ServiceName == serviceName); if (x != null) { x.Hash = failed.Count == 0 ? hash : null; x.Playlists = came.ToList(); x.Rev = ApplyRevision; x.LastSyncUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } });
            var text = $"From {m.Name}: {added} added, {updated} updated{(removed > 0 ? $", {removed} removed" : "")}.";
            if (got.Skipped.Count > 0) text += $" Not used here: {string.Join(", ", got.Skipped)}.";
            if (failed.Count > 0) text += $" Could not load: {string.Join(", ", failed)}.";
            Say(text);
            if (added + updated + removed > 0) _status.Info(text);
        }
        catch (SyncException ex) { if (!quiet) { Say(ex.Message); _status.Error(ex.Message); } }
        finally { _pulling.Release(); }
    }

    private async Task<Uri?> AddressOfAsync(PairedMaster m, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(m.Address)) return Uri.TryCreate("http://" + m.Address + "/", UriKind.Absolute, out var typed) ? typed : null;
        FoundMaster? f; lock (_gate) _found.TryGetValue(m.ServiceName, out f);
        return f != null && await ReachableAsync(f, ct) is { } b ? new Uri(b) : null;
    }

    // ---- Watch history, both ways -------------------------------------------------------------------------------------

    private long _sharedAt = long.MinValue / 2;

    /// <summary>
    /// Trades watch history with the master now: as a film or episode is left, so another box can carry on from it, and as
    /// a title page opens. <paramref name="minGap"/> drops the request when one was made more recently than that.
    /// </summary>
    public async Task ShareHistoryNowAsync(TimeSpan minGap = default, CancellationToken ct = default)
    {
        if (Role != SyncRole.Follower || Environment.TickCount64 - Interlocked.Read(ref _sharedAt) < (long)minGap.TotalMilliseconds) return;
        Interlocked.Exchange(ref _sharedAt, Environment.TickCount64);
        await _pulling.WaitAsync(ct);
        try
        {
            foreach (var m in _file.Load().Masters.ToList())
                if (await AddressOfAsync(m, ct) is { } at) await ShareHistoryAsync(m, at, ct);
        }
        finally { _pulling.Release(); }
    }

    private async Task ShareHistoryWithAllAsync(CancellationToken ct = default)
    {
        if (!await _pulling.WaitAsync(0, ct)) return;
        try
        {
            foreach (var m in _file.Load().Masters.ToList())
                if (await AddressOfAsync(m, ct) is { } at) await ShareHistoryAsync(m, at, ct);
        }
        finally { _pulling.Release(); }
    }

    /// <summary>A follower's side: sends what is new here and takes in what the master answers. Quiet when it fails; it is tried again.</summary>
    private async Task ShareHistoryAsync(PairedMaster m, Uri at, CancellationToken ct)
    {
        try
        {
            var sentAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var mine = await HistoryAsync(m.HistorySent, ct);
            mine.Since = m.HistorySince;
            var theirs = await _client.HistoryAsync(at, m.FollowerId, SyncProtocol.FromHex(m.Key), mine, ct);
            if (theirs == null) return;
            await MergeAsync(theirs, ct);
            _file.Update(s => { var x = s.Masters.FirstOrDefault(y => y.ServiceName == m.ServiceName); if (x != null) { x.HistorySent = sentAt; x.HistorySince = theirs.Now; } });
        }
        catch (Exception ex) when (ex is SyncException or Microsoft.Data.Sqlite.SqliteException) { }
    }

    /// <summary>The master's side of the same exchange.</summary>
    private async Task<WHistory> MergeFromFollowerAsync(WHistory theirs, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await MergeAsync(theirs, ct);
        var mine = await HistoryAsync(theirs.Since <= 0 ? 0 : theirs.Since - WHistory.Overlap, ct);
        mine.Now = now;
        return mine;
    }

    internal async Task<WHistory> HistoryAsync(long since, CancellationToken ct = default)
    {
        var history = new WHistory();
        foreach (var p in await _repo.ListAsync(ct))
        {
            if (p.Type is not (ProviderType.Xtream or ProviderType.M3u or ProviderType.Stalker or ProviderType.Dispatcharr)) continue;
            var progress = await _user.ProgressSinceAsync(p.Id, since);
            var recent = await _user.RecentSinceAsync(p.Id, since);
            if (progress.Count == 0 && recent.Count == 0) continue;
            history.Playlists.Add(new WHistoryPlaylist
            {
                Type = p.Type.ToString().ToUpperInvariant(), Name = p.Name, Login = WHistory.LoginHash(Login(p).User),
                Url = p.Type == ProviderType.Xtream ? Core.Xtream.XtreamClient.NormaliseBase(p.Url) : UrlLogin.Strip(p.Url),
                Progress = progress.Select(x => new WProgress(x.Kind.ToUpperInvariant(), x.RemoteId, x.Episode, x.PositionMs, x.DurationMs, x.UpdatedAt, x.Completed)).ToList(),
                Recent = recent.Select(x => new WRecent(x.Channel, x.WatchedAt)).ToList(),
            });
        }
        return history;
    }

    /// <summary>Takes another box's history into the playlists here that are the same as its own.</summary>
    internal async Task MergeAsync(WHistory history, CancellationToken ct = default)
    {
        var all = await _repo.ListAsync(ct);
        var changed = false;
        foreach (var w in history.Playlists)
        {
            var same = all.Where(p => p.Type.ToString().Equals(w.Type, StringComparison.OrdinalIgnoreCase) && Address(p.Type, p.Url) == Address(p.Type, w.Url)
                                      && (w.Login.Length == 0 || WHistory.LoginHash(Login(p).User) == w.Login)).ToList();
            var mine = same.FirstOrDefault(p => string.Equals(p.Name, w.Name, StringComparison.OrdinalIgnoreCase)) ?? same.FirstOrDefault();
            if (mine == null) continue;
            changed |= await _user.MergeHistoryAsync(mine.Id,
                w.Progress.Select(x => new BProgress(x.Kind.Equals("MOVIE", StringComparison.OrdinalIgnoreCase) ? "Movie" : "Series", x.RemoteId, x.Episode, x.PositionMs, x.DurationMs, x.UpdatedAt, x.Completed)).ToList(),
                w.Recent.Select(x => (x.Channel, x.WatchedAt)).ToList());
        }
        if (changed) await Ui.RunAsync(_index.NotifyHistoryChanged);
    }

    private static string Address(ProviderType type, string url) => type switch
    {
        ProviderType.Xtream => Core.Xtream.XtreamClient.NormaliseBase(url).TrimEnd('/').ToLowerInvariant(),
        ProviderType.M3u => UrlLogin.Strip(url),
        _ => url.TrimEnd('/').ToLowerInvariant(),
    };

    /// <summary>Goes up when a follower has to take everything again, to put right what an older version did with it.</summary>
    private const int ApplyRevision = 2;

    /// <summary>
    /// Adds the playlists that are new here, brings the others in line and fetches their TV guides.
    /// <paramref name="reload"/> downloads the lists of the ones already here again too.
    /// <paramref name="exact"/> makes what it gave a copy: hidden, renamed and favourite things are replaced, not added to,
    /// and a playlist it gave and no longer has goes. <paramref name="came"/> holds the playlists it has given, and is kept
    /// up to date here: one added on this box is never among them, so never removed.
    /// </summary>
    internal async Task<(int Added, int Updated, int Removed, List<string> Failed)> ApplyAsync(ReceivedSnapshot got, CancellationToken ct, bool reload = false, bool exact = true, HashSet<long>? came = null)
    {
        var added = 0; var updated = 0; var failed = new List<string>(); var taken = new List<long>();
        var applied = new List<(Core.Backup.BPlaylist, long)>();
        var here = await _repo.ListAsync(ct);
        came ??= new();
        came.IntersectWith(here.Select(p => p.Id)); // some may have been deleted on this box
        var mine = Match(here, got.Playlists);
        foreach (var r in got.Playlists)
        {
            ct.ThrowIfCancellationRequested();
            var b = r.Playlist;
            try
            {
                if (!Enum.TryParse<ProviderType>(b.Type, out var type)) continue;
                if (mine.TryGetValue(r, out var existing))
                {
                    came.Add(existing.Id);
                    var (url, user, pass, guides) = (existing.Url, existing.Username, existing.Password, existing.EpgUrls);
                    Update(existing, b, r, exact);
                    await _repo.SaveAsync(existing, ct);
                    if (reload || url != existing.Url || user != existing.Username || pass != existing.Password) await _playlistSync.SyncAsync(existing.Id, null, ct);
                    else if (guides != existing.EpgUrls) await AddGuidesAsync(existing);
                    await _backup.ApplyUserDataAsync(existing.Id, b, ct, replace: exact);
                    taken.Add(existing.Id);
                    applied.Add((b, existing.Id));
                    updated++;
                }
                else
                {
                    var id = await _backup.CreateProviderAsync(b, r.Username, r.Password, ct);
                    came.Add(id);
                    await _playlistSync.SyncAsync(id, null, ct);
                    await _backup.ApplyUserDataAsync(id, b, ct);
                    taken.Add(id);
                    applied.Add((b, id));
                    added++;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) // one playlist must not stop the rest
            { failed.Add($"{b.Name} ({ex.Message})"); }
        }
        await _backup.ApplyOtherPlaylistsAsync(applied, ct); // a category may hold channels of a playlist taken after its own
        var removed = 0;
        // Not on a master that sent nothing (it may only just have been set up), nor while something failed: a playlist that
        // could not be taken must not cost the one here.
        if (exact && got.Playlists.Count > 0 && failed.Count == 0)
            foreach (var gone in here.Where(p => came.Contains(p.Id) && !mine.ContainsValue(p)))
            {
                await _repo.DeleteAsync(gone.Id, ct);
                came.Remove(gone.Id);
                removed++;
            }
        await Ui.RunAsync(() => { _cache.Invalidate(); _index.Invalidate(); _parental.InvalidateLocks(); _index.NotifyCatalogueChanged(); });

        // The lists are up; now their guides, which would otherwise wait for the next round of upkeep.
        var guidesCame = false;
        foreach (var id in taken)
        {
            Say("Getting the TV guide…");
            try { guidesCame |= await _epg.RefreshAsync(id, force: false, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { failed.Add($"a TV guide ({ex.Message})"); }
        }
        if (guidesCame) await Ui.RunAsync(() => { _index.Invalidate(); _index.NotifyGuideChanged(); });
        return (added, updated, removed, failed);
    }

    private async Task AddGuidesAsync(Provider p)
    {
        var fromPlaylist = (await _guides.GetSourcesAsync(p.Id)).Where(s => s.Origin == "PLAYLIST").Select(s => s.Url).ToList();
        await _epg.EnsureSourcesAsync(p, fromPlaylist);
    }

    /// <summary>
    /// Which playlist here each of the master's is, each one claimed once. Two on one server with different logins are two playlists
    /// unless their names agree (a login that was changed).
    /// </summary>
    private static Dictionary<ReceivedPlaylist, Provider> Match(List<Provider> all, List<ReceivedPlaylist> got)
    {
        bool SameAddress(Provider p, BPlaylist b) => p.Type.ToString() == b.Type && Address(p.Type, p.Url) == Address(p.Type, b.Url);
        static bool SameLogin(Provider p, ReceivedPlaylist r) => r.Username == null || string.Equals(Login(p).User ?? "", r.Username, StringComparison.Ordinal);
        static bool SameName(Provider p, BPlaylist b) => string.Equals(p.Name, b.Name, StringComparison.OrdinalIgnoreCase);

        var found = new Dictionary<ReceivedPlaylist, Provider>(ReferenceEqualityComparer.Instance);
        var free = all.ToList();
        void Claim(Func<Provider, ReceivedPlaylist, bool> fits)
        {
            foreach (var r in got)
                if (!found.ContainsKey(r) && free.FirstOrDefault(p => SameAddress(p, r.Playlist) && fits(p, r)) is { } p) { found[r] = p; free.Remove(p); }
        }
        Claim((p, r) => SameLogin(p, r) && SameName(p, r.Playlist));
        Claim(SameLogin);
        Claim((p, r) => SameName(p, r.Playlist));
        return found;
    }

    private static void Update(Provider p, BPlaylist b, ReceivedPlaylist r, bool exact)
    {
        p.Name = b.Name; p.UserAgent = b.UserAgent;
        p.StreamFormat = Enum.TryParse<StreamFormat>(b.StreamFormat, out var f) ? f : p.StreamFormat;
        p.NameStrip = b.NameStrip; p.CategoryStrip = b.CategoryStrip; p.ContentOff = b.ContentOff; p.Enabled = b.Enabled; p.MergeOn = b.MergeOn; p.CatchUpOffsetMinutes = b.CatchUpOffsetMinutes; p.HideNewCategories = b.HideNewCategories;
        // A copy has the master's guides and no others; otherwise they join this box's own.
        var guides = exact ? new List<string>() : p.ExtraEpgUrls.ToList();
        guides.AddRange(b.EpgSources.Select(e => UrlLogin.Fill(e.Url, r.Username ?? "", r.Password ?? "")).Where(u => u != EpgService.PlutoGuideUrl && !guides.Contains(u)).Distinct());
        p.EpgUrls = string.Join('\n', guides);
        if (r.Username != null)
        {
            if (p.Type == ProviderType.M3u && UrlLogin.HasTokens(b.Url)) p.Url = UrlLogin.Fill(b.Url, r.Username, r.Password ?? "");
            else if (p.Type == ProviderType.Xtream) { p.Username = r.Username; p.Password = r.Password; }
            else if (p.Type == ProviderType.Stalker) p.Username = r.Username;
            else if (p.Type == ProviderType.Dispatcharr) p.Password = r.Password;
        }
    }

    public void Dispose() => Stop();
}
