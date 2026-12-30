using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Jellyfin;
using Tellie.Core.Models;
using Tellie.Core.Stalker;
using Tellie.Data;
using Tellie.Data.Services;
using Microsoft.Extensions.Logging;

namespace Tellie.App.ViewModels;

public sealed partial class PlaylistItem : ObservableObject
{
    public Provider Provider { get; }
    public PlaylistItem(Provider p) { Provider = p; _nameStrip = p.NameStrip; _categoryStrip = p.CategoryStrip; }
    /// <summary>Words to take out of names, as typed in Settings and not yet applied.</summary>
    [ObservableProperty] private string _nameStrip;
    [ObservableProperty] private string _categoryStrip;
    public string Name => Provider.Name;
    public string Kind => Provider.Type switch { ProviderType.Xtream => "Xtream", ProviderType.Jellyfin => "Jellyfin", ProviderType.Dispatcharr => "Dispatcharr", ProviderType.Emby => "Emby", ProviderType.Stalker => "Stalker portal", _ => "M3U" };
    public string LastSync => Provider.LastSync is long ms ? "Updated " + DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("g") : "Never updated";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _busy;
    /// <summary>Set when the playlist is being removed, so an update stopped for that reason is not reported as a failure.</summary>
    public bool Removing { get; set; }
}

public sealed partial class PlaylistsViewModel : ObservableObject
{
    private readonly ProviderRepository _repo;
    private readonly ProviderCache _cache;
    private readonly PlaylistSyncService _sync;
    private readonly EpgService _epg;
    private readonly ChannelIndex _index;
    private readonly ParentalService _parental;
    private readonly StatusService _status;
    private readonly HttpClient _http;
    private readonly BackupService _backup;
    private readonly ILogger<PlaylistsViewModel>? _log;
    public event Action? CatalogueChanged;

    public ObservableCollection<PlaylistItem> Items { get; } = new();

    /// <summary>The first source added is a Jellyfin or Emby server, which has no live TV: the person is better off on Movies.</summary>
    public event Action? FirstMediaServerAdded;

    // Add / edit form
    [ObservableProperty] private bool _formOpen;
    [ObservableProperty] private bool _allowSelfSigned;
    [ObservableProperty] private long _editingId;
    [ObservableProperty] private string _name = "";
    /// <summary>What the form is for. The form shows only the fields that type needs.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsXtream), nameof(IsM3u), nameof(IsMediaServer), nameof(IsStalker), nameof(IsDispatcharr))]
    private ProviderType _sourceType = ProviderType.Xtream;
    public bool IsXtream => SourceType == ProviderType.Xtream;
    public bool IsM3u => SourceType == ProviderType.M3u;
    public bool IsMediaServer => SourceType is ProviderType.Jellyfin or ProviderType.Emby;
    public bool IsStalker => SourceType == ProviderType.Stalker;
    public bool IsDispatcharr => SourceType == ProviderType.Dispatcharr;
    [ObservableProperty] private string _serial = "";
    [ObservableProperty] private string _deviceId = "";
    [ObservableProperty] private string _deviceId2 = "";
    [ObservableProperty] private string _model = "";
    [ObservableProperty] private string _url = "";
    [ObservableProperty] private string _username = "";
    [ObservableProperty] private string _password = "";
    [ObservableProperty] private string _userAgent = "";
    [ObservableProperty] private bool _hls;
    [ObservableProperty] private string _extraGuides = "";
    [ObservableProperty] private bool _loadLive = true;
    [ObservableProperty] private bool _loadMovies = true;
    [ObservableProperty] private bool _loadSeries = true;
    [ObservableProperty] private int _catchUpOffset;
    [ObservableProperty] private string _formError = "";
    [ObservableProperty] private bool _isEmpty = true;

    public PlaylistsViewModel(ProviderRepository repo, ProviderCache cache, PlaylistSyncService sync, ChannelIndex index, ParentalService parental, StatusService status, HttpClient http, BackupService backup, EpgService epg, ILogger<PlaylistsViewModel>? log = null)
    { _epg = epg; _backup = backup; _http = http; _repo = repo; _cache = cache; _sync = sync; _index = index; _parental = parental; _status = status; _log = log; CatalogueChanged += _index.NotifyCatalogueChanged; _ = ReloadAsync(); }

    public async Task ReloadAsync()
    {
        _cache.Invalidate();
        var list = await _cache.AllAsync();
        Items.Clear();
        foreach (var p in list) Items.Add(new PlaylistItem(p));
        IsEmpty = Items.Count == 0;
    }

    [RelayCommand]
    private void New()
    {
        EditingId = 0; Name = ""; SourceType = ProviderType.Xtream; Url = ""; Username = ""; Password = ""; UserAgent = ""; Hls = false;
        Serial = DeviceId = DeviceId2 = Model = "";
        AllowSelfSigned = false;
        ExtraGuides = ""; LoadLive = LoadMovies = LoadSeries = true; CatchUpOffset = 0; FormError = ""; FormOpen = true;
    }

