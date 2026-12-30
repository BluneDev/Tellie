using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Channels;
using Tellie.Core.Models;
using Tellie.Core.Recording;
using Tellie.Core.Settings;
using Tellie.Data;

namespace Tellie.App.ViewModels;

public sealed partial class ChannelItem : ObservableObject
{
    public Channel Channel { get; }
    public ChannelItem(Channel c, bool fav) { Channel = c; _isFavourite = fav; }
    public long Id => Channel.Id;
    public string Name => Channel.DisplayName;
    public string Number => (Place ?? Channel.DisplayNumber)?.ToString() ?? "";
    /// <summary>Its place in the list while numbering from 1 in each category; shown only, never saved.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Number))] private int? _place;
    public string? Logo => ChannelLogos.For(Channel);
    public string Initials => string.Concat(Channel.DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
    public bool Locked => Channel.ParentalLock;
    public bool HasCatchUp => Channel.HasCatchUp;
    public bool IsMerged => Channel.MergeHead;
    [ObservableProperty] private bool _isFavourite;
    [ObservableProperty] private string _nowTitle = "";
    [ObservableProperty] private string _nextTitle = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private bool _isPlaying;
}

public sealed class CategoryItem
{
    public string Key { get; init; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; init; } = "";
    public int Count { get; set; }
    public Category? Category { get; init; }
    public CustomGroup? Group { get; init; }
    public string? ProviderName { get; init; }
    /// <summary>"Jellyfin: " in front of <see cref="Name"/>, for a Jellyfin library listed beside categories from other kinds of playlist.</summary>
    public string Prefix { get; init; } = "";
    public string Display => ProviderName == null ? Name : $"{Name}";
    public string Sub => ProviderName ?? "";
}

public sealed partial class ProgrammeItem : ObservableObject
{
    public Programme P { get; }
    public ProgrammeItem(Programme p, DateTimeOffset now) { P = p; Refresh(now); }
    public string Time => $"{P.StartTime.LocalDateTime:ddd HH:mm}";
    public string Range => $"{P.StartTime.LocalDateTime:HH:mm} – {P.StopTime.LocalDateTime:HH:mm}";
    public string Title => P.Title;
    public string? Desc => P.Desc;
    public string? Episode => P.EpisodeNum;
    public int? Age => P.AgeRating;
    [ObservableProperty] private bool _isNow;
    [ObservableProperty] private bool _isPast;
    [ObservableProperty] private bool _hasReminder;
    [ObservableProperty] private bool _isRecorded;
    public void Refresh(DateTimeOffset now) { IsNow = P.IsOn(now); IsPast = P.StopTime <= now; }
}

public sealed partial class LiveTvViewModel : ObservableObject, IReloadable
{
    private readonly CatalogueRepository _cat;
    private readonly EpgRepository _epg;
    private readonly UserDataRepository _user;
    private readonly RecordingRepository _recRepo;
    private readonly ProviderCache _providers;
    private readonly ChannelIndex _index;
    private readonly PlaybackService _play;
    private readonly RecordingService _recordings;
    private readonly ParentalService _parental;
    private readonly SettingsStore _settings;
    private readonly StatusService _status;
    private readonly IPlayerHost _host;
    private List<ChannelItem> _all = new();
    private HashSet<long> _favs = new();
    private int _loadTicket;
    private bool _started;
    private long? _asked;    // the playlist last picked, as the lists were built
    private long? _only;     // the one the lists show; null for all
    public IReadOnlyList<PlaylistOption> PlaylistOptions { get; private set; } = Array.Empty<PlaylistOption>();

    public ObservableCollection<CategoryItem> Categories { get; } = new();
    public ObservableCollection<ChannelItem> Channels { get; } = new();
    public ObservableCollection<ProgrammeItem> Guide { get; } = new();
    public PlayerViewModel Player { get; }

    [ObservableProperty] private CategoryItem? _selectedCategory;
    [ObservableProperty] private ChannelItem? _selectedChannel;
    [ObservableProperty] private ProgrammeItem? _selectedProgramme;
    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private bool _noPlaylists;
    [ObservableProperty] private bool _loading;
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private string _detailTitle = "";
    [ObservableProperty] private string _detailText = "";

