using System.Net;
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
/// and watch progress travel; settings, PIN and recordings stay on each box. A follower adds and updates playlists and never removes one.
/// </summary>
public sealed class SyncService : IDisposable
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    private readonly SyncStateFile _file;
    private readonly ProviderRepository _repo;
    private readonly BackupService _backup;
    private readonly PlaylistSyncService _playlistSync;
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
                       ParentalService parental, StatusService status, HttpClient http)
    {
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
        if (_profile != null) { try { _mdns?.Unadvertise(_profile); } catch (Exception ex) when (ex is SocketException or InvalidOperationException) { } _profile = null; }
        try { _mdns?.Dispose(); } catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { }
        _mdns = null;
        _server?.Dispose(); _server = null;
        lock (_gate) _found.Clear();
    }

    private static IEnumerable<IPAddress> LocalAddresses() => Dns.GetHostAddresses(Dns.GetHostName())
        .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && !a.ToString().StartsWith("169.254", StringComparison.Ordinal));

    // ---- Master -------------------------------------------------------------------------------------------------------

    private void StartMaster()
    {
        try
        {
            _server = new SyncServer(
                id => { var f = _file.Load().Followers.FirstOrDefault(x => x.Id == id); return f == null ? null : SyncProtocol.FromHex(f.Key); },
                (id, key, name) => _file.Update(s => s.Followers.Add(new PairedFollower { Id = id, Name = name, Key = SyncProtocol.ToHex(key) })),
                BuildSnapshotJson);
            _server.PairingStarted += _ => Say("Another box asked to pair. Read it the code shown here.");
            _server.FollowerPaired += n => { _status.Info($"{n} is paired"); Say($"{n} is paired. It can now take your lists."); };
            _server.Start();
            _mdns = new ServiceDiscovery();
            _profile = new ServiceProfile(SyncProtocol.CleanName(DeviceName) + SyncProtocol.ServiceSuffix, SyncProtocol.Service, (ushort)_server.Port);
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
        var file = await _backup.BuildAsync(list, ct);
        return SyncConverter.ToAndroid(file, list.Select(Login).ToList()).Encode();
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
                s.Masters.RemoveAll(m => m.ServiceName == serviceName);
                s.Masters.Add(new PairedMaster { ServiceName = serviceName, Name = name, FollowerId = id, Key = SyncProtocol.ToHex(key), Address = address });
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
            Uri? at = null;
            if (!string.IsNullOrEmpty(m.Address)) Uri.TryCreate("http://" + m.Address + "/", UriKind.Absolute, out at);
            else { FoundMaster? f; lock (_gate) _found.TryGetValue(serviceName, out f); if (f != null && await ReachableAsync(f, ct) is { } b) at = new Uri(b); }
            if (at == null) { if (!quiet) Say($"{m.Name} is not on the network right now."); return; }

            var (snap, hash) = await _client.PullAsync(at, m.FollowerId, SyncProtocol.FromHex(m.Key), m.Hash, ct);
            if (snap == null) { _file.Update(s => { var x = s.Masters.FirstOrDefault(y => y.ServiceName == serviceName); if (x != null) x.LastSyncUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }); if (!quiet) Say($"{m.Name} has nothing new."); else Changed?.Invoke(); return; }

            Say($"Taking lists from {m.Name}…");
            var got = SyncConverter.FromAndroid(snap);
            var (added, updated, failed) = await ApplyAsync(got, ct);
            _file.Update(s => { var x = s.Masters.FirstOrDefault(y => y.ServiceName == serviceName); if (x != null) { x.Hash = failed.Count == 0 ? hash : null; x.LastSyncUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } });
            var text = $"From {m.Name}: {added} added, {updated} updated.";
            if (got.Skipped.Count > 0) text += $" Not used here: {string.Join(", ", got.Skipped)}.";
            if (failed.Count > 0) text += $" Could not load: {string.Join(", ", failed)}.";
            Say(text);
            if (added + updated > 0) _status.Info(text);
        }
        catch (SyncException ex) { if (!quiet) { Say(ex.Message); _status.Error(ex.Message); } }
        finally { _pulling.Release(); }
    }

    /// <summary>Adds the playlists that are new here and brings the others in line. Nothing is removed.</summary>
    internal async Task<(int Added, int Updated, List<string> Failed)> ApplyAsync(ReceivedSnapshot got, CancellationToken ct)
    {
        var added = 0; var updated = 0; var failed = new List<string>();
        foreach (var r in got.Playlists)
        {
            ct.ThrowIfCancellationRequested();
            var b = r.Playlist;
            try
            {
                if (!Enum.TryParse<ProviderType>(b.Type, out var type)) continue;
                var existing = Match(await _repo.ListAsync(ct), type, b, r.Username);
                if (existing != null)
                {
                    Update(existing, b, r);
                    await _repo.SaveAsync(existing, ct);
                    await _backup.ApplyUserDataAsync(existing.Id, b, ct);
                    updated++;
                }
                else
                {
                    var id = await _backup.CreateProviderAsync(b, r.Username, r.Password, ct);
                    await _playlistSync.SyncAsync(id, null, ct);
                    await _backup.ApplyUserDataAsync(id, b, ct);
                    added++;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or Core.Xtream.XtreamAuthException or IOException)
            { failed.Add($"{b.Name} ({ex.Message})"); }
        }
        await System.Windows.Application.Current.Dispatcher.InvokeAsync(() => { _cache.Invalidate(); _index.Invalidate(); _parental.InvalidateLocks(); _index.NotifyCatalogueChanged(); });
        return (added, updated, failed);
    }

    private static Provider? Match(List<Provider> all, ProviderType type, BPlaylist b, string? user)
    {
        string Key(Provider p) => p.Type switch
        {
            ProviderType.Xtream => Core.Xtream.XtreamClient.NormaliseBase(p.Url).TrimEnd('/').ToLowerInvariant(),
            ProviderType.M3u => UrlLogin.Strip(p.Url),
            _ => p.Url.TrimEnd('/').ToLowerInvariant(),
        };
        var want = type == ProviderType.Xtream ? Core.Xtream.XtreamClient.NormaliseBase(b.Url).TrimEnd('/').ToLowerInvariant() : type == ProviderType.M3u ? b.Url : b.Url.TrimEnd('/').ToLowerInvariant();
        var same = all.Where(p => p.Type == type && Key(p) == want).ToList();
        if (user != null) { var byLogin = same.Where(p => string.Equals(Login(p).User, user, StringComparison.Ordinal)).ToList(); if (byLogin.Count > 0) same = byLogin; }
        return same.FirstOrDefault(p => string.Equals(p.Name, b.Name, StringComparison.OrdinalIgnoreCase)) ?? same.FirstOrDefault();
    }

    private static void Update(Provider p, BPlaylist b, ReceivedPlaylist r)
    {
        p.Name = b.Name; p.UserAgent = b.UserAgent;
        p.StreamFormat = Enum.TryParse<StreamFormat>(b.StreamFormat, out var f) ? f : p.StreamFormat;
        p.NameStrip = b.NameStrip; p.CategoryStrip = b.CategoryStrip; p.ContentOff = b.ContentOff; p.Enabled = b.Enabled; p.MergeOn = b.MergeOn; p.CatchUpOffsetMinutes = b.CatchUpOffsetMinutes;
        if (r.Username != null)
        {
            if (p.Type == ProviderType.M3u && UrlLogin.HasTokens(b.Url)) p.Url = UrlLogin.Fill(b.Url, r.Username, r.Password ?? "");
            else if (p.Type == ProviderType.Xtream) { p.Username = r.Username; p.Password = r.Password; }
            else if (p.Type == ProviderType.Stalker) p.Username = r.Username;
        }
    }

    public void Dispose() => Stop();
}