    [RelayCommand]
    private void Edit(PlaylistItem item)
    {
        var p = item.Provider;
        EditingId = p.Id; Name = p.Name; SourceType = p.Type; Url = p.Url; Username = p.Username ?? ""; Password = p.Password ?? "";
        Serial = DeviceId = DeviceId2 = Model = "";
        if (p.Type == ProviderType.Stalker)
        {
            // The box details are kept packed in the password; the form shows them as separate boxes.
            var login = StalkerLogin.From(p.Username, p.Password);
            Username = login.Mac; Password = ""; Serial = login.Serial ?? ""; DeviceId = login.DeviceId ?? ""; DeviceId2 = login.DeviceId2 ?? ""; Model = login.Model ?? "";
        }
        // A server's saved sign-in is a token, not something to show: empty boxes mean "keep it".
        else if (p.Type is ProviderType.Jellyfin or ProviderType.Emby) { Username = ""; Password = ""; }
        UserAgent = p.UserAgent ?? ""; Hls = p.StreamFormat == StreamFormat.Hls; ExtraGuides = p.EpgUrls;
        LoadLive = p.Loads(Kind.Live); LoadMovies = p.Loads(Kind.Movie); LoadSeries = p.Loads(Kind.Series); CatchUpOffset = p.CatchUpOffsetMinutes;
        AllowSelfSigned = p.AllowSelfSigned;
        FormError = ""; FormOpen = true;
    }

    /// <summary>The name for a source the person did not name: the server's host for an address, the file's name for a file.</summary>
    public static string DefaultName(string url)
    {
        url = (url ?? "").Trim();
        if (url.Length == 0) return "Playlist";
        if (url.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.Length > 0) return u.Host;
        var file = Path.GetFileNameWithoutExtension(url.Replace('\\', '/').TrimEnd('/'));
        return file.Length > 0 ? file : "Playlist";
    }

    [RelayCommand] private void Cancel() => FormOpen = false;