    public LiveTvViewModel(CatalogueRepository cat, EpgRepository epg, UserDataRepository user, RecordingRepository recRepo, ProviderCache providers, ChannelIndex index,
        PlaybackService play, PlayerViewModel player, RecordingService recordings, ParentalService parental, SettingsStore settings, StatusService status, IPlayerHost host)
    {
        _cat = cat; _epg = epg; _user = user; _recRepo = recRepo; _providers = providers; _index = index; _play = play; Player = player;
        _recordings = recordings; _parental = parental; _settings = settings; _status = status; _host = host;
        _play.NowPlayingChanged += np => Ui.Post(() => MarkPlaying(np));
        var automatic = _settings.Current.AutoGuideCategories;
        _settings.Changed += s => { if (s.AutoGuideCategories != automatic) { automatic = s.AutoGuideCategories; Ui.Post(() => _ = ReloadAsync()); } };
        var fromOne = _settings.Current.NumberPerCategory;
        _settings.Changed += s => { if (s.NumberPerCategory != fromOne) { fromOne = s.NumberPerCategory; Ui.Post(() => { Renumber(); ApplyFilter(); }); } };
        _asked = _settings.Current.ShownPlaylistId;
        _settings.Changed += s => { if (s.ShownPlaylistId != _asked) { _asked = s.ShownPlaylistId; Ui.Post(() => _ = ReloadAsync()); } };
        _ = LoadCategoriesAsync(first: true);
    }

    public async Task ReloadAsync() => await LoadCategoriesAsync(first: false);

    public async Task ShowPlaylistAsync(long? id)
    {
        _asked = id;
        _settings.Update(s => s.ShownPlaylistId = id);
        await LoadCategoriesAsync(first: false);
    }

    private async Task LoadCategoriesAsync(bool first)
    {
        Loading = true;
        try
        {
            var on = (await _providers.AllAsync()).Where(p => p.Enabled && p.Loads(Kind.Live)).ToList();
            var listed = new Dictionary<long, List<Category>>();
            foreach (var p in on) listed[p.Id] = await _cat.GetCategoriesAsync(p.Id, Kind.Live); // already in your order
            var (provs, options) = PlaylistPick.Apply(on, p => listed[p.Id].Count > 0, _settings.Current.ShownPlaylistId);
            PlaylistOptions = options;
            _only = options.FirstOrDefault(o => o.Chosen)?.Id;
            NoPlaylists = provs.Count == 0;
            var keep = SelectedCategory?.Key;
            Categories.Clear();
            if (NoPlaylists) { EmptyText = "No playlists yet."; return; }
            Categories.Add(new CategoryItem { Key = "fav", Name = "Favourites", Icon = "★" });
            if (_settings.Current.FavouritesPerPlaylist && provs.Count > 1) foreach (var fp in provs) Categories.Add(new CategoryItem { Key = "fav:" + fp.Id, Name = "Favourites · " + fp.Name, Icon = "★" });
            if (_settings.Current.ShowRecent) Categories.Add(new CategoryItem { Key = "recent", Name = "Recently watched", Icon = "🕘" });
            Categories.Add(new CategoryItem { Key = "all", Name = "All Channels", Icon = "▦" });
            if (_settings.Current.AutoGuideCategories)
            {
                var every = await AllShownAsync();
                var names = await CategoryNamesAsync();
                foreach (var auto in AutoCategories.Names)
                {
                    var n = every.Count(c => IsIn(auto, c, names));
                    if (n > 0) Categories.Add(new CategoryItem { Key = "auto:" + auto, Name = auto, Icon = "✦", Count = n });
                }
            }
            var multi = provs.Count > 1;
            foreach (var p in provs)
            {
                foreach (var g in await _user.GetGroupsAsync(p.Id))
                    Categories.Add(new CategoryItem { Key = "g" + g.Id, Name = g.Name, Icon = "◆", Group = g, ProviderName = multi ? p.Name : null });
                foreach (var c in listed[p.Id])
                    Categories.Add(new CategoryItem { Key = "c" + c.Id, Name = c.DisplayName, Icon = c.Pinned ? "📌" : c.ParentalLock ? "🔒" : "", Count = c.Count, Category = c, ProviderName = multi ? p.Name : null });
            }
            SelectedCategory = Categories.FirstOrDefault(c => c.Key == keep) ?? Categories.FirstOrDefault(c => c.Key == "all");
            if (first && !_started) { _started = true; await RestoreLastAsync(); }
        }
        finally { Loading = false; }
    }

