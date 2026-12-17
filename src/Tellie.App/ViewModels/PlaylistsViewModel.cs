using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Models;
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
    public string Kind => Provider.Type == ProviderType.Xtream ? "Xtream" : "M3U";
    public string LastSync => Provider.LastSync is long ms ? "Updated " + DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().ToString("g") : "Never updated";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _busy;
}

public sealed partial class PlaylistsViewModel : ObservableObject
{
    private readonly ProviderRepository _repo;
    private readonly ProviderCache _cache;
    private readonly PlaylistSyncService _sync;
    private readonly ChannelIndex _index;
    private readonly ParentalService _parental;
    private readonly StatusService _status;
    private readonly ILogger<PlaylistsViewModel>? _log;
    public event Action? CatalogueChanged;

    public ObservableCollection<PlaylistItem> Items { get; } = new();

    // Add / edit form
    [ObservableProperty] private bool _formOpen;
    [ObservableProperty] private long _editingId;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private bool _isXtream = true;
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

    public PlaylistsViewModel(ProviderRepository repo, ProviderCache cache, PlaylistSyncService sync, ChannelIndex index, ParentalService parental, StatusService status, ILogger<PlaylistsViewModel>? log = null)
    { _repo = repo; _cache = cache; _sync = sync; _index = index; _parental = parental; _status = status; _log = log; CatalogueChanged += _index.NotifyCatalogueChanged; _ = ReloadAsync(); }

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
        EditingId = 0; Name = ""; IsXtream = true; Url = ""; Username = ""; Password = ""; UserAgent = ""; Hls = false;
        ExtraGuides = ""; LoadLive = LoadMovies = LoadSeries = true; CatchUpOffset = 0; FormError = ""; FormOpen = true;
    }

    [RelayCommand]
    private void Edit(PlaylistItem item)
    {
        var p = item.Provider;
        EditingId = p.Id; Name = p.Name; IsXtream = p.Type == ProviderType.Xtream; Url = p.Url; Username = p.Username ?? ""; Password = p.Password ?? "";
        UserAgent = p.UserAgent ?? ""; Hls = p.StreamFormat == StreamFormat.Hls; ExtraGuides = p.EpgUrls;
        LoadLive = p.Loads(Kind.Live); LoadMovies = p.Loads(Kind.Movie); LoadSeries = p.Loads(Kind.Series); CatchUpOffset = p.CatchUpOffsetMinutes;
        FormError = ""; FormOpen = true;
    }

    [RelayCommand] private void Cancel() => FormOpen = false;

    [RelayCommand]
    private async Task Save()
    {
        FormError = "";
        if (string.IsNullOrWhiteSpace(Url)) { FormError = IsXtream ? "Enter the server address." : "Enter the playlist address or choose a file."; return; }
        if (IsXtream && (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))) { FormError = "An Xtream playlist needs a username and password."; return; }
        if (IsXtream && !Url.Contains("://")) Url = "http://" + Url.Trim();
        var off = new List<string>();
        if (!LoadLive) off.Add(nameof(Kind.Live)); if (!LoadMovies) off.Add(nameof(Kind.Movie)); if (!LoadSeries) off.Add(nameof(Kind.Series));
        var existing = EditingId != 0 ? await _repo.GetAsync(EditingId) : null;
        var p = existing ?? new Provider();
        p.Name = string.IsNullOrWhiteSpace(Name) ? (Uri.TryCreate(Url, UriKind.Absolute, out var u) ? u.Host : "Playlist") : Name.Trim();
        p.Type = IsXtream ? ProviderType.Xtream : ProviderType.M3u;
        p.Url = Url.Trim(); p.Username = IsXtream ? Username.Trim() : null; p.Password = IsXtream ? Password : null;
        p.UserAgent = string.IsNullOrWhiteSpace(UserAgent) ? null : UserAgent.Trim();
        p.StreamFormat = Hls ? StreamFormat.Hls : StreamFormat.Ts;
        p.EpgUrls = ExtraGuides.Trim(); p.ContentOff = string.Join(",", off); p.CatchUpOffsetMinutes = CatchUpOffset;
        var id = await _repo.SaveAsync(p);
        FormOpen = false;
        await ReloadAsync();
        var item = Items.FirstOrDefault(i => i.Provider.Id == id);
        if (item != null) await SyncOne(item);
    }

    [RelayCommand]
    private async Task Delete(PlaylistItem item)
    {
        if (!Dialogs.Confirm("Remove playlist", $"Remove \"{item.Name}\" and everything loaded from it (channels, movies, favourites, recordings schedule)? Your recordings on disk are kept.", "Remove")) return;
        await _repo.DeleteAsync(item.Provider.Id);
        await ReloadAsync(); _index.Invalidate(); _parental.InvalidateLocks(); CatalogueChanged?.Invoke();
        _status.Info($"Removed {item.Name}");
    }

    [RelayCommand] private async Task Refresh(PlaylistItem item) => await SyncOne(item);

    [RelayCommand]
    private async Task RefreshAll()
    {
        foreach (var i in Items.Where(i => i.Provider.Enabled).ToList()) await SyncOne(i);
    }

    [RelayCommand]
    private async Task Toggle(PlaylistItem item)
    {
        item.Provider.Enabled = !item.Provider.Enabled;
        await _repo.SaveAsync(item.Provider);
        await ReloadAsync(); _index.Invalidate(); CatalogueChanged?.Invoke();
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
        }
        catch (Core.Xtream.XtreamAuthException ex) { item.Status = ex.Message; _status.Error($"{item.Name}: {ex.Message}"); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
            _log?.LogWarning(ex, "Playlist update failed");
            item.Status = "Failed: " + ex.Message; _status.Error($"{item.Name} could not be updated: {ex.Message}");
        }
        finally { item.Busy = false; }
    }

    [RelayCommand]
    private void ChooseFile()
    {
        var f = Dialogs.OpenFile("Choose an M3U playlist", "Playlists (*.m3u;*.m3u8)|*.m3u;*.m3u8|All files|*.*");
        if (f != null) { Url = f; IsXtream = false; if (string.IsNullOrWhiteSpace(Name)) Name = Path.GetFileNameWithoutExtension(f); }
    }
}