    [RelayCommand]
    private async Task Save()
    {
        FormError = "";
        if (string.IsNullOrWhiteSpace(Url))
        {
            FormError = SourceType switch
            {
                ProviderType.Xtream => "Enter the server address.", ProviderType.Stalker => "Enter the portal address, for example http://portal.example.com/c/",
                ProviderType.Jellyfin or ProviderType.Emby => "Enter the server address, for example nas:8096.",
                ProviderType.Dispatcharr => "Enter the server address, for example http://192.168.1.10:9191", _ => "Enter the playlist address or choose a file.",
            };
            return;
        }
        if (IsXtream && (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))) { FormError = "An Xtream playlist needs a username and password."; return; }
        if (IsStalker && !StalkerAddress.IsValidMac(Username)) { FormError = "Enter the MAC address of your box, like 00:1A:79:12:34:56."; return; }
        var existing = EditingId != 0 ? await _repo.GetAsync(EditingId) : null;
        var keepsSignIn = IsMediaServer && existing is { Type: ProviderType.Jellyfin or ProviderType.Emby } && string.IsNullOrWhiteSpace(Username) && string.IsNullOrEmpty(Password);
        if (IsMediaServer && !keepsSignIn && (string.IsNullOrWhiteSpace(Username) || string.IsNullOrEmpty(Password))) { FormError = "Enter the username and password you use on the server."; return; }
        if ((IsXtream || IsStalker) && !Url.Contains("://")) Url = "http://" + Url.Trim();
        if (IsDispatcharr) Url = Tellie.Core.Dispatcharr.DispatcharrClient.BaseOf(Url);
        var off = new List<string>();
        if (!LoadLive || IsMediaServer) off.Add(nameof(Kind.Live)); if (!LoadMovies) off.Add(nameof(Kind.Movie)); if (!LoadSeries) off.Add(nameof(Kind.Series));
        var p = existing ?? new Provider();
        p.Name = string.IsNullOrWhiteSpace(Name) ? DefaultName(Url) : Name.Trim();
        p.Type = SourceType;
        p.Url = Url.Trim();
        switch (SourceType)
        {
            case ProviderType.Xtream: p.Username = Username.Trim(); p.Password = Password; break;
            case ProviderType.Stalker:
                p.Username = Username.Trim().ToUpperInvariant();
                p.Password = new StalkerLogin(p.Username, Serial, DeviceId, DeviceId2, Model).Packed();
                break;
            case ProviderType.Jellyfin or ProviderType.Emby:
                if (!keepsSignIn)
                {
                    // Signs in now; only the token is kept, never the password that was typed.
                    try
                    {
                        var client = StreamLinks.MediaClient(_http, Url, SourceType == ProviderType.Emby);
                        var (address, serverName) = await client.ResolveAsync();
                        var session = await client.SignInAsync(Username.Trim(), Password);
                        p.Url = address; p.Username = session.UserId; p.Password = session.Token;
                        if (string.IsNullOrWhiteSpace(Name)) p.Name = serverName;
                    }
                    catch (JellyfinException ex) { FormError = ex.Message == "Wrong username or password." ? ex.Message : "That address did not answer like a " + SourceType + " server. " + ex.Message; return; }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or UriFormatException)
                    { FormError = "Could not reach the server: " + ex.Message; return; }
                }
                break;
            case ProviderType.Dispatcharr: p.Username = null; p.Password = string.IsNullOrWhiteSpace(Password) ? null : Password.Trim(); break;
            default: p.Username = null; p.Password = null; break;
        }
        p.UserAgent = string.IsNullOrWhiteSpace(UserAgent) ? null : UserAgent.Trim();
        p.StreamFormat = IsXtream && Hls ? StreamFormat.Hls : StreamFormat.Ts;
        p.EpgUrls = ExtraGuides.Trim(); p.ContentOff = string.Join(",", off); p.CatchUpOffsetMinutes = CatchUpOffset;
        p.AllowSelfSigned = AllowSelfSigned;
        var firstSource = existing == null && Items.Count == 0;
        var id = await _repo.SaveAsync(p);
        FormOpen = false;
        await ReloadAsync();
        var item = Items.FirstOrDefault(i => i.Provider.Id == id);
        if (item != null) await SyncOne(item);
        if (p.Type == ProviderType.Dispatcharr) await SayWhereItRecordsAsync(p);
        if (firstSource && p.Type is ProviderType.Jellyfin or ProviderType.Emby) FirstMediaServerAdded?.Invoke();
    }

    /// <summary>Tries the API key, so that a wrong one is found now and not when something fails to record.</summary>
    private async Task SayWhereItRecordsAsync(Provider p)
    {
        if (p.Password == null) { _status.Info("Recordings of this playlist are made on this computer. Add an API key to record on the server."); return; }
        var client = new Tellie.Core.Dispatcharr.DispatcharrClient(Tellie.Core.Dispatcharr.DispatcharrClient.NoRedirects, p.Url, p.Password);
        switch (await client.CheckAsync())
        {
            case Tellie.Core.Dispatcharr.DispatcharrAccess.Ok: _status.Info("Ready: the server records this playlist's channels."); break;
            case Tellie.Core.Dispatcharr.DispatcharrAccess.KeyRefused: _status.Error("The Dispatcharr server refused the API key. Recordings are made on this computer."); break;
            case Tellie.Core.Dispatcharr.DispatcharrAccess.NoRecordings: _status.Error("This Dispatcharr user is not allowed to manage recordings. They are made on this computer."); break;
            default: _status.Error("Cannot reach the Dispatcharr API at that address."); break;
        }
    }

    [RelayCommand]
    private async Task Delete(PlaylistItem item)
    {
        if (!Dialogs.Confirm("Remove playlist", $"Remove \"{item.Name}\" and everything loaded from it (channels, movies, favourites, recordings schedule)? Your recordings on disk are kept.", "Remove")) return;
        // An update still running would keep writing rows for a playlist that is going: stop it and wait for it to let go first.
        item.Removing = true;
        await _sync.CancelAsync(item.Provider.Id);
        await _repo.DeleteAsync(item.Provider.Id);
        await ReloadAsync(); _index.Invalidate(); _parental.InvalidateLocks(); CatalogueChanged?.Invoke();
        _status.Info($"Removed {item.Name}");
    }

    [RelayCommand] private async Task Refresh(PlaylistItem item) => await SyncOne(item);

    /// <summary>Moves a playlist one place up (-1) or down (+1) in the list.</summary>
    public async Task MoveAsync(PlaylistItem item, int direction)
    {
        var at = Items.IndexOf(item);
        if (at < 0 || at + direction < 0 || at + direction >= Items.Count) { _status.Info(direction < 0 ? $"{item.Name} is already first" : $"{item.Name} is already last"); return; }
        await _repo.MoveAsync(item.Provider.Id, direction);
        await ReloadAsync();
        _status.Info(direction < 0 ? $"Moved {item.Name} up" : $"Moved {item.Name} down");
    }

    /// <summary>Switches channels, films or series on or off for one playlist. Off removes them; on downloads them (the others are left as they are).</summary>
    public async Task SetKindAsync(PlaylistItem item, Kind kind, bool on)
    {
        var off = item.Provider.ContentOff.Split(",", StringSplitOptions.RemoveEmptyEntries).Where(x => x != kind.ToString()).ToList();
        if (!on) off.Add(kind.ToString());
        item.Provider.ContentOff = string.Join(",", off);
        await _repo.SaveAsync(item.Provider);
        if (on) await SyncOne(item);
        else await _sync.DropKindAsync(item.Provider.Id, kind);
        await ReloadAsync(); _index.Invalidate(); CatalogueChanged?.Invoke();
    }

    [RelayCommand]
    private async Task RefreshAll()
    {
        var all = Items.Where(i => i.Provider.Enabled).ToList();
        if (all.Count == 0) return;
        await SaveSafetyBackupAsync();
        foreach (var i in all) await SyncOne(i);
    }

    /// <summary>Before every playlist is downloaded again: a copy of the lists and settings (never logins) to go back to, and where it is.</summary>
    private async Task SaveSafetyBackupAsync()
    {
        try
        {
            var dir = AppPaths.SafetyBackups;
            var path = Path.Combine(dir, $"Tellie-before-update-{DateTime.Now:yyyy-MM-dd-HHmmss}.tellie-backup.json");
            await _backup.SaveToFileAsync(path);
            _status.Info("Backup saved before updating: " + path);
            // Keep the last five so the folder does not grow for ever.
            foreach (var old in new DirectoryInfo(dir).GetFiles("Tellie-before-update-*.tellie-backup.json").OrderByDescending(f => f.Name).Skip(5)) old.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.LogWarning(ex, "Backup before updating failed");
            _status.Error("Could not save a backup first (" + ex.Message + "). Updating anyway.");
        }
    }

    [RelayCommand]
    private async Task Toggle(PlaylistItem item)
    {
        item.Provider.Enabled = !item.Provider.Enabled;
        await _repo.SaveAsync(item.Provider);
        await ReloadAsync(); _index.Invalidate(); CatalogueChanged?.Invoke();
    }

    [RelayCommand]
    private async Task ToggleHideNew(PlaylistItem item)
    {
        item.Provider.HideNewCategories = !item.Provider.HideNewCategories;
        await _repo.SaveAsync(item.Provider);
        await ReloadAsync();
    }

    /// <summary>Saves the words to remove and downloads the playlist again, which is when they are applied.</summary>
    [RelayCommand]
    private async Task ApplyStrips(PlaylistItem item)
    {
        item.Provider.NameStrip = item.NameStrip.Trim();
        item.Provider.CategoryStrip = item.CategoryStrip.Trim();
        await _repo.SaveAsync(item.Provider);
        _cache.Invalidate();
        await SyncOne(item);
    }

    public async Task SyncOne(PlaylistItem item)
    {
        if (item.Busy) return;
        item.Busy = true; item.Status = "Starting…";
        try
        {
            var progress = new Progress<string>(t => item.Status = t);
            var r = await _sync.SyncAsync(item.Provider.Id, progress);
            item.Status = $"{r.Channels:N0} channels, {r.Movies:N0} movies, {r.Series:N0} series";
            _status.Info($"{item.Name} updated: {item.Status}");
            _index.Invalidate(); _parental.InvalidateLocks();
            await ReloadAsync();
            CatalogueChanged?.Invoke();
            await LoadGuideAsync(item);
        }
        catch (OperationCanceledException) when (item.Removing) { item.Status = "Stopped"; }
        catch (Core.Xtream.XtreamAuthException ex) { item.Status = ex.Message; _status.Error($"{item.Name}: {ex.Message}"); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
            _log?.LogWarning(ex, "Playlist update failed");
            item.Status = "Failed: " + ex.Message; _status.Error($"{item.Name} could not be updated: {ex.Message}");
        }
        finally { item.Busy = false; }
    }

    /// <summary>The guides a playlist names are fetched with it, not left for the next round of upkeep. Ones fetched lately are not asked again.</summary>
    private async Task LoadGuideAsync(PlaylistItem item)
    {
        var loaded = item.Status;
        item.Status = "Getting the TV guide…";
        try
        {
            // Off the window's thread: a large guide takes a while to store.
            if (await Task.Run(() => _epg.RefreshAsync(item.Provider.Id, force: false))) { _index.Invalidate(); _index.NotifyGuideChanged(); }
        }
        catch (Exception ex)
        {
            _log?.LogWarning(ex, "Guide download after a playlist update failed");
            _status.Error($"{item.Name}: the TV guide could not be downloaded: {ex.Message}");
        }
        item.Status = loaded;
    }

    [RelayCommand]
    private void ChooseFile()
    {
        var f = Dialogs.OpenFile("Choose an M3U playlist", "Playlists (*.m3u;*.m3u8)|*.m3u;*.m3u8|All files|*.*");
        if (f != null) { Url = f; SourceType = ProviderType.M3u; if (string.IsNullOrWhiteSpace(Name)) Name = Path.GetFileNameWithoutExtension(f); }
    }
}