    private void RestoreOnceOpened()
    {
        if (_parental.AppLocked) return;
        _parental.AppLockChanged -= RestoreOnceOpened;
        Ui.Post(() => _ = RestoreLastAsync());
    }

    private async Task RestoreLastAsync()
    {
        if (_parental.AppLocked) { _parental.AppLockChanged += RestoreOnceOpened; return; } // waits for the door to open
        if (await _play.StartChannelIdAsync() is not long id) return;
        var ch = await _index.ByIdAsync(id);
        if (ch == null || _play.Available == false) return;
        // Up and down zap through the category shown, and the player's heading names it: open on this channel's own category,
        // not on "All Channels", which is just where the guide starts. Opening on a favourite, it is Favourites.
        // Asked afresh: the first category's load may not have read the favourites yet.
        if (_settings.Current.StartOnFirstFavourite && (await _user.GetFavouriteIdsAsync(Kind.Live)).Contains(id) && Categories.FirstOrDefault(c => c.Key == "fav") is { } favourites) SelectedCategory = favourites;
        else if (ch.CategoryId is long cid && Categories.FirstOrDefault(c => c.Category?.Id == cid) is { } own) SelectedCategory = own;
        // Show it selected; start playing it, as the original app does on launch.
        SelectedChannel = _all.FirstOrDefault(c => c.Id == id) ?? new ChannelItem(ch, _favs.Contains(id));
        // Starting up asks for nothing: a locked or over-age channel waits to be chosen.
        if (!await _parental.NeedsPinAsync(ch) && !await _play.RatedNowAsync(ch)) await Play(SelectedChannel);
    }

    partial void OnSelectedCategoryChanged(CategoryItem? value) { if (value != null) _ = LoadChannelsAsync(value); }
    partial void OnFilterChanged(string value) => ApplyFilter();

    /// <summary>Right-click on a category: takes it off the list. Settings → Categories brings it back.</summary>
    /// <summary>Right-click on a category: its channels want the PIN, or no longer do.</summary>
    public async Task ToggleCategoryLockAsync(CategoryItem item)
    {
        if (item.Category is not { } category) return;
        if (!_parental.Enabled) { _status.Info("Set a PIN in Settings first."); return; }
        if (!_parental.AllowChanges()) return;
        await _parental.SetCategoryLockAsync(category.Id, !category.ParentalLock);
        await LoadCategoriesAsync(first: false);
    }

    public async Task HideCategoryAsync(CategoryItem item)
    {
        if (item.Category is not { } category) return;
        await _cat.UpdateCategoryAsync(category.Id, hidden: true);
        Categories.Remove(item);
        if (SelectedCategory == item) SelectedCategory = Categories.FirstOrDefault(c => c.Key == "all");
        else if (SelectedCategory is { Key: "all" } all) await LoadChannelsAsync(all); // its channels leave "All Channels" too
        _status.Info($"Hidden: {item.Name}. Settings → Channels & Categories brings it back.");
    }

    /// <summary>Every channel the guide may show: none that are hidden, merged away, or in a hidden category.</summary>
    private async Task<List<Channel>> AllShownAsync()
    {
        var off = (await _cat.GetCategoriesAsync(null, Kind.Live, includeHidden: true)).Where(c => c.Hidden).Select(c => c.Id).ToHashSet();
        return (await _index.AllAsync()).Where(c => (_only == null || c.ProviderId == _only) && !c.Hidden && c.MergedInto == null && !(c.CategoryId is long id && off.Contains(id))).ToList();
    }

