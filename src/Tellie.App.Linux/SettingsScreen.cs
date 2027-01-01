using System.ComponentModel;
using Avalonia.LogicalTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Core.Sports;
using Tellie.Core.Sync;

namespace Tellie.App.Linux;

/// <summary>A square panel for each section, then that section's rows, as <c>SettingsView</c> on Windows. Playlists are managed here.</summary>
public sealed class SettingsScreen : Panel, ITvPage
{
    private readonly SettingsViewModel _vm;
    private readonly IServiceProvider _services;
    private readonly PlaylistsViewModel _lists;
    private readonly ShellViewModel _shell;
    private readonly Dictionary<string, Button> _buttons = new();
    private readonly StackPanel _tiles = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ScrollViewer _home;
    private readonly StackPanel _rows = new() { Margin = new Thickness(0, 0, 0, 8), MaxWidth = 640 };
    private readonly ScrollViewer _pane;
    private readonly TextBlock _title = new() { FontSize = 26, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 16, 0, 0) };
    private bool _atHome = true;
    private string _group = "playlists";
    private string? _sub;                  // a page inside the group: "playlist", "guides", "hidden", "themes", "leagues"
    private long _playlistId;
    private bool _queued;
    private string _categoryFilter = "";

    public SettingsScreen(SettingsViewModel vm, IServiceProvider services)
    {
        _vm = vm; _services = services;
        _lists = services.GetRequiredService<PlaylistsViewModel>();
        _shell = services.GetRequiredService<ShellViewModel>();
        this.Brush(BackgroundProperty, "TvPage");

        var leave = Tv.Button("item", "◀", () => HandleBack(), new Thickness(14, 43, 0, 0));
        leave.Width = leave.Height = 26;
        leave.Padding = default;
        leave.CornerRadius = new CornerRadius(13);
        leave.HorizontalContentAlignment = HorizontalAlignment.Center;
        leave.HorizontalAlignment = HorizontalAlignment.Left;
        leave.VerticalAlignment = VerticalAlignment.Top;
        leave.FontSize = 11;
        leave.Opacity = 0.7;
        ToolTip.SetTip(leave, "Back");

        var grid = new Grid { Margin = new Thickness(48, 24, 48, 20), RowDefinitions = new RowDefinitions("80,*") };
        grid.Children.Add(_title);
        var logo = AppLogo.Follow(new Image { Width = 60, Height = 60, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top });
        RenderOptions.SetBitmapInterpolationMode(logo, BitmapInterpolationMode.HighQuality);
        grid.Children.Add(logo);
        _home = new ScrollViewer { Content = _tiles, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        Grid.SetRow(_home, 1);
        grid.Children.Add(_home);
        _pane = new ScrollViewer { Content = _rows, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        Grid.SetRow(_pane, 1);
        grid.Children.Add(_pane);
        Children.Add(grid);
        Children.Add(leave);

        foreach (var box in SettingsSections.All.GroupBy(s => s.Box)) _tiles.Children.Add(TileBox(box.Key, box));

        _shell.SettingsRequested += () => Dispatcher.UIThread.Post(() => { if (this.IsAttachedToVisualTree()) TakeRequest(); });
        // While a form is open, outside changes must not rebuild it under the user's hands.
        vm.PropertyChanged += (_, e) => { if (e.PropertyName != nameof(SettingsViewModel.TeamsText) && !_lists.FormOpen) Queue(); };
        if (services.GetService<SyncService>() is { } sync) sync.Changed += () => Dispatcher.UIThread.Post(() => { if (_group == "sync" && this.IsAttachedToVisualTree()) Queue(); });
        vm.GuideFiles.CollectionChanged += (_, _) => Queue();
        vm.HiddenChannels.CollectionChanged += (_, _) => Queue();
        _lists.Items.CollectionChanged += (_, _) => { if (!_lists.FormOpen) Queue(); };
        _lists.FirstMediaServerAdded += () => Dispatcher.UIThread.Post(() => _shell.Navigate("movies"));
        _lists.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(PlaylistsViewModel.FormOpen) or nameof(PlaylistsViewModel.FormError) or nameof(PlaylistsViewModel.SourceType)) Queue(); };
        AttachedToVisualTree += (_, _) => { if (!TakeRequest()) Dispatcher.UIThread.Post(FocusDefault, DispatcherPriority.Input); };
        DetachedFromVisualTree += (_, _) => _vm.ApplyCategoryChoices();
        Reveal(home: true);
    }

    /// <summary>A named box of panels, its name to the left so that all the boxes fit on the page together.</summary>
    private Border TileBox(string name, IEnumerable<SettingsSection> sections)
    {
        var heading = Tv.Text(name, 15, FontWeight.SemiBold, "TvAccent").With(margin: new Thickness(10, 0, 0, 0));
        heading.Width = 92;
        heading.VerticalAlignment = VerticalAlignment.Center;
        // Six panels across at most, so a wide window does not stretch them into one long line.
        var tiles = new WrapPanel { MaxWidth = 6 * 120 };
        foreach (var section in sections)
        {
            var key = section.Key;
            var tile = Tv.Button("tile", Face(section), () => { Show(key); FocusFirstRow(); });
            tile.Tag = key;
            _buttons[key] = tile;
            tiles.Children.Add(tile);
        }
        var line = new DockPanel();
        DockPanel.SetDock(heading, Dock.Left);
        line.Children.Add(heading);
        line.Children.Add(tiles);
        var frame = new Border { Child = line, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(4), Margin = new Thickness(0, 0, 0, 8) };
        frame.Classes.Add("group");
        return frame.Brush(Border.BackgroundProperty, "TvWashFaint").Brush(Border.BorderBrushProperty, "TvLine");
    }

    private static Control Face(SettingsSection section)
    {
        var face = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        var icon = Tv.Icon(section.Icon, 28);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        face.Children.Add(icon);
        face.Children.Add(new TextBlock { Text = section.Title, FontSize = 13, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        face.Children.Add(new TextBlock { Text = section.Summary, FontSize = 11, Opacity = 0.65, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
        return face;
    }

    /// <summary>The panels, or the chosen section's rows.</summary>
    private void Reveal(bool home)
    {
        _atHome = home;
        _home.IsVisible = home;
        _pane.IsVisible = !home;
        _title.Text = home ? "Settings" : SettingsSections.All.First(s => s.Key == _group).Title;
    }

    /// <summary>Back to the panels, the one just left highlighted.</summary>
    private void ShowHome()
    {
        _vm.ApplyCategoryChoices();
        _sub = null;
        Reveal(home: true);
        Tv.FocusLater(_buttons[_group]);
    }

    public string Group => _group;

    /// <summary>Another screen asked for the playlists (the welcome panel, a menu).</summary>
    private bool TakeRequest()
    {
        if (_shell.SettingsRequest != "playlists") return false;
        _shell.SettingsRequest = null;
        Show("playlists");
        if (_lists.IsEmpty || _lists.Items.Count == 0) _lists.NewCommand.Execute(null);
        else FocusFirstRow();
        return true;
    }

    public void Show(string group)
    {
        if (_lists.FormOpen) _lists.CancelCommand.Execute(null);
        _vm.ApplyCategoryChoices();
        _group = group;
        _sub = null;
        Reveal(home: false);
        Build();
        _pane.Offset = default;
    }

    private void Open(string sub)
    {
        _sub = sub;
        Build();
        _pane.Offset = default;
        FocusFirstRow();
    }

    private IEnumerable<Button> RowButtons => _rows.GetLogicalDescendants().OfType<Button>();

    private void Up()
    {
        var from = _sub;
        _vm.ApplyCategoryChoices();
        _sub = null;
        Build();
        Tv.FocusLater(RowButtons.FirstOrDefault(b => b.Tag as string == from) ?? RowButtons.FirstOrDefault());
    }

    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() => { _queued = false; Rebuild(); }, DispatcherPriority.Background);
    }

    private Control? Focused => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;

    /// <summary>Redraws the rows and puts the focus back on the row it was on.</summary>
    private void Rebuild()
    {
        if (_atHome)
        {
            // Only the add form opens itself from the panels (a request from another screen).
            if (!_lists.FormOpen) return;
            _group = "playlists";
            Reveal(home: false);
            Build();
            FocusFirstRow();
            return;
        }
        var had = Tv.HasFocusWithin(_rows) || (_lists.FormOpen && Focused is null or Window);
        var tag = Focused?.Tag as string;
        var offset = _pane.Offset;
        Build();
        Dispatcher.UIThread.Post(() =>
        {
            _pane.Offset = offset;
            if (!had) return;
            var again = tag == null ? null : _rows.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Focusable && c.Tag as string == tag);
            if (again != null) again.Focus(NavigationMethod.Directional);
            else FocusFirstRow();
        }, DispatcherPriority.Loaded);
    }

    // ---- Row kinds ---------------------------------------------------------------------------------------------------

    private void Title(string text) => _rows.Children.Add(Tv.Text(text, 20).With(margin: new Thickness(0, 0, 0, 10)));

    private void Heading(string text)
    {
        var heading = Tv.Text(text, 15, FontWeight.SemiBold, "TvAccent").With(margin: new Thickness(0, 7, 0, 6));
        heading.Classes.Add("heading");
        _rows.Children.Add(heading);
    }

    private static Image QrPicture(string link)
    {
        using var bytes = new MemoryStream(PairQr.Png(link));
        var image = new Image { Source = new Bitmap(bytes), Width = 200, Height = 200, Margin = new Thickness(12, 4, 0, 4) };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None); // squares stay sharp
        return image;
    }

    private TextBlock Note(string text)
    {
        var note = Tv.Muted(text, 12).With(margin: new Thickness(0, 2, 0, 10));
        note.TextWrapping = TextWrapping.Wrap;
        _rows.Children.Add(note);
        return note;
    }

    private Button Row(string title, string? description, Control? trailing, Action click, string? tag = null)
    {
        var content = new DockPanel();
        if (trailing != null)
        {
            DockPanel.SetDock(trailing, Dock.Right);
            trailing.Margin = new Thickness(16, 0, 0, 0);
            trailing.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(trailing);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Tv.Text(title, 16));
        if (!string.IsNullOrEmpty(description))
        {
            var d = Tv.Text(description, 12, opacity: 0.68);
            d.TextWrapping = TextWrapping.Wrap;
            text.Children.Add(d);
        }
        content.Children.Add(text);
        var row = Tv.Button("row", content, click);
        row.Classes.Add("washfaint");
        row.Padding = new Thickness(18, 8);
        row.Tag = tag ?? title;
        _rows.Children.Add(row);
        return row;
    }

    private Button Go(string title, string? description, Action click, string? tag = null) => Row(title, description, Tv.Text("›", 20), click, tag);

    private void Toggle(string title, string description, bool on, Action<bool> set) => Row(title, description, Tv.Switch(on), () => { set(!on); Queue(); });

    private void Choice<T>(string title, string description, IEnumerable<(string Label, T Value)> options, T current, Action<T> set)
    {
        var all = options.ToList();
        var chosen = all.FirstOrDefault(o => EqualityComparer<T>.Default.Equals(o.Value, current));
        var value = Tv.Text((chosen.Label ?? current?.ToString() ?? "") + "  ▾", 15);
        Row(title, description, value, () => TvMenu.Show(title, all.Select(o => new MenuEntry(o.Label, () =>
        {
            set(o.Value);
            Queue();
            Tv.FocusLater(RowButtons.FirstOrDefault(b => b.Tag as string == title));
        }, Ticked: EqualityComparer<T>.Default.Equals(o.Value, current), Current: EqualityComparer<T>.Default.Equals(o.Value, current))).ToList()));
    }

    private void Numbers(string title, string description, int[] values, Func<int, string> label, int current, Action<int> set)
        => Choice(title, description, values.Append(current).Distinct().OrderBy(v => v).Select(v => (label(v), v)), current, set);

    private void Ask(string title, string description, string current, Action<string> set)
        => Row(title, description, Tv.Text(current.Length == 0 ? "Not set" : current.Length > 34 ? "…" + current[^34..] : current, 14), () =>
        {
            var answer = Dialogs.Prompt(title, description, current);
            if (answer != null) { set(answer); Queue(); }
        });

    private TextBox Field(string value, string tag, Action<string> set, bool secret = false)
    {
        var box = new TextBox { Text = value, Tag = tag, Margin = new Thickness(0, 0, 0, 10), PasswordChar = secret ? '•' : '\0' };
        box.Classes.Add("tvfield");
        var last = value;
        box.TextChanged += (_, _) => { if ((box.Text ?? "") != last) set(last = box.Text ?? ""); };
        _rows.Children.Add(box);
        return box;
    }

    private void Label(string text) => _rows.Children.Add(Tv.Muted(text, 12).With(margin: new Thickness(2, 0, 0, 3)));

    // ---- Sync ---------------------------------------------------------------------------------------------------------

    private void SyncPage()
    {
        var sync = _services.GetRequiredService<SyncService>();
        Heading("Sync with other boxes");
        Note("Keep your playlists, categories, favourites, groups and watch progress the same on every box on this network, including the Tellie app on Android TV. One box is the master; the others follow it. A follower copies the master: what you change, hide or remove on the master is changed there too, and playlists added on a follower stay its own. Settings, your PIN and recordings stay on each box.");
        Choice("This Box Is", "Off, the master others copy from, or a follower that copies from one",
            new[] { ("Off", SyncRole.Off), ("Master", SyncRole.Master), ("Follower", SyncRole.Follower) }, sync.Role, r => sync.SetRole(r));
        if (sync.Status.Length > 0) Note(sync.Status);
        var state = sync.State;

        if (state.Role == SyncRole.Master)
        {
            Heading("Pairing");
            Note("On the other box choose this PC (" + sync.DeviceName + ") to pair. It then asks for the six-digit code that appears here. If this computer has a firewall, allow Tellie through it on your home network.");
            if (sync.OpenPairing is { } p) Note($"Code for {p.FollowerName}:   {p.Code}");
            if (sync.MyAddress is { } addr) Note("If the other box cannot find this PC, type this address on it: " + addr);
            // A row, though it does nothing when pressed: the keys can reach it, which scrolls the whole code into view.
            if (sync.PairLink is { } link)
                Row("Pair a Phone by QR Code", "Scan it with the camera of an Android phone that has Tellie. It then asks for the code.", QrPicture(link), () => { }, "qr");
            Heading("Boxes that can take your lists");
            if (state.Followers.Count == 0) Note("None yet.");
            foreach (var f in state.Followers)
                Row("Forget " + f.Name, "It has to pair again to take your lists", null, () => { sync.ForgetFollower(f.Id); Queue(); }, "forget:" + f.Id);
        }
        else if (state.Role == SyncRole.Follower)
        {
            Heading("Take lists from");
            if (state.Masters.Count > 0) Note("Lists come from " + string.Join(" and ", state.Masters.Select(m => m.Name)) + "; change those there. Changes made to them on this computer are replaced.");
            foreach (var m in state.Masters)
            {
                var last = m.LastSyncUtc == 0 ? "not yet" : DateTimeOffset.FromUnixTimeSeconds(m.LastSyncUtc).ToLocalTime().ToString("g");
                Row("Sync Now: " + m.Name, "Last time: " + last + ". It also happens at start and every six hours", null, () => _ = sync.PullAsync(m.ServiceName), "pull:" + m.ServiceName);
                Row("Forget " + m.Name, "Stop taking its lists", null, () => { sync.ForgetMaster(m.ServiceName); Queue(); }, "forgetm:" + m.ServiceName);
            }
            Heading("Boxes found on the network");
            var paired = state.Masters.Select(m => m.ServiceName).ToHashSet();
            var found = sync.Found.Where(f => !paired.Contains(f.ServiceName)).ToList();
            Note("Pairing brings the master's playlists to this computer. Where both have a playlist, its hidden channels and favourites become the master's. Your other playlists stay.");
            if (found.Count == 0) Note("Looking… Make sure the other box is set to Master on the same network.");
            foreach (var f in found)
                Row("Pair with " + f.DisplayName, "Asks it to show a code, then you type the code here", null, () => _ = sync.PairAsync(f, () => Dialogs.Prompt("Pair with " + f.DisplayName, "Type the six-digit code shown on " + f.DisplayName, "", ok: "Pair")), "pair:" + f.ServiceName);
            Row("Add by Address", "If a box is not listed, type the address it shows, like 192.168.1.20:51234", null, () =>
            {
                var text = Dialogs.Prompt("Add by address", "Address shown on the master (host:port)", "", ok: "Next");
                if (!string.IsNullOrWhiteSpace(text)) _ = sync.PairByAddressAsync(text, () => Dialogs.Prompt("Pair", "Type the six-digit code shown on the master", "", ok: "Pair"));
            });
        }
    }

    // ---- Pages ----------------------------------------------------------------------------------------------------------

    private void Build()
    {
        BuildRows();
        BoxGroups();
    }

    /// <summary>
    /// Each heading and what is under it goes in a box of its own, so a long page reads as a few short lists. Forms are left
    /// flat: their Save button is not part of the group above it.
    /// </summary>
    private void BoxGroups()
    {
        if (_lists.FormOpen || !_rows.Children.Any(c => c.Classes.Contains("heading"))) return;
        var all = _rows.Children.ToList();
        _rows.Children.Clear();
        StackPanel? box = null;
        foreach (var element in all)
        {
            if (element.Classes.Contains("heading"))
            {
                box = new StackPanel();
                var frame = new Border { Child = box, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(4),
                    Margin = new Thickness(0, 0, 0, 18), IsVisible = element.IsVisible };
                frame.Classes.Add("group");
                _rows.Children.Add(frame.Brush(Border.BackgroundProperty, "TvWashFaint").Brush(Border.BorderBrushProperty, "TvLine"));
            }
            if (box == null) { _rows.Children.Add(element); continue; }
            if (element is Button row) { row.Classes.Remove("washfaint"); row.Classes.Add("grouped"); } // flat: the box holds it
            else element.Margin = new Thickness(14, element.Margin.Top, 14, element.Margin.Bottom);
            box.Children.Add(element);
        }
    }

    private void BuildRows()
    {
        _rows.Children.Clear();
        if (_lists.FormOpen) { BuildForm(); return; }
        switch (_sub)
        {
            case "playlist": BuildPlaylist(); return;
            case "guides": BuildGuideFiles(); return;
            case "hidden": BuildHidden(); return;
            case "locks": BuildLocks(); return;
            case "categories": BuildCategories("Live TV Categories", vm => vm.Categories, "channel"); return;
            case "moviecategories": BuildCategories("Movie Categories", vm => vm.MovieCategories, "film"); return;
            case "seriescategories": BuildCategories("Series Categories", vm => vm.SeriesCategories, "series"); return;
            case "themes": BuildThemes(); return;
            case "leagues": BuildLeagues(); return;
        }
        var vm = _vm;
        static string Words(Enum e) => System.Text.RegularExpressions.Regex.Replace(e.ToString(), "(?<=[a-z])(?=[A-Z0-9])", " ");
        static IEnumerable<(string, T)> All<T>() where T : struct, Enum => Enum.GetValues<T>().Select(v => (Words(v), v));

        switch (_group)
        {
            case "playlists":
                Heading("Your Playlists");
                if (_lists.Items.Count == 0) Note("No playlists yet. Your login is stored encrypted on this PC, and is never written into backups.");
                foreach (var item in _lists.Items)
                {
                    var id = item.Provider.Id;
                    var row = Go(item.Name, Describe(item), () => { _playlistId = id; Open("playlist"); }, "playlist" + id);
                    Follow(item, DescriptionOf(row));
                }
                Row("Add Playlist", "An Xtream login, M3U, Stalker portal, or a Dispatcharr, Jellyfin or Emby server", null, () => _lists.NewCommand.Execute(null));
                Heading("Updating");
                Row("Update All Now", "Download every playlist again", null, () => _ = _lists.RefreshAllCommand.ExecuteAsync(null));
                Numbers("Update Playlists Every", "How often every playlist downloads again in the background", new[] { 0, 6, 12, 24, 48, 72, 168 },
                    h => h == 0 ? "Never" : h == 168 ? "Week" : $"{h} hours", vm.PlaylistUpdateHours, v => vm.PlaylistUpdateHours = v);
                break;

            case "tmdb":
                Heading("The Movie Database");
                Note("With your own free key from themoviedb.org, film and series titles are looked up there, not on your provider. Titles from hidden, locked and adult categories are never sent. This product uses the TMDB API but is not endorsed or certified by TMDB.");
                Row("Your TMDB Key", "An API key, or the longer read access token. Leave empty to take it away", Tv.Text(vm.HasTmdbKey ? "Set" : "Not set", 14), () =>
                {
                    var answer = Dialogs.Prompt("Your TMDB Key", "Paste the key from themoviedb.org, Settings, API", "");
                    if (answer != null) { vm.SetTmdbKey(answer); Queue(); }
                });
                if (vm.HasTmdbKey)
                {
                    Toggle("Cast Photos", "Show who is in a film, with their photo and role, on its page", vm.TmdbCast, v => vm.TmdbCast = v);
                    Toggle("TMDB Ratings", "Show each title's TMDB score on its poster and page", vm.TmdbRatings, v => vm.TmdbRatings = v);
                    Toggle("Genre Categories", "Add Horror, Action, Comedy and more to Movies and Series, filled from every playlist in use", vm.TmdbGenres, v => vm.TmdbGenres = v);
                    Toggle("Trending", "This week's most popular on TMDB that your playlists have, at the top of Movies and Series", vm.TmdbTrending, v => vm.TmdbTrending = v);
                }
                break;

            case "channels":
                Heading("Categories");
                Go("Live TV Categories", "Show, hide and rename", () => _ = OpenCategoriesAsync("categories"), "categories");
                Go("Movie Categories", "Show, hide and rename", () => _ = OpenCategoriesAsync("moviecategories"), "moviecategories");
                Go("Series Categories", "Show, hide and rename", () => _ = OpenCategoriesAsync("seriescategories"), "seriescategories");
                Toggle("Recently Watched", "Add a Live TV category of the channels you watched last", vm.ShowRecent, v => vm.ShowRecent = v);
                Toggle("Genres", "Adds All Sports, All News, All Kids and more to Live TV, each gathering the playlist's categories with that in the name", vm.AutoGuideCategories, v => vm.AutoGuideCategories = v);
                Toggle("Channel Count In Categories", "Show how many channels each category has", vm.ShowChannelCount, v => vm.ShowChannelCount = v);
                Toggle("Favourites For Each Playlist", "With several playlists, also list the favourites of each one on its own", vm.FavouritesPerPlaylist, v => vm.FavouritesPerPlaylist = v);
                Heading("Channels");
                Go("Hidden Channels", "Bring back channels you have hidden", () => { _ = vm.RefreshHiddenCommand.ExecuteAsync(null); Open("hidden"); }, "hidden");
                Toggle("Hide Separator Channels", "Entries such as ##### SPORT #####", vm.HideHeaderChannels, v => vm.HideHeaderChannels = v);
                Heading("Channel Logos");
                Toggle("Logos from the Playlist", "Use the picture your provider sends", vm.LogosFromPlaylist, v => vm.LogosFromPlaylist = v);
                Toggle("Open-Source Logos", "Use a free logo set where a channel matches: correctly shaped pictures", vm.LogosFromOpenSource, v => vm.LogosFromOpenSource = v);
                Row("Your Logo Folder", vm.LogoPackFolder.Length > 0 ? vm.LogoPackFolder : "Images named like your channels", Tv.Text("Browse…", 14), () => vm.ChooseLogoFolderCommand.Execute(null));
                if (vm.LogoPackFolder.Length > 0) Row("Stop Using That Folder", null, null, () => { vm.LogoPackFolder = ""; Queue(); });
                Row("Clear Logo Cache", "Fetch the pictures again", null, () => vm.ClearLogoCacheCommand.Execute(null));
                Heading("Duplicate Channels");
                Note("Channels with the same name (HD, FHD, 4K) can be shown once. If the copy that plays fails, the next one is tried automatically.");
                Toggle("Merge Duplicate Channels", "Show each channel once", vm.MergeChannels, v => vm.MergeChannels = v);
                Toggle("Merge Across Playlists", "Treat the same channel in two playlists as one", vm.MergeAcross, v => vm.MergeAcross = v);
                Choice("Which Copy Plays First", "When a channel has several", new[] { ("Best quality", MergeBy.Resolution), ("First in the playlist", MergeBy.Latency) }, vm.MergeBy, v => vm.MergeBy = v);
                Heading("Names");
                Toggle("Tidy Channel Names", "Strip symbols from channel names", vm.RemoveNameSymbols, v => vm.RemoveNameSymbols = v);
                Toggle("Capitalise Names", "Show names written all in capitals in ordinary case", vm.CapitaliseNames, v => vm.CapitaliseNames = v);
                BuildStrips();
                break;

            case "live":
                Heading("Playing");
                Choice("Play on Start", "What plays in the guide when the app opens", new[] { ("Last channel", StartPlay.LastChannel), ("First favourite", StartPlay.FirstFavourite), ("Nothing", StartPlay.Nothing) }, vm.PlayOnStart, v => vm.PlayOnStart = v);
                Toggle("Enter Opens Full Screen", "One press on a channel goes straight to full screen; when off, the first press previews it", vm.OkFullScreen, v => vm.OkFullScreen = v);
                Toggle("Back Goes to Last Channel", "In full screen Live TV, Backspace or a remote's Back swaps your last two channels. Esc leaves", vm.BackGoesToLastChannel, v => vm.BackGoesToLastChannel = v);
                Heading("Player");
                Toggle("Recent Channels on the Player", "The row of channels you watched last, under the controls", vm.PlayerRecent, v => vm.PlayerRecent = v);
                Toggle("Minimise on Pop-Out", "Opening the pop-out window minimises Tellie. Going back from it brings Tellie up again", vm.MinimiseOnPopOut, v => vm.MinimiseOnPopOut = v);
                Heading("Catch-Up and Skipping");
                Toggle("Catch-Up", "Watch past programmes on channels that offer it", vm.CatchUpOn, v => vm.CatchUpOn = v);
                Numbers("Skip Step: Catch-Up", "How far the skip buttons and Left and Right jump while watching catch-up", SkipSteps.Choices, s => s + " seconds", vm.SkipSecondsCatchUp, v => vm.SkipSecondsCatchUp = v);
                Numbers("Skip Step: Paused Live TV", "How far the skip buttons and Left and Right jump when you are behind live", SkipSteps.Choices, s => s + " seconds", vm.SkipSecondsLive, v => vm.SkipSecondsLive = v);
                break;

            case "guide":
                Heading("Layout");
                Numbers("Guide Rows", "Channels on screen in the TV guide. For many rows, also lower Interface Size", new[] { 5, 7, 9, 11, 13, 15, 18, 20 }, r => $"{r}", vm.GuideRows, v => vm.GuideRows = v);
                Choice("Channel Name Width", "How much of the guide the channel names get", new[] { ("Small", ChannelNameWidth.Small), ("Medium", ChannelNameWidth.Medium), ("Large", ChannelNameWidth.Large), ("X-Large", ChannelNameWidth.XLarge) }, vm.NameWidth, v => vm.NameWidth = v);
                Toggle("Channel Numbers","Show numbers in the TV guide and let you type them", vm.ShowChannelNumbers, v => vm.ShowChannelNumbers = v);
                Toggle("Number from 1 in Each Category", "Counts channels by their place in the category, not the playlist's numbers. The number keys follow it", vm.NumberPerCategory, v => vm.NumberPerCategory = v);
                Toggle("Navigation Hints", "The line of key hints under the guide", vm.ShowNavHints, v => vm.ShowNavHints = v);
                Heading("Moving Around");
                Toggle("Wrap Around Channel List", "Down on the last channel goes to the first", vm.WrapChannelList, v => vm.WrapChannelList = v);
                Toggle("Hold Back for What's Playing", "Holding Back in the TV guide opens the channel playing in full screen", vm.HoldBackFullScreen, v => vm.HoldBackFullScreen = v);
                Heading("Reminders");
                Toggle("Switch Channel For Reminders", "When a reminded programme starts, change to its channel", vm.ReminderSwitchesChannel, v => vm.ReminderSwitchesChannel = v);
                Row("Send a Test Reminder", "Shows one now, so you know what to look for", null, () => vm.TestReminderCommand.Execute(null));
                Heading("Listings");
                Row("Update Guide Now", vm.GuideStatus.Length > 0 ? vm.GuideStatus : "Download the TV guide for every playlist", null,
                    () => { if (!vm.GuideBusy) _ = vm.UpdateGuideCommand.ExecuteAsync(null); });
                Numbers("Update Every", "How often the guide downloads again", new[] { 0, 6, 12, 24, 48, 72 }, h => h == 0 ? "Never" : $"{h} hours", vm.EpgUpdateIntervalHours, v => vm.EpgUpdateIntervalHours = v);
                Toggle("Update on Start", "Fetch the guide when the app opens", vm.EpgUpdateOnStart, v => vm.EpgUpdateOnStart = v);
                Numbers("Days Ahead", "Listings to come", Enumerable.Range(1, 14).ToArray(), d => d == 1 ? "1 day" : $"{d} days", vm.EpgDaysToKeep, v => vm.EpgDaysToKeep = v);
                Numbers("Days Back", "Past listings, for catch-up", Enumerable.Range(0, 8).ToArray(), d => d == 1 ? "1 day" : $"{d} days", vm.EpgPastDays, v => vm.EpgPastDays = v);
                Row("Clear Guide Data", "It downloads again at the next update", null, () => _ = vm.ClearGuideCommand.ExecuteAsync(null));
                Heading("Missing Listings");
                Toggle("Borrow a Sibling's Guide", "When a channel has no guide, use the one from its HD or SD twin", vm.BorrowSiblingGuide, v => vm.BorrowSiblingGuide = v);
                Toggle("Use Open-Source Guides", "Free guides from epgshare01.online (and i.mjh.nz for Pluto TV channels), for playlists with little or no guide", vm.UseOpenSourceGuide, v => vm.UseOpenSourceGuide = v);
                Go("Choose Guides", "Pick the countries you want, then update the guide", () => { if (vm.GuideFiles.Count == 0) _ = vm.LoadGuideFilesCommand.ExecuteAsync(null); Open("guides"); }, "guides");
                break;

            case "vod":
                Heading("Browsing");
                Choice("Sort By", "The order of posters", All<VodSort>().Select(o => (VodScreen.SortName(o.Item2), o.Item2)), vm.VodSort, v => vm.VodSort = v);
                Choice("Poster Size", "Smaller posters show more at once", All<PosterSize>(), vm.PosterSize, v => vm.PosterSize = v);
                Toggle("Remove Title Prefixes", "Hide tags such as \"TOP -\", \"NF -\" or \"UK:\" at the start of titles", vm.RemoveTitlePrefixes, v => vm.RemoveTitlePrefixes = v);
                Toggle("Recently Added Row", "Movies and Series show a row of the newest titles", vm.ShowRecentlyAdded, v => vm.ShowRecentlyAdded = v);
                Heading("Watching");
                Toggle("Play Next Episode", "Carry on to the next episode automatically", vm.AutoplayNext, v => vm.AutoplayNext = v);
                Numbers("Skip Step: Films and Series", "How far the skip buttons and Left and Right jump", SkipSteps.Choices, s => s + " seconds", vm.SkipSeconds, v => vm.SkipSeconds = v);
                Toggle("Keep Movies and Series Playing", "Back leaves them playing, as live TV does, with a Stop button", vm.KeepPlayingVod, v => vm.KeepPlayingVod = v);
                Toggle("Video on Film and Series Pages", "What is still playing shows on their pages in place of the cover art. Off: you only hear it", vm.TitlePageVideo, v => vm.TitlePageVideo = v);
                Toggle("Mark Watched Buttons", "Show Mark watched on films and episodes. What you watch to the end is marked without it", vm.MarkWatchedButtons, v => vm.MarkWatchedButtons = v);
                Row("Clear Continue Watching", "Empties the Continue watching lists in Movies and Series", null, () => _ = vm.ClearContinueWatchingCommand.ExecuteAsync(null));
                Note("To show, hide or rename categories, go to Channels & Categories.");
                break;

            case "sports":
                Heading("Scores");
                Toggle("Show the SportsHub Tab", "Live scores, tables and which channel shows each game", vm.SportsTab, v => vm.SportsTab = v);
                Toggle("Spoiler-Free", "Hide scores until you ask", vm.SpoilerFree, v => vm.SpoilerFree = v);
                Heading("What You Follow");
                Go("Favourite Competitions", "The ones SportsHub lists first", () => Open("leagues"), "leagues");
                Note("Teams you follow, one per line. To find a club, use Find a team in SportsHub.");
                var teams = Field(vm.TeamsText, "teams", t => vm.TeamsText = t);
                teams.AcceptsReturn = true;
                teams.Height = 92;
                Row("Save Teams", null, null, () => vm.SaveTeamsCommand.Execute(null));
                Heading("Reminders");
                Toggle("Game Reminders", "Remind me before my teams play", vm.SportsReminders, v => vm.SportsReminders = v);
                Numbers("Remind Me", "How long before a game starts", new[] { 5, 10, 15, 30, 60 }, n => $"{n} minutes before", vm.SportsReminderMinutes, v => vm.SportsReminderMinutes = v);
                Heading("Scoreboard on the Picture");
                Toggle("Scoreboard Button", "A football in the player's controls that shows scores and the league table beside the picture", vm.ScoreboardButton, v => vm.ScoreboardButton = v);
                Choice("Show On", "Which side of the picture", new[] { ("Right", "Right"), ("Left", "Left") }, vm.ScoreboardSide, v => vm.ScoreboardSide = v);
                Choice("Height", "How high up the side it sits", new[] { ("Top", "Top"), ("Middle", "Middle"), ("Lower", "Lower") }, vm.ScoreboardHeight, v => vm.ScoreboardHeight = v);
                Choice("What to Show", "Scores, the table, or both", new[] { ("Scores and table", "Both"), ("Scores only", "Scores"), ("Table only", "Table") }, vm.ScoreboardShow, v => vm.ScoreboardShow = v);
                Choice("League", "Automatic follows the game on this channel", new[] { ("Automatic", "") }.Concat(EspnClient.Leagues.Where(l => l.Sport == "Football").Select(l => (l.Name, l.Key))).ToArray(), vm.ScoreboardLeague, v => vm.ScoreboardLeague = v);
                Toggle("Other Leagues", "Also list today's scores from your favourite competitions", vm.ScoreboardOtherLeagues, v => vm.ScoreboardOtherLeagues = v);
                Numbers("Size", "How big the panel is", new[] { 70, 85, 100, 125, 150 }, n => n switch { 70 => "Smallest", 85 => "Small", 100 => "Normal", 125 => "Large", _ => "Largest" }, vm.ScoreboardSizePercent, v => vm.ScoreboardSizePercent = v);
                Toggle("Live Table", "Work the table out from the scores as they stand, instead of waiting for games to end", vm.ScoreboardLiveTable, v => vm.ScoreboardLiveTable = v);
                Numbers("Table Rows", "How many clubs the table lists", new[] { 5, 6, 8, 10, 12, 20 }, n => $"{n} clubs", vm.ScoreboardRows, v => vm.ScoreboardRows = v);
                Numbers("Solid", "How see-through the panel is: lower lets more of the picture show", new[] { 20, 35, 55, 75, 100 }, n => $"{n}%", vm.ScoreboardOpacity, v => vm.ScoreboardOpacity = v);
                Numbers("Refresh Every", "How often scores and the table update while it shows", new[] { 30, 60, 120, 300 }, n => $"{n} seconds", vm.ScoreboardRefreshSeconds, v => vm.ScoreboardRefreshSeconds = v);
                break;

            case "recording":
                Heading("Recordings");
                Toggle("Allow Recording", "Adds the Recordings tab and the record buttons", vm.RecordingOn, v => vm.RecordingOn = v);
                Toggle("Record Buttons", "Show Record in the live player. Recording from the guide still works when off", vm.RecordButtons, v => vm.RecordButtons = v);
                Row("Save Recordings In", vm.RecordFolder, Tv.Text("Change…", 14), () => { vm.ChooseRecordFolderCommand.Execute(null); Queue(); });
                Heading("Timing");
                Numbers("Start Early", "Begin this long before the programme", new[] { 0, 1, 2, 3, 5, 10, 15, 30 }, m => $"{m} min", vm.StartEarlyMin, v => vm.StartEarlyMin = v);
                Numbers("Finish Late", "Carry on this long after the programme", new[] { 0, 1, 2, 5, 10, 15, 30, 60 }, m => $"{m} min", vm.EndLateMin, v => vm.EndLateMin = v);
                Toggle("Keep the PC Awake", "While a recording is running or about to start", vm.KeepAwake, v => vm.KeepAwake = v);
                break;

            case "picture":
                Heading("Picture");
                Choice("Picture Shape", "How the picture fills the screen", Enum.GetValues<VideoAspect>().Select(a => (PlayerViewModel.AspectName(a), a)), vm.VideoAspect, v => vm.VideoAspect = v);
                Toggle("Hardware Decoding", "Turn off if the picture stutters or shows blocks", vm.HardwareDecoding, v => vm.HardwareDecoding = v);
                Numbers("Extra Buffering", "Helps unsteady streams; channels take longer to start", new[] { 0, 1, 2, 3, 5, 10, 15, 30 }, s => s == 0 ? "Automatic" : $"{s} s", vm.BufferSeconds, v => vm.BufferSeconds = v);
                Heading("Sound");
                Numbers("Audio Delay", "Use when lips and sound do not match", new[] { -1000, -500, -300, -200, -100, -50, 0, 50, 100, 200, 300, 500, 1000 }, ms => $"{ms} ms", vm.AudioDelayMs, v => vm.AudioDelayMs = v);
                Choice("Film and Series Audio", "Play this language when the film or episode has it", AudioLanguages.All.Select(l => (l.Name, l.Code)).Prepend(("The file's own", "")), vm.VodAudioLanguage, v => vm.VodAudioLanguage = v);
                Toggle("Dolby And DTS Passthrough", "Send surround sound on undecoded, for a receiver or soundbar that decodes it. Takes effect the next time Tellie starts", vm.AudioPassthrough, v => vm.AudioPassthrough = v);
                Heading("Subtitles");
                Toggle("Show Subtitles", "Turn them on automatically when a stream has them", vm.SubtitlesOn, v => vm.SubtitlesOn = v);
                Choice("Subtitle Language", "Which one to show when a stream has several", AudioLanguages.SubtitleChoices(vm.SubtitleLanguage), vm.SubtitleLanguage, v => vm.SubtitleLanguage = v);
                break;

            case "appearance":
                Heading("Theme");
                Go("Theme", vm.SelectedTheme?.Name, () => Open("themes"), "themes");
                Choice("Accent Colour", "Highlights and switches", All<ThemeColour>(), vm.ThemeColour, v => vm.ThemeColour = v);
                // Offered only where they change something.
                if (vm.ThemeColour == ThemeColour.Custom) Ask("Custom Accent", "A colour code, for example #FF66AA", vm.CustomColours, v => vm.CustomColours = v);
                if (vm.SelectedTheme is { } chosen && ScreenPalettes.For(chosen.Id) == null && !ThemeCatalogue.Spec(chosen.Id).Dark)
                    Toggle("Dark Variant", "A dark version of this theme", vm.ThemeDark, v => vm.ThemeDark = v);
                Heading("Layout");
                Numbers("Interface Size", "Make text and buttons bigger or smaller", new[] { 50, 60, 70, 80, 90, 100, 110, 115 }, p => p == 100 ? "Normal" : $"{p}%", vm.InterfaceSizePercent, v => vm.InterfaceSizePercent = v);
                Toggle("Alternative UI", "The menu slides out from the left, with a rounded picture and a simpler guide. Turn off for the classic look", vm.ModernLayout, v => vm.ModernLayout = v);
                Heading("Opening and Animation");
                Choice("Animation Speed", "How long pages, panels and pictures take to fade and slide", new[] { ("Short", AnimationSpeed.Short), ("Medium", AnimationSpeed.Medium), ("Long", AnimationSpeed.Long), ("Very long", AnimationSpeed.VeryLong) }, vm.AnimationSpeed, v => vm.AnimationSpeed = v);
                Choice("Opening Animation", "Plays as Tellie opens. Picking one shows it", new[] { ("Switch-on", OpeningStyle.SwitchOn), ("Broadcast", OpeningStyle.Broadcast), ("Comet", OpeningStyle.Comet), ("Neon", OpeningStyle.Neon), ("Spark", OpeningStyle.Spark), ("Mosaic", OpeningStyle.Mosaic) },
                    vm.OpeningStyle, v => { vm.OpeningStyle = v; (TopLevel.GetTopLevel(this) as MainWindow)?.PlayOpening(v); });
                Toggle("Opening Sound", "Play a sound with the animation", vm.OpeningSoundOn, v => { vm.OpeningSoundOn = v; if (v) (TopLevel.GetTopLevel(this) as MainWindow)?.PlayOpening(vm.OpeningStyle); });
                if (vm.OpeningSoundOn)
                    Choice("Which Sound", "Picking one plays it", new[] { ("Swell", OpeningSound.Swell), ("Marimba", OpeningSound.Marimba), ("Sparkle", OpeningSound.Sparkle), ("Whoosh", OpeningSound.Whoosh), ("Switch-on", OpeningSound.SwitchOn), ("Old TV", OpeningSound.OldTv) },
                        vm.OpeningTune, v => { vm.OpeningTune = v; (TopLevel.GetTopLevel(this) as MainWindow)?.PlayOpening(vm.OpeningStyle); });
                Heading("Top Menu");
                foreach (var (key, usual) in new[] { ("movies", "Movies"), ("series", "Series"), ("sports", "SportsHub"), ("recordings", "Recordings"), ("search", "Search") })
                    Toggle(usual, "Show this in the top menu", vm.TabShown(key), v => vm.ShowTab(key, v));
                Toggle("Settings in the Category List", "Move Settings out of the menu bar into the guide's category list (click the logo). Turn off to have it in the menu bar", vm.SettingsInCategoryList, v => vm.SettingsInCategoryList = v);
                Heading("Clock");
                Toggle("Show the Clock", "Next to the tabs", vm.ShowClock, v => vm.ShowClock = v);
                Toggle("24-Hour Clock", "19:30 rather than 7:30 PM", vm.Clock24h, v => vm.Clock24h = v);
                Choice("Clock While Playing", "Where the time sits in full screen: with the controls at the bottom right, or in a top corner", new[] { ("Bottom right", PlayerClockCorner.BottomRight), ("Top right", PlayerClockCorner.TopRight), ("Top left", PlayerClockCorner.TopLeft) }, vm.PlayerClockCorner, v => vm.PlayerClockCorner = v);
                Heading("Home Page");
                Toggle("Home Page", "The first tab: what you were watching, your channels and today's sport. Off: the app opens on Live", vm.HomePage, v => vm.HomePage = v);
                if (vm.HomePage)
                    foreach (var (key, title, place) in vm.HomeRowPlaces)
                        Numbers(title, "Where this row comes on the Home page", Enumerable.Range(0, Tellie.Core.HomeRows.All.Count + 1).ToArray(),
                            p => p == 0 ? "Off" : p == 1 ? "Top" : $"Row {p}", place, p => vm.PlaceHomeRow(key, p));
                break;

            case "remote":
                Heading("Everywhere");
                Keys("Arrows · Enter", "Move the highlight and choose; the mouse does the same");
                Keys("Esc or Backspace", "Back");
                Keys("Right-click · Menu key · hold Enter", "Options for a channel, programme or category");
                Keys("Hold and drag", "Move a channel or category to a new place");
                Heading("TV guide");
                Keys("Hold Left", "Categories");
                Keys("Hold Right", "Jump to the top");
                Keys("Shift + mouse wheel", "Move through time");
                Heading("While watching");
                Keys("Up / Down · Page Up / Down", "Change channel (volume for films)");
                Keys("Left / Right", "Skip back and forward in films and recordings");
                Keys("0 – 9", "Go to a channel number");
                Keys("Space", "Pause");
                Keys("M", "Mute");
                Keys("F or F11", "Full screen");
                Keys("P", "Pop the picture out into a small window on top");
                Keys("A", "Picture shape");
                Keys("[  ]", "Audio delay");
                Keys("Ctrl + S", "Save a picture");
                Keys("Ctrl + R", "Record now");
                break;

            case "parental":
                Heading("PIN");
                Note("The PIN can lock the whole of Tellie, or only what you choose below. A backup word opens it too if the PIN is forgotten. Both are stored as salted hashes on this PC and are never put in a backup.");
                Row(vm.HasPin ? "Change PIN" : "Set a PIN", vm.HasPin ? "Parental controls are on" : "Parental controls are off", null, () => { vm.SetPinCommand.Execute(null); Queue(); }, "pin");
                if (vm.HasPin)
                {
                    Row("Turn Off", "Remove the PIN", null, () => { vm.RemovePinCommand.Execute(null); Queue(); });
                    Row("Lock Now", "Ask for the PIN again straight away", null, () => vm.LockNowCommand.Execute(null));
                }
                Toggle("Lock the Whole App", "Ask for the PIN to open Tellie at all", vm.LockApp, v => vm.LockApp = v);
                Toggle("Lock Settings", "Ask for the PIN to open this screen", vm.LockSettings, v => vm.LockSettings = v);
                // "Always" lasts no longer than "App", so only the two that differ are offered.
                Choice("Stay Unlocked", "After the PIN for something locked. A title over the age limit or unrated asks each time", new[] { ("Until you exit Tellie", UnlockFor.App), ("For one hour", UnlockFor.Hour) },
                    vm.UnlockFor == UnlockFor.Always ? UnlockFor.App : vm.UnlockFor, v => vm.UnlockFor = v);
                Heading("What is Locked");
                Note("To lock a single channel, right-click it in the guide.");
                if (vm.HasPin) Go("Locked Categories", "Live TV, film and series categories that need the PIN", () => _ = OpenLocksAsync(), "locks");
                Numbers("Age Limit", "Programmes rated above this need the PIN", new[] { 0, 7, 12, 15, 16, 18 }, a => a == 0 ? "Off" : a.ToString(), vm.AgeLimit, v => vm.AgeLimit = v);
                Toggle("Lock Unrated", "Anything with no age rating needs the PIN. Most films and series carry none, so they would all ask", vm.LockUnrated, v => vm.LockUnrated = v);
                Heading("Adult Content");
                Toggle("Hide Adult Content", "Leaves XXX and adult categories and titles out of Movies, Series, the category lists and search. It goes by names, so a few may slip through. Turning it off asks for the PIN when there is one", vm.HideAdult, v => vm.HideAdult = v);
                break;

            case "app":
                Heading("Closing");
                Toggle("Keep Running When Closed", "Closing the window minimises Tellie instead, for reminders and recordings", vm.CloseToTray, v => vm.CloseToTray = v);
                Toggle("Stop Playback When Closed", "Closing the window also stops what is playing", vm.StopPlaybackInTray, v => vm.StopPlaybackInTray = v);
                Toggle("Ask Before Exiting", "Check before closing the app", vm.ConfirmExit, v => vm.ConfirmExit = v);
                Heading("Starting");
                Toggle("Open Maximised", "The window fills the screen, keeping the taskbar. F11 is full screen", vm.StartMaximised, v => vm.StartMaximised = v);
                Toggle("Start Minimised", "Open on the taskbar without showing the window", vm.StartMinimisedToTray, v => vm.StartMinimisedToTray = v);
                Toggle("Start With the Computer", "Open Tellie when you log in", LinuxDesktop.StartsWithComputer, LinuxDesktop.SetStartWithComputer);
                Heading("Updates");
                Toggle("Check for Updates", "Installed copies look on GitHub at start and update the next time they open", vm.CheckForUpdates, v => vm.CheckForUpdates = v);
                break;

            case "backup":
                Heading("Backup & Restore");
                Note("A backup holds your playlists, categories, favourites, custom groups, watch progress and settings, never your PIN. Logins go in only when Include Logins is on; without them, you type them again when you restore.");
                Row("Include Logins", "The file then holds your passwords in readable form: anyone who gets it can use your accounts", Tv.Switch(vm.IncludeLogins), () => vm.IncludeLogins = !vm.IncludeLogins);
                Row("Save a Backup", "Write everything to a file", null, () => _ = vm.ExportCommand.ExecuteAsync(null));
                Row("Save a Backup for Android TV", "The same lists in the format the Android app restores, with no settings", null, () => _ = vm.ExportAndroidCommand.ExecuteAsync(null));
                Row("Restore from a Backup", "Add the playlists and settings from a file", null, () => _ = vm.ImportCommand.ExecuteAsync(null));
                if (vm.BackupStatus.Length > 0) Note(vm.BackupStatus);
                break;

            case "sync":
                SyncPage();
                break;

            case "about":
                Heading("Tellie " + vm.Version);
                Note("Free software released under the GNU General Public License v3, with credits and licence in the NOTICE and LICENSE files beside the app. It plays only the playlists you add; it provides no channels or content. Interface font: Inter (SIL Open Font License).");
                Row("Open Data Folder", vm.DataFolder, null, () => vm.OpenDataCommand.Execute(null));
                Row("Open Logs", vm.LogFolder, null, () => vm.OpenLogsCommand.Execute(null));
                break;
        }
    }

    private void Keys(string keys, string what) => Row(keys, what, null, () => { });

    // ---- Playlists -----------------------------------------------------------------------------------------------------

    private static string Describe(PlaylistItem item)
    {
        var parts = new List<string> { item.Kind, item.LastSync };
        if (!item.Provider.Enabled) parts.Add("Off");
        if (item.Status.Length > 0) parts.Add(item.Status);
        return string.Join(" · ", parts);
    }

    private static TextBlock DescriptionOf(Button row) => ((StackPanel)((DockPanel)row.Content!).Children[^1]).Children.OfType<TextBlock>().Last();

    /// <summary>Keeps a row's description current while its playlist downloads, without rebuilding the list.</summary>
    private static void Follow(PlaylistItem item, TextBlock description)
    {
        void Changed(object? s, PropertyChangedEventArgs e) => Dispatcher.UIThread.Post(() => description.Text = Describe(item));
        description.AttachedToVisualTree += (_, _) => { item.PropertyChanged -= Changed; item.PropertyChanged += Changed; description.Text = Describe(item); };
        description.DetachedFromVisualTree += (_, _) => item.PropertyChanged -= Changed;
        if (description.IsAttachedToVisualTree()) item.PropertyChanged += Changed;
    }

    private void BuildPlaylist()
    {
        var item = _lists.Items.FirstOrDefault(i => i.Provider.Id == _playlistId);
        if (item == null) { _sub = null; Build(); return; }
        Title(item.Name);
        var update = Row("Update Now", Describe(item), null, () => _ = _lists.RefreshCommand.ExecuteAsync(item), "update");
        Follow(item, DescriptionOf(update));
        Row("Edit", "Address, login and options", null, () => _lists.EditCommand.Execute(item));
        Row("In Use", "Show this playlist's channels, films and series", Tv.Switch(item.Provider.Enabled), () => _ = _lists.ToggleCommand.ExecuteAsync(item));
        Row("Move Up", "Earlier in the list of playlists", null, () => _ = _lists.MoveAsync(item, -1));
        Row("Move Down", "Later in the list of playlists", null, () => _ = _lists.MoveAsync(item, +1));
        var mediaServer = item.Provider.Type is ProviderType.Jellyfin or ProviderType.Emby;
        if (!mediaServer) KindRow(item, "Channels", "Live channels from this playlist", Kind.Live);
        KindRow(item, "Films", "Films from this playlist", Kind.Movie);
        KindRow(item, "Series", "Series from this playlist", Kind.Series);
        if (item.Provider.Type is not (ProviderType.Jellyfin or ProviderType.Emby))
            Row("Hide New Categories", "Categories the provider adds from now on arrive switched off", Tv.Switch(item.Provider.HideNewCategories), () => _ = _lists.ToggleHideNewCommand.ExecuteAsync(item));
        Row("Remove", "Deletes it and everything loaded from it", null, () => _ = _lists.DeleteCommand.ExecuteAsync(item));
    }

    /// <summary>One switch per kind of content: off removes it from this playlist, on downloads it.</summary>
    private void KindRow(PlaylistItem item, string title, string detail, Kind kind) =>
        Row(title, detail, Tv.Switch(item.Provider.Loads(kind)), () => _ = _lists.SetKindAsync(item, kind, !item.Provider.Loads(kind)));

    /// <summary>Words to take out of names, for each playlist.</summary>
    private void BuildStrips()
    {
        foreach (var item in _lists.Items)
        {
            Note(_lists.Items.Count > 1 ? $"Words to remove from names in {item.Name}:" : "Words to remove from names:");
            Label("From channel, movie and series names, comma separated (for example VIP:, UK:)");
            Field(item.NameStrip, "strip" + item.Provider.Id, v => item.NameStrip = v);
            Label("From category names, comma separated");
            Field(item.CategoryStrip, "category-strip" + item.Provider.Id, v => item.CategoryStrip = v);
            var apply = Row("Apply and Reload", Describe(item), null, () => _ = _lists.ApplyStripsCommand.ExecuteAsync(item), "apply" + item.Provider.Id);
            Follow(item, DescriptionOf(apply));
        }
    }

    private void BuildForm()
    {
        var f = _lists;
        Title(f.EditingId == 0 ? "Add Playlist" : "Edit Playlist");
        // A saved playlist keeps its type: changing it would leave the old login in a form that cannot use it.
        if (f.EditingId == 0)
            Choice("Type", "What your provider or server gave you", new[]
            {
                ("Xtream login", ProviderType.Xtream), ("M3U address or file", ProviderType.M3u), ("Stalker portal (MAC address)", ProviderType.Stalker),
                ("Dispatcharr server", ProviderType.Dispatcharr),
                ("Jellyfin server", ProviderType.Jellyfin), ("Emby server", ProviderType.Emby),
            }, f.SourceType, v => f.SourceType = v);
        Label("Name (optional)");
        Field(f.Name, "name", v => f.Name = v);
        Label(f.SourceType switch
        {
            ProviderType.Xtream => "Server address",
            ProviderType.Stalker => "Portal address, for example http://portal.example.com/c/",
            ProviderType.Jellyfin or ProviderType.Emby => "Server address, for example nas:8096",
            ProviderType.Dispatcharr => "Server address, for example http://192.168.1.10:9191",
            _ => "Playlist address or file",
        });
        Field(f.Url, "url", v => f.Url = v);
        if (f.IsM3u) Row("Choose a File…", "Use an .m3u file on this PC", null, () => { f.ChooseFileCommand.Execute(null); Queue(); }, "file");
        else if (f.IsDispatcharr)
        {
            Label("API key (optional)");
            Field(f.Password, "api-key", v => f.Password = v, secret: true);
            Note("Needed for recordings on the server. Make one in Dispatcharr: your user, API key.");
        }
        else if (f.IsStalker)
        {
            Label("MAC address of your box, like 00:1A:79:12:34:56");
            Field(f.Username, "mac", v => f.Username = v);
            Label("Serial number (optional)");
            Field(f.Serial, "serial", v => f.Serial = v);
            Label("Device ID (optional)");
            Field(f.DeviceId, "device-id", v => f.DeviceId = v);
            Label("Device ID 2 (optional)");
            Field(f.DeviceId2, "device-id2", v => f.DeviceId2 = v);
            Label("Box model (optional, MAG250 if empty)");
            Field(f.Model, "model", v => f.Model = v);
        }
        else
        {
            Label(f.IsMediaServer ? "Username on the server" : "Username");
            Field(f.Username, "user", v => f.Username = v);
            Label("Password");
            Field(f.Password, "password", v => f.Password = v, secret: true);
            if (f.IsMediaServer) Note(f.EditingId == 0 ? "The password is used once to sign in. Only the sign-in token is kept on this PC."
                : "Leave both boxes empty to keep the current sign-in. Fill them in to sign in again.");
            else Toggle("HLS Streams", "Use m3u8 instead of TS", f.Hls, v => f.Hls = v);
        }

        Heading("More Options");
        Toggle("Accept a Self-Signed Certificate", "Only if this server's https address is refused. Its certificate is not checked, so someone on your network could pose as it", f.AllowSelfSigned, v => f.AllowSelfSigned = v);
        Label("Player identity (User-Agent), if your provider needs one");
        Field(f.UserAgent, "agent", v => f.UserAgent = v);
        if (!f.IsMediaServer)
        {
            Label("Extra guide (XMLTV) addresses, one per line");
            var guides = Field(f.ExtraGuides, "guides-field", v => f.ExtraGuides = v);
            guides.AcceptsReturn = true;
            guides.MinHeight = 56;
            Toggle("Load Live TV", "Channels", f.LoadLive, v => f.LoadLive = v);
        }
        Toggle("Load Movies", "Films on demand", f.LoadMovies, v => f.LoadMovies = v);
        Toggle("Load Series", "Box sets", f.LoadSeries, v => f.LoadSeries = v);
        if (f.IsXtream || f.IsM3u) Numbers("Catch-Up Time Shift", "If past programmes start early or late", new[] { -180, -120, -60, -30, -15, 0, 15, 30, 60, 120, 180 }, m => $"{m} min", f.CatchUpOffset, v => f.CatchUpOffset = v);

        if (f.FormError.Length > 0)
        {
            var error = Tv.Text(f.FormError, 13).With(margin: new Thickness(0, 6));
            error.Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
            error.TextWrapping = TextWrapping.Wrap;
            _rows.Children.Add(error);
            Dispatcher.UIThread.Post(error.BringIntoView, DispatcherPriority.Loaded);
        }
        Row("Save and Load", "Store the playlist and download it", null, () => _ = f.SaveCommand.ExecuteAsync(null), "save");
        Row("Cancel", null, null, () => f.CancelCommand.Execute(null), "cancel");
    }

    // ---- Other sub-pages ----------------------------------------------------------------------------------------------

    private void BuildGuideFiles()
    {
        Title("Open-Source Guides");
        Note(_vm.GuideStatus);
        Row("Read the List Again", null, null, () => _ = _vm.LoadGuideFilesCommand.ExecuteAsync(null), "reload");
        foreach (var file in _vm.GuideFiles) Row(file.Name, null, Tv.Switch(file.IsOn), () => { file.IsOn = !file.IsOn; Queue(); }, "g" + file.Key);
    }

    private void BuildHidden()
    {
        Title("Hidden Channels");
        if (_vm.HiddenChannels.Count == 0) Note("No channels are hidden.");
        foreach (var h in _vm.HiddenChannels) Row(h.Name, null, Tv.Text("Show again", 13), () => _ = _vm.UnhideCommand.ExecuteAsync(h), "h" + h.Channel.Id);
        if (_vm.HiddenChannels.Count == 0) Row("Back", null, null, Up);
    }

    private async Task OpenCategoriesAsync(string page)
    {
        _categoryFilter = "";
        await _vm.LoadCategoryChoicesAsync();
        Open(page);
    }

    private void BuildCategories(string title, Func<SettingsViewModel, List<CategoryChoice>> list, string thing)
    {
        var rows = new List<(CategoryChoice Category, Button Row)>();
        bool Matches(CategoryChoice c) => _categoryFilter.Length == 0 || c.Name.Contains(_categoryFilter, StringComparison.OrdinalIgnoreCase);
        // Hide All and Show All apply to what the search leaves showing.
        async void Set(bool shown) { await _vm.ShowCategoriesAsync(rows.Where(r => Matches(r.Category)).Select(r => r.Category).ToList(), shown); Queue(); }
        Title(title);
        var categories = list(_vm);
        if (categories.Count == 0) { Note("No categories yet."); Row("Back", null, null, Up); return; }
        Label("Search categories");
        var search = Field(_categoryFilter, "categorysearch", text =>
        {
            _categoryFilter = text.Trim();
            foreach (var (category, row) in rows) row.IsVisible = Matches(category);
        });
        Row("Hide All", "Hides the ones shown below, so clear the search to hide every category. Then switch on the ones you want", null, () => Set(false), "hideall");
        Row("Show All", "Shows the ones shown below", null, () => Set(true), "showall");
        Note("Right-click a category to rename it.");
        // "series" is the same for one and for many.
        foreach (var c in categories) rows.Add((c, CategoryRow(c, c.Count == 1 || thing == "series" ? $"{c.Count} {thing}" : $"{c.Count} {thing}s")));
        foreach (var (category, row) in rows) row.IsVisible = Matches(category);
        if (_categoryFilter.Length > 0) search.CaretIndex = search.Text?.Length ?? 0;
    }

    /// <summary>One category with its switch. Turning it redraws the switch alone, not the hundreds of rows around it.</summary>
    private Button CategoryRow(CategoryChoice category, string? description)
    {
        Button? row = null;
        row = Row(category.Name, description, Tv.Switch(category.Shown), async () =>
        {
            await _vm.ShowCategoriesAsync(new[] { category }, !category.Shown);
            var content = (DockPanel)row!.Content!;
            var old = content.Children[0];
            var now = Tv.Switch(category.Shown);
            DockPanel.SetDock(now, Dock.Right);
            now.Margin = old.Margin;
            content.Children.RemoveAt(0);
            content.Children.Insert(0, now);
        }, "cat" + category.Id);
        void Menu() => TvMenu.Show(category.Name, new[]
        {
            new MenuEntry("Rename category", async () => { await _vm.RenameCategoryAsync(category); Queue(); }),
        });
        row.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Right) { e.Handled = true; Menu(); } };
        row.KeyDown += (_, e) => { if (e.Key == Key.Apps) { e.Handled = true; Menu(); } };
        return row;
    }

    private async Task OpenLocksAsync()
    {
        _categoryFilter = "";
        if (await _vm.OpenLocksAsync()) Open("locks");
    }

    private void BuildLocks()
    {
        var rows = new List<(CategoryChoice Category, Button Row, TextBlock Heading)>();
        bool Matches(CategoryChoice c) => _categoryFilter.Length == 0 || c.Name.Contains(_categoryFilter, StringComparison.OrdinalIgnoreCase);
        void Filter()
        {
            foreach (var (category, row, _) in rows) row.IsVisible = Matches(category);
            foreach (var group in rows.GroupBy(r => r.Heading))
            {
                group.Key.IsVisible = group.Any(r => Matches(r.Category));
                if (group.Key.Parent?.Parent is Border frame && frame.Classes.Contains("group")) frame.IsVisible = group.Key.IsVisible;
            }
        }
        Title("Locked Categories");
        if (_vm.Categories.Count + _vm.MovieCategories.Count + _vm.SeriesCategories.Count == 0) { Note("No categories yet."); Row("Back", null, null, Up); return; }
        Note("Switched on, what is in the category needs the PIN, wherever it is opened from.");
        Label("Search categories");
        var search = Field(_categoryFilter, "locksearch", text => { _categoryFilter = text.Trim(); Filter(); });
        foreach (var (title, list) in new[] { ("Live TV", _vm.Categories), ("Movies", _vm.MovieCategories), ("Series", _vm.SeriesCategories) })
        {
            if (list.Count == 0) continue;
            Heading(title);
            var heading = (TextBlock)_rows.Children[^1];
            foreach (var c in list) rows.Add((c, LockRow(c), heading));
        }
        Filter();
        if (_categoryFilter.Length > 0) search.CaretIndex = search.Text?.Length ?? 0;
    }

    private Button LockRow(CategoryChoice category)
    {
        Button? row = null;
        row = Row(category.Name, null, Tv.Switch(category.Locked), async () =>
        {
            await _vm.LockCategoryAsync(category, !category.Locked);
            var content = (DockPanel)row!.Content!;
            var old = content.Children[0];
            var now = Tv.Switch(category.Locked);
            DockPanel.SetDock(now, Dock.Right);
            now.Margin = old.Margin;
            content.Children.RemoveAt(0);
            content.Children.Insert(0, now);
        }, "lock" + category.Id);
        return row;
    }

    /// <summary>A theme's tile: its background, menu, rows and focus colour, and the logo that comes with it.</summary>
    private static Border ThemePicture(ThemeCard theme, bool chosen, bool logoMatches)
    {
        static SolidColorBrush Hex(string value) => new(Color.TryParse(value.Trim(), out var c) ? c : Colors.Gray);
        var p = ScreenPalettes.For(theme.Id);
        var back = Hex(p?.Middle ?? theme.Bg);
        var cell = Hex(p?.Cell ?? theme.Panel);
        var focus = Hex(p?.Focus ?? theme.Accent);
        var text = Hex(p?.Text ?? theme.Text);
        static Border Bar(double width, double height, IBrush fill, double right = 0) =>
            new() { Width = width, Height = height, CornerRadius = new CornerRadius(height / 2), Background = fill, Margin = new Thickness(0, 0, right, 0), VerticalAlignment = VerticalAlignment.Center };
        var logo = new Image { Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0), Source = AppLogo.Of(ThemeLogo.For(logoMatches ? theme.Id : ThemeId.Purple).Name) };
        var menu = Tv.Row(logo, Bar(34, 10, focus, 5), Bar(24, 6, cell, 5), Bar(24, 6, cell));
        var rows = Tv.Column(Bar(156, 9, focus).With(margin: new Thickness(0, 7, 0, 0)), Bar(156, 9, cell).With(margin: new Thickness(0, 4, 0, 0)));
        var name = Tv.Text((chosen ? "✓ " : "") + theme.Name, 12, FontWeight.SemiBold).With(margin: new Thickness(0, 7, 0, 0));
        name.Foreground = text;
        return new Border { Width = 176, CornerRadius = new CornerRadius(8), Background = back, Padding = new Thickness(10), Child = Tv.Column(menu, rows, name) };
    }

    private void BuildThemes()
    {
        Title("Theme");
        Toggle("Logo Matches Theme", "When off, the purple logo stays with every theme", _vm.LogoMatchesTheme, v => _vm.LogoMatchesTheme = v);
        // Room around the cards: the one with focus grows a little and would be cut off at the edge of the page.
        var grid = new WrapPanel { Margin = new Thickness(12, 8, 8, 8) };
        foreach (var theme in _vm.Themes)
        {
            var button = Tv.Button("frame", ThemePicture(theme, _vm.SelectedTheme == theme, _vm.LogoMatchesTheme), () => { _vm.SelectedTheme = theme; Queue(); });
            button.Tag = "theme" + theme.Id;
            button.Margin = new Thickness(0, 0, 8, 8);
            grid.Children.Add(button);
        }
        _rows.Children.Add(grid);
    }

    private void BuildLeagues()
    {
        Title("Favourite Competitions");
        foreach (var group in _vm.LeagueChoices.GroupBy(l => l.Note))
        {
            Heading(group.Key);
            foreach (var league in group) Row(league.Name, null, Tv.Switch(league.IsOn), () => { league.IsOn = !league.IsOn; Queue(); }, "l" + league.Key);
        }
    }

    // ---- Keys -----------------------------------------------------------------------------------------------------------

    private void FocusFirstRow() => Dispatcher.UIThread.Post(() =>
        _rows.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c is Button or TextBox && c.Focusable && c.IsEffectivelyVisible)?.Focus(NavigationMethod.Directional),
        DispatcherPriority.Loaded);

    public bool HandleKey(Key key, KeyModifiers mods)
    {
        if (Tv.HasFocusWithin(_rows) && Focused is Button { Parent: not WrapPanel })
        {
            if (key == Key.Right) return true;
            if (key == Key.Left)
            {
                if (_sub != null) Up();
                else ShowHome();
                return true;
            }
        }
        return false;
    }

    public bool HandleBack()
    {
        if (_lists.FormOpen) { _lists.CancelCommand.Execute(null); FocusFirstRow(); return true; }
        if (_sub != null) { Up(); return true; }
        if (!_atHome) { ShowHome(); return true; }
        _shell.Navigate("live");
        return true;
    }

    public void FocusDefault()
    {
        if (_atHome) _buttons[_group].Focus(NavigationMethod.Directional);
        else FocusFirstRow();
    }
}