    private async Task<Dictionary<long, string>> CategoryNamesAsync() =>
        (await _cat.GetCategoriesAsync(null, Kind.Live, includeHidden: true)).ToDictionary(c => c.Id, c => c.Name);

    private static bool IsIn(string genre, Channel c, Dictionary<long, string> categories) =>
        c.CategoryId is long id && categories.TryGetValue(id, out var name) && AutoCategories.Matches(genre, name);

    private async Task LoadChannelsAsync(CategoryItem cat)
    {
        var ticket = ++_loadTicket;
        Loading = true;
        try
        {
            _favs = await _user.GetFavouriteIdsAsync(Kind.Live);
            List<Channel> list;
            switch (cat.Key)
            {
                case "fav": list = await _user.GetFavouriteChannelsAsync(_only); break;
                case string fk when fk.StartsWith("fav:", StringComparison.Ordinal): list = await _user.GetFavouriteChannelsAsync(long.Parse(fk[4..])); break;
                case "recent":
                    list = (await _user.GetRecentChannelsAsync(_only == null ? 30 : int.MaxValue)).Where(c => _only == null || c.ProviderId == _only).Take(30).ToList(); break;
                case "all": list = ChannelRules.Sort(await AllShownAsync(), SortBy.Playlist).ToList(); break;
                case string ak when ak.StartsWith("auto:", StringComparison.Ordinal):
                    var names = await CategoryNamesAsync();
                    list = ChannelRules.Sort((await AllShownAsync()).Where(c => IsIn(ak[5..], c, names)).ToList(), SortBy.Playlist).ToList(); break;
                default:
                    if (cat.Group != null) list = await _user.GetGroupChannelsAsync(cat.Group.Id);
                    else { list = await _cat.GetChannelsAsync(cat.Category!.Id); list = ChannelRules.Sort(list, cat.Category.SortBy).ToList(); }
                    break;
            }
            if (ticket != _loadTicket) return;
            _all = list.Select(c => new ChannelItem(c, _favs.Contains(c.Id))).ToList();
            Renumber();
            MarkPlaying(_play.Current);
            ApplyFilter();
            _play.ZapList = _all.Select(i => i.Channel).ToList();
            EmptyText = _all.Count == 0 ? (cat.Key.StartsWith("fav:", StringComparison.Ordinal) ? "fav" : cat.Key) switch { "fav" => "No favourites yet. Right-click a channel and choose Add to favourites.", "recent" => "Nothing watched yet.", _ => "No channels here." } : "";
            _ = LoadNowNextAsync(_all, ticket);
        }
        finally { if (ticket == _loadTicket) Loading = false; }
    }

    private void Renumber()
    {
        var on = _settings.Current.NumberPerCategory;
        for (var i = 0; i < _all.Count; i++) _all[i].Place = on ? i + 1 : null;
    }

    private void ApplyFilter()
    {
        var f = Filter.Trim();
        IEnumerable<ChannelItem> q = _all;
        if (f.Length > 0) q = _all.Where(c => c.Name.Contains(f, StringComparison.CurrentCultureIgnoreCase) || c.Number == f);
        var list = q.ToList();
        Channels.Clear();
        foreach (var c in list) Channels.Add(c);
    }

    private async Task LoadNowNextAsync(List<ChannelItem> items, int ticket)
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            foreach (var chunk in items.Chunk(150))
            {
                if (ticket != _loadTicket) return;
                var map = await _epg.GetProgrammesAsync(chunk.Select(c => c.Id).ToList(), now.AddHours(-1), now.AddHours(8));
                foreach (var it in chunk)
                {
                    if (!map.TryGetValue(it.Id, out var list)) continue;
                    var cur = list.FirstOrDefault(p => p.IsOn(now));
                    var next = list.Where(p => p.StartTime >= (cur?.StopTime ?? now)).OrderBy(p => p.Start).FirstOrDefault();
                    it.NowTitle = cur?.Title ?? ""; it.NextTitle = next?.Title ?? "";
                    it.Progress = cur == null ? 0 : Math.Clamp((now - cur.StartTime).TotalMilliseconds / Math.Max(1, (cur.StopTime - cur.StartTime).TotalMilliseconds), 0, 1);
                }
            }
        }
        catch (Exception) { /* the guide is optional; rows just show no programme */ }
    }

    private void MarkPlaying(NowPlaying? np)
    {
        var id = np?.Kind == PlaybackKind.Live ? np.Channel?.Id : null;
        foreach (var c in _all) c.IsPlaying = c.Id == id;
    }

    partial void OnSelectedChannelChanged(ChannelItem? value) { if (value != null) _ = LoadGuideAsync(value); else Guide.Clear(); }

    private async Task LoadGuideAsync(ChannelItem item)
    {
        var now = DateTimeOffset.UtcNow;
        var days = item.Channel.ArchiveDays ?? 0;
        var from = now.AddDays(-Math.Min(Math.Max(days, 1), _settings.Current.EpgPastDays + 1));
        var map = await _epg.GetProgrammesAsync(new[] { item.Id }, from, now.AddDays(3));
        if (SelectedChannel?.Id != item.Id) return;
        var reminders = (await _user.GetRemindersAsync()).Where(r => r.ChannelId == item.Id).Select(r => r.ProgrammeStart).ToHashSet();
        var scheduled = await _recRepo.ScheduledProgrammeStartsAsync(item.Id);
        Guide.Clear();
        if (map.TryGetValue(item.Id, out var list))
            foreach (var p in list.OrderBy(p => p.Start))
                Guide.Add(new ProgrammeItem(p, now) { HasReminder = reminders.Contains(p.Start), IsRecorded = scheduled.Contains(p.Start) });
        SelectedProgramme = Guide.FirstOrDefault(g => g.IsNow);
        DetailTitle = item.Name;
    }

    partial void OnSelectedProgrammeChanged(ProgrammeItem? value)
    {
        DetailText = value == null ? "" : value.Desc ?? "";
    }

    // ---- Commands -----------------------------------------------------------------------------------

    [RelayCommand]
    public async Task Play(ChannelItem? item)
    {
        if (item == null) return;
        SelectedChannel = item;
        if (await _play.PlayChannelAsync(item.Channel)) _host.Dock();
    }

    [RelayCommand]
    private async Task PlayProgramme(ProgrammeItem? p)
    {
        if (p == null || SelectedChannel == null) return;
        if (await _play.PlayProgrammeAsync(SelectedChannel.Channel, p.P)) _host.Dock();
    }

    [RelayCommand]
    private async Task ToggleFavourite(ChannelItem? item)
    {
        if (item == null) return;
        item.IsFavourite = await _user.ToggleFavouriteAsync(item.Channel.ProviderId, Kind.Live, item.Id);
        if (SelectedCategory?.Key is { } sk && (sk == "fav" || sk.StartsWith("fav:", StringComparison.Ordinal)) && !item.IsFavourite) { _all.Remove(item); ApplyFilter(); }
    }

    [RelayCommand]
    private async Task Hide(ChannelItem? item)
    {
        if (item == null) return;
        item.Channel.Hidden = true; await _cat.UpdateChannelAsync(item.Channel);
        _all.Remove(item); Channels.Remove(item); _index.Invalidate();
        _status.Info($"Hid {item.Name}. You can show it again in Settings, Channels.");
    }

    [RelayCommand]
    private async Task Rename(ChannelItem? item)
    {
        if (item == null) return;
        var v = Dialogs.Prompt("Rename channel", "Leave empty to go back to the playlist's name.", item.Channel.CustomName ?? item.Channel.Name);
        if (v == null) return;
        item.Channel.CustomName = string.IsNullOrWhiteSpace(v) || v.Trim() == item.Channel.Name ? null : v.Trim();
        await _cat.UpdateChannelAsync(item.Channel); _index.Invalidate();
        await ReloadSameAsync();
    }

    [RelayCommand]
    private async Task SetNumber(ChannelItem? item)
    {
        if (item == null) return;
        var v = Dialogs.Prompt("Channel number", "Leave empty for the playlist's number.", item.Channel.CustomNumber?.ToString() ?? "");
        if (v == null) return;
        item.Channel.CustomNumber = int.TryParse(v.Trim(), out var n) && n > 0 ? n : null;
        await _cat.UpdateChannelAsync(item.Channel); _index.Invalidate();
        await ReloadSameAsync();
    }

    [RelayCommand]
    private async Task ToggleLock(ChannelItem? item)
    {
        if (item == null) return;
        if (!_parental.Enabled) { _status.Info("Turn on parental controls in Settings first."); return; }
        if (!_parental.AllowChanges()) return;
        item.Channel.ParentalLock = !item.Channel.ParentalLock;
        await _cat.UpdateChannelAsync(item.Channel); _index.Invalidate();
        await ReloadSameAsync();
    }

    [RelayCommand]
    private async Task GuideOffset(ChannelItem? item)
    {
        if (item == null) return;
        var v = Dialogs.Prompt("Guide time shift", "Minutes to move this channel's guide (for example 60 or -60). 0 for none.", (item.Channel.EpgOffsetMinutes ?? 0).ToString());
        if (v == null) return;
        item.Channel.EpgOffsetMinutes = int.TryParse(v.Trim(), out var n) && n != 0 ? Math.Clamp(n, -1440, 1440) : null;
        await _cat.UpdateChannelAsync(item.Channel);
        await LoadGuideAsync(item);
    }

    [RelayCommand]
    private async Task AddToGroup(object?[]? args)
    {
        // args: [ChannelItem, CustomGroup]
        if (args is not [ChannelItem item, CustomGroup g]) return;
        await _user.AddToGroupAsync(g.Id, new[] { item.Id });
        _status.Info($"Added {item.Name} to {g.Name}");
    }

    [RelayCommand]
    private async Task NewGroup(ChannelItem? item)
    {
        var name = Dialogs.Prompt("New group", "Name for the new channel group.", "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var pid = item?.Channel.ProviderId ?? _only ?? (await _providers.AllAsync()).FirstOrDefault()?.Id ?? 0;
        if (pid == 0) return;
        var gid = await _user.SaveGroupAsync(new CustomGroup { ProviderId = pid, Name = name.Trim() });
        if (item != null) await _user.AddToGroupAsync(gid, new[] { item.Id });
        await LoadCategoriesAsync(false);
        _status.Info($"Created group {name.Trim()}");
    }

    [RelayCommand]
    private async Task RemoveFromGroup(ChannelItem? item)
    {
        if (item == null || SelectedCategory?.Group is not { } g) return;
        await _user.RemoveFromGroupAsync(g.Id, item.Id);
        _all.Remove(item); Channels.Remove(item);
        Renumber();
        _play.ZapList = _all.Select(c => c.Channel).ToList();
    }

    [RelayCommand]
    private async Task DeleteGroup()
    {
        if (SelectedCategory?.Group is not { } g) return;
        if (!Dialogs.Confirm("Delete group", $"Delete the group \"{g.Name}\"? The channels stay in your playlist.", "Delete")) return;
        await _user.DeleteGroupAsync(g.Id);
        await LoadCategoriesAsync(false);
    }

    [RelayCommand]
    private async Task MoveUp(ChannelItem? item) => await Move(item, -1);
    [RelayCommand]
    private async Task MoveDown(ChannelItem? item) => await Move(item, +1);

    private async Task Move(ChannelItem? item, int d)
    {
        if (item == null || SelectedCategory == null || Filter.Length > 0) { _status.Info("Clear the search box to reorder channels."); return; }
        var i = _all.IndexOf(item); var j = i + d;
        if (i < 0 || j < 0 || j >= _all.Count) return;
        (_all[i], _all[j]) = (_all[j], _all[i]);
        Renumber();
        _play.ZapList = _all.Select(c => c.Channel).ToList();
        ApplyFilter(); SelectedChannel = item;
        await SaveOrderAsync();
    }

    /// <summary>Whether the channels on screen are a list whose order can be changed. Says why when they are not.</summary>
    public bool MayReorderChannels()
    {
        if (Filter.Length > 0) { _status.Info("Clear the search box to reorder channels."); return false; }
        if (SelectedCategory is { Key: "fav" } or { Group: not null } or { Category: not null }) return true;
        _status.Info("Open a category or Favourites to reorder channels.");
        return false;
    }

    public async Task ReorderChannelsAsync(IReadOnlyList<ChannelItem> order)
    {
        _all = order.ToList();
        Renumber();
        ApplyFilter();
        _play.ZapList = _all.Select(c => c.Channel).ToList();
        await SaveOrderAsync();
    }

    private async Task SaveOrderAsync()
    {
        var ids = _all.Select(c => c.Id).ToList();
        if (SelectedCategory is { Key: "fav" }) await _user.SetFavouriteOrderAsync(Kind.Live, ids);
        else if (SelectedCategory?.Group is { } g) await _user.SetGroupOrderAsync(g.Id, ids);
        else if (SelectedCategory?.Category is { } c)
        {
            await _cat.SetChannelOrderAsync(ids);
            if (c.SortBy == SortBy.Manual) return;
            c.SortBy = SortBy.Manual; // or coming back to the category would sort it the old way
            await _cat.UpdateCategoryAsync(c.Id, sortBy: SortBy.Manual);
        }
    }

    /// <summary>Takes the order the category list was dragged into.</summary>
    public async Task RenameCategoryAsync(CategoryItem item)
    {
        if (item.Category is { } category && await CategoryRename.AskAsync(category.Id, item.Name, _cat) is { } name) item.Name = name;
    }

    /// <summary>Right-click on a category moved by hand (or sorted A–Z): back to channel number order.</summary>
    public async Task SortByNumberAsync(CategoryItem item)
    {
        if (item.Category is not { } category) return;
        if (category.SortBy == SortBy.Manual && !Dialogs.Confirm("Sort by channel number", $"The order you made by moving channels in \"{item.Name}\" is replaced.", "Sort")) return;
        category.SortBy = SortBy.Number;
        await _cat.UpdateCategoryAsync(category.Id, sortBy: SortBy.Number);
        if (SelectedCategory == item) await LoadChannelsAsync(item);
    }

    public Task ReorderCategoriesAsync(IReadOnlyList<CategoryItem> order) => CategoryOrder.ApplyAsync(Categories, order, _cat);

    [RelayCommand]
    private async Task RecordNow(ChannelItem? item)
    {
        if (item == null) return;
        if (item.Channel.IsDrm) { _status.Error("This channel is copy-protected and cannot be recorded."); return; }
        var r = await _recordings.RecordNowAsync(item.Channel);
        var warn = await _recordings.ConflictAsync(r);
        _status.Info(warn ?? $"Recording {item.Name} now");
    }

    [RelayCommand]
    private async Task RecordProgramme(ProgrammeItem? p)
    {
        if (p == null || SelectedChannel == null) return;
        var ch = SelectedChannel.Channel;
        if (ch.IsDrm) { _status.Error("This channel is copy-protected and cannot be recorded."); return; }
        if (p.IsPast)
        {
            var url = await _play.CatchUpTemplateAsync(ch, p.P);
            if (url == null || !_settings.Current.CatchUpOn) { _status.Error("That programme has already been on and this channel has no catch-up."); return; }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var rec = new Core.Models.Recording
            {
                ProviderId = ch.ProviderId, ChannelId = ch.Id, ChannelName = ch.DisplayName, ChannelLogo = ChannelLogos.For(ch), Title = p.Title, Description = p.Desc,
                ProgrammeStart = p.P.Start, ScheduledStart = now, ScheduledEnd = now + (p.P.Stop - p.P.Start) + 60_000, StreamUrl = url,
            };
            await _recordings.ScheduleAsync(rec);
            _status.Info($"Saving {p.Title} from catch-up");
            return;
        }
        if (p.IsRecorded) { _status.Info("Already scheduled. Manage it in Recordings."); return; }
        var r = await _recordings.ScheduleProgrammeAsync(ch, p.P);
        p.IsRecorded = r.Status != RecStatus.Failed;
        var warn = await _recordings.ConflictAsync(r);
        _status.Info(warn ?? $"Scheduled: {p.Title} at {p.P.StartTime.LocalDateTime:ddd HH:mm}");
    }

    [RelayCommand]
    private async Task RemindProgramme(ProgrammeItem? p)
    {
        if (p == null || SelectedChannel == null || p.IsPast) return;
        if (p.HasReminder) { await _user.RemoveReminderAsync(SelectedChannel.Id, p.P.Start); p.HasReminder = false; _status.Info("Reminder removed"); return; }
        await _user.AddReminderAsync(new Reminder { ChannelId = SelectedChannel.Id, ProgrammeStart = p.P.Start, Title = p.Title });
        p.HasReminder = true;
        _status.Info($"I will remind you when {p.Title} starts");
    }

    [RelayCommand] private void AddPlaylist() => _host.Navigate("playlists");

    // ---- Data for the guide grid ---------------------------------------------------------------------------

    public Task<Dictionary<long, List<Programme>>> ProgrammesAsync(IReadOnlyCollection<long> channelIds)
    {
        var now = DateTimeOffset.UtcNow;
        return _epg.GetProgrammesAsync(channelIds, now.AddDays(-(_settings.Current.EpgPastDays + 1)), now.AddDays(8));
    }

    /// <summary>(channel, programme start) of everything with a reminder and everything set to record.</summary>
    public async Task<(List<(long, long)> Reminders, List<RecordedSpan> Recordings)> MarksAsync()
    {
        var reminders = (await _user.GetRemindersAsync()).Select(r => (r.ChannelId, r.ProgrammeStart)).ToList();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var recordings = (await _recRepo.ListAsync()).Select(r => GuideRecordings.Span(r, now)).ToList();
        return (reminders, recordings);
    }

    /// <summary>What the guide's red marks say about this programme: scheduled, recording now, recorded or none.</summary>
    public async Task<GuideMark> MarkForAsync(ChannelItem channel, Programme p)
    {
        var (_, spans) = await MarksAsync();
        return GuideRecordings.For(spans, channel.Channel.ProviderId, channel.Id, p.Title, p.Start, p.Stop);
    }

    /// <summary>
    /// Stops the recording of this programme if it is running (what is saved so far is kept), or cancels it if it has not started.
    /// Matched as the guide marks it: same playlist, same programme time, on this channel or another entry of it with the same title.
    /// </summary>
    public async Task StopRecordingAsync(ChannelItem channel, Programme p)
    {
        var ch = channel.Channel;
        var rows = (await _recRepo.WithStatusAsync(RecStatus.Recording, RecStatus.Scheduled))
            .Where(r => r.ProviderId == ch.ProviderId && (r.ChannelId == ch.Id || string.Equals(r.Title, p.Title, StringComparison.OrdinalIgnoreCase))
                        && r.ScheduledStart < p.Stop && r.ScheduledEnd > p.Start).ToList();
        if (rows.Count == 0) { _status.Info("Nothing is recording for this programme."); return; }
        foreach (var r in rows)
        {
            if (r.Status == RecStatus.Recording) _recordings.Stop(r.Id);
            else await _recordings.DeleteAsync(r, false);
        }
        _status.Info(rows.Any(r => r.Status == RecStatus.Recording) ? $"Stopped recording {p.Title}. What was saved is kept in Recordings." : $"Cancelled the recording of {p.Title}");
    }

    public async Task<ProgrammeItem> ItemForAsync(ChannelItem channel, Programme p)
    {
        var (reminders, recordings) = await MarksAsync();
        return new ProgrammeItem(p, DateTimeOffset.UtcNow) { HasReminder = reminders.Contains((channel.Id, p.Start)), IsRecorded = GuideRecordings.For(recordings, channel.Channel.ProviderId, channel.Id, p.Title, p.Start, p.Stop) is GuideMark.Scheduled or GuideMark.Recording };
    }

    private async Task ReloadSameAsync()
    {
        if (SelectedCategory != null) await LoadChannelsAsync(SelectedCategory);
    }

    public IReadOnlyList<CustomGroup> GroupsFor(ChannelItem item) => Categories.Where(c => c.Group != null && c.Group.ProviderId == item.Channel.ProviderId).Select(c => c.Group!).ToList();
}
