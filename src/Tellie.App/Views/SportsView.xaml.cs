using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tellie.App.Controls;
using Tellie.App.ViewModels;
using Tellie.Core.Sports;

namespace Tellie.App.Views;

/// <summary>SportsHub: the followed team's home page, the games of a day, league tables and the settings.</summary>
public partial class SportsView : UserControl, ITvPage
{
    private SportsViewModel? _vm;
    private string _page = "home";
    private string _section = "teams";
    private string? _team;
    private string? _visit;                 // a team being looked at, on the "team" page
    private League? _visitFrom;
    private string _back = "home";
    private League? _homeLeague;
    private int _ticket, _searchTicket;
    private string _teamQuery = "";
    private bool _focusSearch;
    private Func<Task>? _search;
    private readonly System.Windows.Threading.DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(400) };
    /// <summary>Brings the home page's scores up to date while it stays open: a live score left alone would only show what it was on arrival.</summary>
    private readonly System.Windows.Threading.DispatcherTimer _liveRefresh = new() { Interval = TimeSpan.FromSeconds(60) };
    private League? _tableLeague, _teamLeague;
    private readonly System.Windows.Threading.DispatcherTimer _matchRefresh = new() { Interval = TimeSpan.FromSeconds(30) };
    private GameItem? _match;
    private string _matchBack = "home";
    private StackPanel? _matchInfo;
    private TextBlock? _matchScore, _matchStatus;
    private bool _later;                 // the Games page is showing the fortnight ahead rather than one day
    private League? _gamesLeague;        // null for every competition shown on the Games page
    private League? _upcomingLeague;    // null for all the followed competitions
    private Grid? _hero;
    private GameItem? _heroGame;
    private readonly Dictionary<string, Button> _pills = new();
    private Button? _firstCard;

    public SportsView()
    {
        InitializeComponent();
        _typing.Tick += (_, _) => { _typing.Stop(); _ = _search?.Invoke(); };
        // Home only: the other pages are cleared and redrawn from nothing, which would flicker once a minute.
        _liveRefresh.Tick += (_, _) => { if (IsVisible && _vm != null && _page == "home") _ = ShowAsync(keepFocus: true); };
        _matchRefresh.Tick += (_, _) => { if (IsVisible && _page == "match") _ = FillMatchAsync(_ticket); };
        IsVisibleChanged += (_, _) => { if (IsVisible) { _liveRefresh.Start(); _matchRefresh.Start(); } else { _liveRefresh.Stop(); _matchRefresh.Stop(); } };
        DataContextChanged += (_, _) =>
        {
            if (_vm != null || DataContext is not SportsViewModel vm) return;
            _vm = vm;
            vm.Changed += () => { if (_skipChanged) { _skipChanged = false; return; } _ = ShowAsync(keepFocus: true); };
            BuildPills();
            _ = ShowAsync(keepFocus: false);
        };
    }

    private static Border Panel(UIElement? child = null)
    {
        var panel = new Border { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Child = child };
        panel.SetResourceReference(Border.BackgroundProperty, "TvWashFaint");
        panel.SetResourceReference(Border.BorderBrushProperty, "TvWash");
        return panel;
    }

    private static ScrollViewer Scroll(UIElement content, bool horizontal = false)
    {
        var s = new ScrollViewer
        {
            Content = content, Focusable = false, Background = Brushes.Transparent,
            HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden,
        };
        return s;
    }

    private void BuildPills()
    {
        Pills.Children.Clear();
        _pills.Clear();
        var sport = Tv.Button("TvPill", $"{_vm!.Sport} ▾", ChooseSport);
        sport.Margin = new Thickness(0);
        _pills["sport"] = sport;
        Picker.Children.Clear();
        Picker.Children.Add(Tv.Muted("Sport", 11).With(v: VerticalAlignment.Center, margin: new Thickness(0, 0, 6, 0)));
        Picker.Children.Add(sport);
        foreach (var (key, label) in new[] { ("home", "My Sport"), ("games", "Games"), ("standings", "Standings"), ("settings", "SportsHub settings") })
        {
            var pill = Tv.Button("TvPill", label, () => Go(key));
            Tv.SetSelected(pill, key == _page);
            _pills[key] = pill;
            Pills.Children.Add(pill);
        }
        var find = Tv.Button("TvPill", Tv.Row(Tv.Icon(Icons.Search, 12).With(v: VerticalAlignment.Center, margin: new Thickness(0, 0, 6, 0)), Tv.Text("Find a team", 13)), FindTeam);
        Pills.Children.Add(find);
        _findPill = find;
    }

    private Button? _findPill;
    private bool _skipChanged; // the next change was made by this page and is already on screen

    /// <summary>
    /// A competition dragged to a new place: the buttons are moved where they are and the order saved, without drawing the page again
    /// (which blanked it and brought it back).
    /// </summary>
    private void MoveLeagueInPlace(StackPanel side, IReadOnlyList<(Button Pill, League? League)> pills, IReadOnlyList<League> shown, League moved, int to)
    {
        var order = pills.Where(p => p.League != null).Select(p => p.Pill).OrderBy(b => side.Children.IndexOf(b)).ToList();
        var pill = pills.First(p => p.League == moved).Pill;
        order.Remove(pill);
        var at = Math.Clamp(to, 0, order.Count);
        side.Children.Remove(pill);
        var slot = at < order.Count ? side.Children.IndexOf(order[at]) : side.Children.IndexOf(order[^1]) + 1;
        side.Children.Insert(slot, pill);
        _skipChanged = true;
        _vm!.MoveLeague(shown, moved, to);
        Dispatcher.BeginInvoke(() => _skipChanged = false, System.Windows.Threading.DispatcherPriority.ApplicationIdle); // in case no change followed
        Tv.FocusLater(pill);
    }

    private void Go(string page)
    {
        _page = page;
        foreach (var (key, pill) in _pills) if (key != "sport") Tv.SetSelected(pill, key == page);
        _ = ShowAsync(keepFocus: true);
    }

    /// <summary>Straight to the search box, from any SportsHub page.</summary>
    private void FindTeam()
    {
        _vm!.Sport = "Football";
        _pills["sport"].Content = "Football ▾";
        _teamLeague = null;
        _section = "teams";
        _focusSearch = true;
        Go("settings");
    }

    private void ChooseSport()

    {
        var entries = _vm!.Sports.Select(s => new MenuEntry(s, () =>
        {
            _vm.Sport = s;
            _tableLeague = _teamLeague = null;
            _team = _visit = null;
            if (_page == "team") _page = "home"; // another sport's team page makes no sense now
            foreach (var (key, pill) in _pills) if (key != "sport") Tv.SetSelected(pill, key == _page);
            _pills["sport"].Content = $"{s} ▾";
            _ = ShowAsync(keepFocus: false);
            Tv.FocusLater(_pills["sport"]);
        }, Ticked: s == _vm.Sport)).ToList();
        TvMenu.Show("Sport", entries);
    }

    private async Task ShowAsync(bool keepFocus)
    {
        var ticket = ++_ticket;
        var had = keepFocus && Body.IsKeyboardFocusWithin;
        var focusKey = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
        _wanted = had ? focusKey : null; // for a page drawn before it has finished
        // The home page already on screen stays there while it is brought up to date; wiping it shows "Loading" again.
        var standing = _page == "home" && _homeStack != null && _drawn == HomeKey() && Body.Children.Count > 0;
        if (!standing)
        {
            Body.Children.Clear();
            Body.RowDefinitions.Clear();
            Body.ColumnDefinitions.Clear();
            _hero = null; _heroGame = null; _firstCard = null;
            _homeStack = null; _drawn = null;
            if (!keepFocus) Motion.Pulse(Body);
        }
        switch (_page)
        {
            case "home": await ShowHomeAsync(ticket); break;
            case "team": await ShowTeamAsync(ticket); break;
            case "match": await ShowMatchAsync(ticket); break;
            case "games": await ShowGamesAsync(ticket); break;
            case "standings": await ShowStandingsAsync(ticket); break;
            case "settings": await ShowSettingsAsync(ticket); break;
        }
        // Not if a page drawn early has put the highlight back already: the user may have moved on since.
        if (ticket != _ticket || !had || focusKey == null || Body.IsKeyboardFocusWithin) return;
        _ = Dispatcher.BeginInvoke(() => Tv.Descendant<Button>(Body, b => b.Tag as string == focusKey)?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---- Games ------------------------------------------------------------------------------------------------------

    private async Task ShowGamesAsync(int ticket)
    {
        var vm = _vm!;
        var rows = _later ? new[] { new GridLength(38), new GridLength(1, GridUnitType.Star) }
                          : new[] { new GridLength(38), new GridLength(220), new GridLength(1, GridUnitType.Star) };
        foreach (var h in rows) Body.RowDefinitions.Add(new RowDefinition { Height = h });

        var days = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var d in vm.Days)
        {
            var day = d;
            var pill = Tv.Button("TvPill", d.Label, () => { _later = false; vm.Day = day; _ = ShowAsync(keepFocus: true); });
            pill.Tag = "day" + d.Offset;
            Tv.SetSelected(pill, !_later && d.Offset == vm.Day.Offset);
            days.Children.Add(pill);
        }
        var later = Tv.Button("TvPill", $"Next {UpcomingGames.Days} days", () => { _later = true; _ = ShowAsync(keepFocus: true); });
        later.Tag = "daylater";
        Tv.SetSelected(later, _later);
        days.Children.Add(later);
        if (!_later)
        {
            var shown = vm.GameLeagues;
            if (_gamesLeague != null && !shown.Contains(_gamesLeague)) _gamesLeague = null;
            var pick = Tv.Button("TvPill", (_gamesLeague?.Name ?? "All competitions") + " ▾", () =>
                TvMenu.Show("Competition", shown.Cast<League?>().Prepend(null).Select(l => new MenuEntry(l?.Name ?? "All competitions", () =>
                {
                    _gamesLeague = l;
                    _ = ShowAsync(keepFocus: false);
                }, Ticked: l == _gamesLeague)).ToList()));
            pick.Tag = "gamesleague";
            pick.Margin = new Thickness(16, 0, 0, 0);
            days.Children.Add(pick);
        }
        Body.Children.Add(days);

        if (_later)
        {
            var host = new Grid();
            Grid.SetRow(host, 1);
            Body.Children.Add(host);
            await ShowUpcomingAsync(ticket, host);
            return;
        }

        _hero = new Grid { ClipToBounds = true };
        var heroPanel = Panel(_hero);
        heroPanel.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(heroPanel, 1);
        Body.Children.Add(heroPanel);

        var list = new StackPanel { Margin = new Thickness(11, 6, 11, 6) };
        var games = Panel(Scroll(list));
        Grid.SetRow(games, 2);
        Body.Children.Add(games);

        var loading = Tv.Muted("Loading games…", 13).With(margin: new Thickness(6, 8, 0, 0));
        list.Children.Add(loading);

        var leagues = vm.GameLeagues.Where(l => _gamesLeague == null || l == _gamesLeague).ToList();
        var results = await Task.WhenAll(leagues.Select(vm.GamesForAsync));
        if (ticket != _ticket) return;
        list.Children.Clear();
        for (var i = 0; i < leagues.Count; i++)
        {
            if (results[i].Count == 0) continue;
            var name = (vm.IsFavouriteLeague(leagues[i]) ? "★ " : "") + leagues[i].Name;
            list.Children.Add(Tv.Text(name, 11, FontWeights.Medium).With(margin: new Thickness(4, 2, 0, 2), height: 16));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var g in results[i]) row.Children.Add(Card(g));
            var scroll = Scroll(row, horizontal: true);
            Tv.SidewaysWheel(scroll);
            scroll.Margin = new Thickness(0, 0, 0, 6);
            list.Children.Add(scroll);
        }
        if (_firstCard == null)
        {
            var why = vm.ScoresProblem ?? (vm.OnlyFavourites ? "No games for your favourite teams on this day." : "No games on this day in the competitions shown.");
            list.Children.Add(Tv.Muted(why, 13).With(margin: new Thickness(6, 8, 0, 0)));
            ShowHero(null);
        }
        else ShowHero(results.SelectMany(r => r).First());
    }

    private Button Card(GameItem g)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        void Team(int row, string? logo, string name, string score, bool favourite)
        {
            var badge = new Grid { Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0) };
            badge.Children.Add(LogoImage.For(logo, 32, Stretch.Uniform));
            var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(badge, Dock.Left);
            line.Children.Add(badge);
            line.Children.Add(Tv.Text(name, 12, favourite ? FontWeights.Bold : FontWeights.Normal).With(v: VerticalAlignment.Center));
            Grid.SetRow(line, row);
            grid.Children.Add(line);
            var points = Tv.Text(score, 13, FontWeights.Bold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center);
            Grid.SetRow(points, row); Grid.SetColumn(points, 1);
            grid.Children.Add(points);
        }
        var pre = g.Game.State == GameState.Pre;
        Team(0, g.HomeLogo, g.Home, pre ? "" : g.HomeScore, g.HomeFavourite);
        Team(1, g.AwayLogo, g.Away, pre ? "" : g.AwayScore, g.AwayFavourite);
        var state = pre ? g.Game.Start.LocalDateTime.ToString("HH:mm") : g.IsLive ? g.Game.StatusText : "FT";
        var status = Tv.Text(state, 10, FontWeights.SemiBold, g.IsLive ? "TvAccent" : null).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Right);
        Grid.SetColumn(status, 2); Grid.SetRowSpan(status, 2);
        grid.Children.Add(status);

        var card = Tv.Button("TvBase", grid, () => Press(g));
        card.SetResourceReference(BackgroundProperty, "TvCell");
        Tv.SetRadius(card, new CornerRadius(10));
        card.Width = 217; card.Height = 56; card.Padding = new Thickness(9, 6, 9, 6); card.Margin = new Thickness(0, 0, 6, 0);
        card.VerticalContentAlignment = VerticalAlignment.Stretch;
        card.Tag = "game" + g.Game.Id;
        card.GotKeyboardFocus += (_, _) => ShowHero(g);
        card.MouseRightButtonUp += (_, e) => { e.Handled = true; GameMenu(g); };
        _firstCard ??= card;
        return card;
    }

    private void ShowHero(GameItem? g)
    {
        if (_hero == null) return;
        if (g != _heroGame) Motion.Pulse(_hero);
        _heroGame = g;
        _hero.Children.Clear();
        if (g == null)
        {
            _hero.Children.Add(Tv.Muted("Scores and channels for your competitions.", 13).With(margin: new Thickness(40, 0, 0, 0), v: VerticalAlignment.Center));
            return;
        }
        var vm = _vm!;

        // Large faint badges behind the names.
        void Badge(string? logo, double left)
        {
            var box = new Grid { Width = 130, Height = 150, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(left, 0, 0, 0), Opacity = 0.22 };
            box.Children.Add(LogoImage.For(logo, 260, Stretch.Uniform));
            _hero.Children.Add(box);
        }
        Badge(g.HomeLogo, 44);
        Badge(g.AwayLogo, 414);

        if (vm.IsPlaying(g))
        {
            var preview = new Border { Width = 320, Height = 180, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 16, 0) };
            preview.OpacityMask = new LinearGradientBrush(new GradientStopCollection
            {
                new(Colors.Transparent, 0), new(Colors.Black, 0.25), new(Colors.Black, 0.9), new(Colors.Transparent, 1),
            }, new Point(0, 0), new Point(1, 0));
            preview.Child = new VideoSurface();
            _hero.Children.Add(preview);
            var full = Tv.Button("TvPill", "Watch full screen", vm.ShowPlayer);
            full.Tag = "full";
            full.HorizontalAlignment = HorizontalAlignment.Right; full.VerticalAlignment = VerticalAlignment.Bottom; full.Margin = new Thickness(0, 0, 210, 14);
            _hero.Children.Add(full);
        }

        var text = new StackPanel { Margin = new Thickness(40, 34, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        text.Children.Add(Tv.Muted(g.League, 11));
        var names = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        void Name(string value, bool favourite) => names.Children.Add(Tv.Text(value, favourite ? 21 : 18, favourite ? FontWeights.Bold : FontWeights.Normal).With(v: VerticalAlignment.Center));
        Name(g.Home, g.HomeFavourite);
        var score = g.Game.State == GameState.Pre ? "v" : $"{g.HomeScore} – {g.AwayScore}";
        names.Children.Add(Tv.Text(score, 22, FontWeights.Bold).With(margin: new Thickness(13, 0, 13, 0), v: VerticalAlignment.Center));
        Name(g.Away, g.AwayFavourite);
        text.Children.Add(names);
        text.Children.Add(Tv.Text(g.IsLive ? g.Game.StatusText : g.When, 16, FontWeights.Medium, g.IsLive ? "TvAccent" : "TvMuted").With(margin: new Thickness(0, 6, 0, 0)));

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var streams = Tv.Button("TvPill", g.HasChannels ? "Watch / All streams" : "Options", () => GameMenu(g));
        streams.Tag = "streams";
        actions.Children.Add(streams);
        if (g.ScoreHidden)
        {
            var reveal = Tv.Button("TvPill", "Show score", () => { g.ScoreHidden = false; _ = ShowAsync(keepFocus: true); });
            reveal.Tag = "reveal";
            actions.Children.Add(reveal);
        }
        var on = g.HasChannels ? "On " + g.ChannelsText : g.Broadcasts;
        actions.Children.Add(Tv.Muted(on, 11).With(v: VerticalAlignment.Center, width: 280));
        text.Children.Add(actions);
        if (g.Venue.Length > 0) text.Children.Add(Tv.Muted(g.Venue, 11).With(margin: new Thickness(0, 10, 0, 0)));
        _hero.Children.Add(text);
    }

    /// <summary>A game that has started opens its match screen; one still to come offers what can be done with it.</summary>
    private void Press(GameItem g)
    {
        if (_vm!.HasMatch(g)) OpenMatch(g);
        else GameMenu(g);
    }

    // ---- Match ------------------------------------------------------------------------------------------------------

    private void OpenMatch(GameItem g)
    {
        if (_page != "match") _matchBack = _page;
        _match = g;
        _page = "match";
        _ = ShowAsync(keepFocus: false);
    }

    private void LeaveMatch()
    {
        var id = _match?.Game.Id;
        Go(_matchBack);
        _ = Dispatcher.BeginInvoke(() => Tv.Descendant<Button>(Body, b => (b.Tag as string)?.EndsWith(id ?? "?") == true)?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private async Task ShowMatchAsync(int ticket)
    {
        if (_match is not { } g) return;
        var page = new StackPanel { MaxWidth = 900 };
        page.Children.Add(Tv.Muted(g.League, 11).With(h: HorizontalAlignment.Center));

        var top = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        void Put(UIElement child, int column) { Grid.SetColumn(child, column); top.Children.Add(child); }
        Put(Tv.Text(g.Home, 20, g.HomeFavourite ? FontWeights.Bold : FontWeights.SemiBold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Right), 0);
        _matchScore = Tv.Text($"{g.HomeScore} – {g.AwayScore}", 30, FontWeights.Bold).With(h: HorizontalAlignment.Center);
        Put(_matchScore, 1);
        Put(Tv.Text(g.Away, 20, g.AwayFavourite ? FontWeights.Bold : FontWeights.SemiBold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Left), 2);
        page.Children.Add(top);
        _matchStatus = Tv.Text(g.When, 14, FontWeights.Medium, g.IsLive ? "TvAccent" : "TvMuted").With(h: HorizontalAlignment.Center);
        page.Children.Add(_matchStatus);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 6) };
        Button? first = null;
        Button Action(string label, string tag, Action click)
        {
            var b = Tv.Button("TvPill", label, click);
            b.Tag = tag;
            actions.Children.Add(b);
            first ??= b;
            return b;
        }
        if (g.IsLive && g.HasChannels) Action("Watch", "matchwatch", () => _ = _vm!.WatchCommand.ExecuteAsync(g));
        if (g.ScoreHidden) Action("Show score", "matchreveal", () => { g.ScoreHidden = false; _ = ShowAsync(keepFocus: false); });
        Action("More", "matchmore", () => GameMenu(g));
        Action("Back", "matchback", LeaveMatch);
        page.Children.Add(actions);

        _matchInfo = new StackPanel();
        page.Children.Add(_matchInfo);
        Body.Children.Add(Scroll(page));
        _firstCard = first;
        Tv.FocusLater(first!);
        await FillMatchAsync(ticket);
    }

    /// <summary>The score and lists, read again while the screen stays open; the list is only redrawn when it has changed.</summary>
    private async Task FillMatchAsync(int ticket)
    {
        if (_match is not { } g || _matchInfo is not { } into) return;
        var detail = await _vm!.MatchAsync(g);
        if (ticket != _ticket || _page != "match" || into != _matchInfo) return;
        if (detail == null)
        {
            if (into.Children.Count == 0) into.Children.Add(Tv.Muted(_vm.ScoresProblem ?? "No match details for this game.", 12).With(h: HorizontalAlignment.Center));
            return;
        }
        _matchScore!.Text = g.ScoreHidden ? "– – –" : $"{detail.HomeScore} – {detail.AwayScore}";
        _matchStatus!.Text = detail.State == GameState.Post ? "Full time" : detail.Status;
        var sections = MatchSections.Of(detail, g.ScoreHidden);
        var drawn = string.Join("|", sections.SelectMany(s => s.Rows.Select(r => s.Title + r.Home + r.Middle + r.Away)));
        if (into.Tag as string == drawn) return;
        var had = (Keyboard.FocusedElement as FrameworkElement)?.Tag as string;
        into.Tag = drawn;
        into.Children.Clear();
        if (sections.Count == 0) into.Children.Add(Tv.Muted("Nothing to show yet.", 12).With(h: HorizontalAlignment.Center));
        foreach (var section in sections)
        {
            var rows = new StackPanel();
            rows.Children.Add(Tv.Text(section.Title, 13, FontWeights.SemiBold).With(h: HorizontalAlignment.Center, margin: new Thickness(0, 0, 0, 4)));
            foreach (var row in section.Rows)
            {
                var line = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                void Cell(string text, int column, HorizontalAlignment side, string? brush = null)
                {
                    var t = Tv.Text(text, 12, FontWeights.Normal, brush).With(h: side);
                    t.TextWrapping = TextWrapping.Wrap;
                    Grid.SetColumn(t, column);
                    line.Children.Add(t);
                }
                Cell(row.Home, 0, HorizontalAlignment.Right);
                Cell(row.Middle, 1, HorizontalAlignment.Center, "TvMuted");
                Cell(row.Away, 2, HorizontalAlignment.Left);
                rows.Children.Add(line);
            }
            // A button, so the arrows walk down the page and it scrolls with them.
            var card = Tv.Button("TvBase", rows, () => { });
            card.SetResourceReference(BackgroundProperty, "TvCell");
            Tv.SetRadius(card, new CornerRadius(10));
            card.Padding = new Thickness(14, 10, 14, 10);
            card.Margin = new Thickness(0, 0, 0, 8);
            card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            card.Tag = "match" + section.Title;
            into.Children.Add(card);
        }
        if (had != null) _ = Dispatcher.BeginInvoke(() => Tv.Descendant<Button>(into, b => b.Tag as string == had)?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void GameMenu(GameItem g)
    {
        var vm = _vm!;
        var entries = g.Channels.Take(12).Select(c => new MenuEntry("Watch on " + c.DisplayName, () => _ = vm.WatchChannelCommand.ExecuteAsync(c))).ToList();
        if (vm.HasMatch(g) && _page != "match") entries.Insert(0, new MenuEntry("Match details", () => OpenMatch(g)));
        if (entries.Count == 0 && g.Game.State != GameState.Post) entries.Add(new MenuEntry("None of your channels shows this game"));
        if (g.CanRemind) entries.Add(new MenuEntry("Remind me", () => _ = vm.RemindCommand.ExecuteAsync(g)));
        if (g.ScoreHidden) entries.Add(new MenuEntry("Show score", () => { g.ScoreHidden = false; _ = ShowAsync(keepFocus: true); }));
        var league = EspnClient.Leagues.FirstOrDefault(l => l.Key == g.Game.LeagueKey);
        if (league != null && SportsViewModel.HasTable(league) || g.Game.LeagueKey.StartsWith("soccer/"))
            foreach (var side in new[] { g.Home, g.Away }.Where(t => _page != "team" || t != _visit))
                entries.Add(new MenuEntry("View " + side, () => Visit(side, league)));
        entries.Add(new MenuEntry((g.HomeFavourite ? "Stop following " : "Follow ") + g.Home, () => vm.ToggleTeamCommand.Execute(g.Home)));
        entries.Add(new MenuEntry((g.AwayFavourite ? "Stop following " : "Follow ") + g.Away, () => vm.ToggleTeamCommand.Execute(g.Away)));
        TvMenu.Show($"{g.Home} v {g.Away}", entries);
    }

    // ---- Home ------------------------------------------------------------------------------------------------------

    private static TextBlock Section(string text) => Tv.Text(text, 14, FontWeights.SemiBold).With(margin: new Thickness(4, 12, 0, 6));

    private async Task ShowHomeAsync(int ticket)
    {
        var vm = _vm!;
        if (_homeStack is { } shown)
        {
            var newer = await ReadHomeAsync(shown, saved: false);
            if (ticket == _ticket && newer != null) Redraw(newer);
            return;
        }
        var stack = new StackPanel { Margin = new Thickness(12, 10, 6, 12) };
        var panel = Panel(Scroll(stack));
        panel.Margin = new Thickness(0, 6, 0, 0);
        Body.Children.Add(panel);
        stack.Children.Add(Tv.Muted(vm.Teams.Count == 0 ? "Loading…" : "Loading your team…", 13).With(margin: new Thickness(4, 4, 0, 0)));
        await ShowSavedThenFreshAsync(ticket, saved => ReadHomeAsync(stack, saved));
    }

    private StackPanel? _homeStack;   // the home page as drawn
    private string? _drawn;           // what it was drawn for

    private string HomeKey() => $"{_vm!.Sport}|{_team}|{string.Join(',', _vm.Teams)}|{string.Join(',', _vm.FollowedLeagues.Select(l => l.Key))}|{_vm.SpoilerFree}";

    /// <summary>Gathers the home page and returns what draws it; null when the saved copies hold nothing worth showing.</summary>
    private async Task<Action?> ReadHomeAsync(StackPanel stack, bool saved)
    {
        var vm = _vm!;
        var featured = vm.FeaturedAsync();
        var next = vm.Teams.Count == 0 ? new List<(string Team, GameItem? Game)>() : await vm.NextGamesAsync();
        var mine = next.Where(n => vm.SportOf(n.Team, n.Game) == vm.Sport).ToList(); // the chosen sport only
        var games = await featured;

        if (mine.Count == 0)
            return saved && games.Count == 0 ? null : () =>
            {
                stack.Children.Clear();
                var choose = Tv.Button("TvPill", "Choose your team", () => { _section = "teams"; Go("settings"); });
                choose.HorizontalAlignment = HorizontalAlignment.Left;
                choose.Tag = "choose";
                _firstCard = choose;
                var any = vm.Teams.Count > 0;
                stack.Children.Add(Tv.Text(any ? $"No team followed in {vm.Sport}" : "Make this your home page", 18, FontWeights.Bold).With(margin: new Thickness(4, 4, 0, 4)));
                stack.Children.Add(Tv.Muted("Follow a team to see its next game, form and league table here.", 12).With(margin: new Thickness(4, 0, 0, 10)));
                stack.Children.Add(choose);
                AddFeatured(stack, games);
                _homeStack = stack; _drawn = HomeKey();
            };

        // The team playing soonest, unless another has been picked.
        var team = _team != null && mine.Any(n => n.Team == _team) ? _team
            : mine.OrderBy(n => n.Game?.Game.Start ?? DateTimeOffset.MaxValue).First().Team;
        var game = mine.First(n => n.Team == team).Game;
        var page = await vm.TeamPageAsync(team, game);
        if (saved && page.League == null && game == null) return null;

        return () =>
        {
            if (!saved) _team = team;
            _homeLeague = page.League;
            stack.Children.Clear();
            if (mine.Count > 1)
            {
                var chips = new WrapPanel();
                foreach (var (name, _) in mine)
                {
                    var chosen = name;
                    var chip = Tv.Button("TvPill", chosen, () => { _team = chosen; _ = ShowAsync(keepFocus: true); }, new Thickness(0, 0, 6, 8));
                    chip.Tag = "chip" + chosen;
                    Tv.SetSelected(chip, chosen == team);
                    chips.Children.Add(chip);
                }
                stack.Children.Add(chips);
            }
            AddFeatured(TeamBody(stack, page, game), games);
            _homeStack = stack; _drawn = HomeKey();
        };
    }

    // ---- Drawn at once, then refreshed --------------------------------------------------------------------------

    private string? _wanted; // the button the highlight should go back to

    /// <summary>Draws what was received last time straight away, then again with what the score service says now.</summary>
    private async Task ShowSavedThenFreshAsync(int ticket, Func<bool, Task<Action?>> read)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Action? old;
        using (_vm!.ServeSaved()) old = await read(true);
        if (ticket != _ticket) return;
        var drawn = -1L;
        if (old != null) { Redraw(old); drawn = clock.ElapsedMilliseconds; }

        var fresh = await read(false);
        if (ticket != _ticket || fresh == null) return;
        Redraw(fresh);
        Serilog.Log.Information("SportsHub: saved copy after {Saved} ms, fresh after {Fresh} ms (-1: nothing saved)", drawn, clock.ElapsedMilliseconds);
    }

    /// <summary>A redraw replaces every button, so the highlight is put back on the one it was on.</summary>
    private void Redraw(Action draw)
    {
        var within = Body.IsKeyboardFocusWithin;
        var at = within ? Buttons(Body).ToList().IndexOf((Button)Keyboard.FocusedElement) : -1;
        var tag = within ? (Keyboard.FocusedElement as FrameworkElement)?.Tag as string : _wanted;
        _wanted = null;
        draw();
        if (!within && tag == null) return;
        _ = Dispatcher.BeginInvoke(() =>
        {
            var all = Buttons(Body).ToList();
            var again = all.FirstOrDefault(b => tag != null && b.Tag as string == tag) ?? all.ElementAtOrDefault(at) ?? _firstCard;
            again?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button b) yield return b;
            foreach (var inner in Buttons(child)) yield return inner;
        }
    }

    // ---- Any team's page ------------------------------------------------------------------------------------------

    private void Visit(string team, League? from)
    {
        if (_page != "team") _back = _page;
        _visit = team;
        _visitFrom = from;
        Go("team");
    }

    private void LeaveTeam()
    {
        Go(_back);
        if (_pills.TryGetValue(_back, out var pill)) Tv.FocusLater(pill);
    }

    private async Task ShowTeamAsync(int ticket)
    {
        var vm = _vm!;
        var team = _visit!;
        var stack = new StackPanel { Margin = new Thickness(12, 10, 6, 12) };
        var panel = Panel(Scroll(stack));
        panel.Margin = new Thickness(0, 6, 0, 0);
        Body.Children.Add(panel);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var back = Tv.Button("TvPill", "‹ Back", LeaveTeam);
        back.Tag = "back";
        var follow = Tv.Button("TvPill", vm.IsFavouriteTeam(team) ? "★ Following" : "☆ Follow", () => vm.ToggleTeamCommand.Execute(team));
        follow.Tag = "follow";
        buttons.Children.Add(back);
        buttons.Children.Add(follow);
        stack.Children.Add(buttons);
        _firstCard = follow;
        stack.Children.Add(Tv.Muted($"Loading {team}…", 13).With(margin: new Thickness(4, 4, 0, 0)));
        follow.Focus();

        await ShowSavedThenFreshAsync(ticket, async saved =>
        {
            var game = (await vm.NextGamesAsync(new[] { team })).FirstOrDefault().Game;
            var page = await vm.TeamPageAsync(team, game, _visitFrom);
            if (saved && page.League == null && game == null) return null;
            return () =>
            {
                while (stack.Children.Count > 1) stack.Children.RemoveAt(1); // all but Back and Follow
                TeamBody(stack, page, game);
                _firstCard = follow;
            };
        });
    }

    /// <summary>Header, next game, fixtures, results and table. Returns the space under the next game.</summary>
    private StackPanel TeamBody(StackPanel stack, TeamPage page, GameItem? game)
    {
        var vm = _vm!;
        stack.Children.Add(TeamHeader(page));

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition());
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        var left = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        var right = new StackPanel();
        Grid.SetColumn(right, 1);
        columns.Children.Add(left);
        columns.Children.Add(right);
        stack.Children.Add(columns);

        left.Children.Add(Section(game?.IsLive == true ? "Playing now" : "Next game"));
        if (game == null) left.Children.Add(Tv.Muted(vm.ScoresProblem ?? "No game found in the next three months.", 12).With(margin: new Thickness(4, 0, 0, 0)));
        else
        {
            var card = NextCard(game);
            _firstCard = card;
            left.Children.Add(card);
        }
        var soon = new StackPanel();
        left.Children.Add(soon);
        if (page.Upcoming.Count > 0)
        {
            left.Children.Add(Section("Coming up"));
            foreach (var g in page.Upcoming) left.Children.Add(FixtureRow(g, g.Game.Start.LocalDateTime.ToString("ddd d MMM"), detail: false));
        }
        if (page.Results.Count > 0)
        {
            left.Children.Add(Section("Recent results"));
            foreach (var g in page.Results) left.Children.Add(FixtureRow(g, g.Game.Start.LocalDateTime.ToString("ddd d MMM"), detail: false));
        }

        if (page.League != null)
        {
            right.Children.Add(Section(page.League.Name));
            right.Children.Add(Table(page.Table, page.Team, compact: true, page.League));
        }
        return soon;
    }

    private void AddFeatured(StackPanel into, List<GameItem> games)
    {
        if (games.Count == 0) return;
        into.Children.Add(Section("Featured games"));
        foreach (var day in games.GroupBy(g => g.Game.Start.LocalDateTime.Date))
        {
            into.Children.Add(Tv.Muted(DayName(day.Key), 11).With(margin: new Thickness(4, 2, 0, 4)));
            foreach (var g in day) into.Children.Add(FixtureRow(g, g.IsLive ? g.Game.StatusText : g.Game.Start.LocalDateTime.ToString("HH:mm"), detail: true));
        }
    }

    /// <summary>Badge, name, where the team stands and how it has been playing.</summary>
    private Border TeamHeader(TeamPage page)
    {
        var vm = _vm!;
        var row = page.Row;
        var dock = new DockPanel();

        var badge = new Grid { Width = 64, Height = 64, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.Children.Add(LogoImage.For(row?.Logo, 140, Stretch.Uniform));
        DockPanel.SetDock(badge, Dock.Left);
        dock.Children.Add(badge);

        var tiles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        void Tile(string value, string label) => tiles.Children.Add(Tv.Column(
            Tv.Text(value, 18, FontWeights.Bold).With(h: HorizontalAlignment.Center),
            Tv.Muted(label, 10).With(h: HorizontalAlignment.Center)).With(margin: new Thickness(10, 0, 4, 0)));
        if (row != null)
        {
            Tile(Ordinal(row.Rank), "Position");
            Tile(row.Points, "Points");
            Tile($"{row.Won}-{row.Drawn}-{row.Lost}", "W-D-L");
            if (page.Info.Stat("pointsFor") + page.Info.Stat("pointsAgainst") > 0) Tile($"{page.Info.Stat("pointsFor")}:{page.Info.Stat("pointsAgainst")}", "Goals");
            if (row.GoalDiff.Length > 0) Tile(row.GoalDiff, "Difference");
        }
        DockPanel.SetDock(tiles, Dock.Right);
        dock.Children.Add(tiles);

        var about = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        about.Children.Add(Tv.Text(page.Team, 22, FontWeights.Bold));
        var summary = string.Join(" · ", new[] { page.Info.Summary, TableGap.Describe(page.Table, page.Team) }.Where(s => s.Length > 0));
        if (summary.Length > 0) about.Children.Add(Tv.Text(summary, 12, opacity: 0.8).With(margin: new Thickness(0, 2, 0, 0)));
        if (page.Info.Stats.ContainsKey("homeWins"))
            about.Children.Add(Tv.Muted($"Home W{page.Info.Stat("homeWins")} D{page.Info.Stat("homeTies")} L{page.Info.Stat("homeLosses")}   ·   " +
                $"Away W{page.Info.Stat("awayWins")} D{page.Info.Stat("awayTies")} L{page.Info.Stat("awayLosses")}", 11).With(margin: new Thickness(0, 2, 0, 0)));
        if (page.Form.Length > 0 && !vm.SpoilerFree)
        {
            var form = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            foreach (var result in page.Form)
            {
                var letter = Tv.Text(result.ToString(), 10, FontWeights.Bold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center);
                letter.Foreground = Brushes.White;
                form.Children.Add(new Border
                {
                    Width = 18, Height = 18, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 4, 0), Child = letter,
                    Background = new SolidColorBrush(result == 'W' ? Color.FromRgb(0x16, 0x9B, 0x4A) : result == 'L' ? Color.FromRgb(0xD0, 0x3B, 0x3B) : Color.FromRgb(0x77, 0x77, 0x88)),
                });
            }
            about.Children.Add(form);
        }
        dock.Children.Add(about);

        var header = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 6, 0), Child = dock };
        header.SetResourceReference(Border.BackgroundProperty, "TvCell");
        return header;
    }

    private static string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    /// <summary>One fixture or result on a line.</summary>
    private Button FixtureRow(GameItem g, string when, bool detail)
    {
        var grid = new Grid();
        // The empty last column is as wide as the time, so the match sits in the middle of the row.
        foreach (var width in new[] { 74.0, 0, 22, 46, 22, 0, 74 })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width > 0 ? new GridLength(width) : new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Put(UIElement e, int column, int line = 0) { Grid.SetColumn(e, column); Grid.SetRow(e, line); grid.Children.Add(e); }
        void Badge(string? logo, int column)
        {
            var box = new Grid { Width = 16, Height = 16 };
            box.Children.Add(LogoImage.For(logo, 40, Stretch.Uniform));
            Put(box, column);
        }
        Put(Tv.Text(when, 11, brush: g.IsLive ? "TvAccent" : null, opacity: 0.8).With(v: VerticalAlignment.Center), 0);
        Put(Tv.Text(g.Home, 12, g.HomeFavourite ? FontWeights.Bold : FontWeights.Normal).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Right, margin: new Thickness(0, 0, 6, 0)), 1);
        Badge(g.HomeLogo, 2);
        Put(Tv.Text(g.Game.State == GameState.Pre ? "v" : $"{g.HomeScore} – {g.AwayScore}", 12, FontWeights.Bold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center), 3);
        Badge(g.AwayLogo, 4);
        Put(Tv.Text(g.Away, 12, g.AwayFavourite ? FontWeights.Bold : FontWeights.Normal).With(v: VerticalAlignment.Center, margin: new Thickness(6, 0, 0, 0)), 5);
        if (detail)
        {
            var on = g.HasChannels ? (g.ChannelsAreGuesses ? "Possibly on " : "On ") + g.ChannelsText : "";
            var under = Tv.Text(string.Join(" · ", new[] { g.League, on }.Where(s => s.Length > 0)), 10, opacity: 0.65).With(margin: new Thickness(0, 2, 0, 0), h: HorizontalAlignment.Center);
            Grid.SetColumnSpan(under, 7);
            Put(under, 0, 1);
        }

        var button = Tv.Button("TvBase", grid, () => Press(g));
        button.SetResourceReference(BackgroundProperty, "TvCell");
        Tv.SetRadius(button, new CornerRadius(8));
        button.Padding = new Thickness(10, 6, 10, 6); button.Margin = new Thickness(0, 0, 0, 4);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Tag = "fixture" + g.Game.Id + (g.IsLive ? "live" : when);
        button.MouseRightButtonUp += (_, e) => { e.Handled = true; GameMenu(g); };
        return button;
    }

    // ---- Tables ----------------------------------------------------------------------------------------------------

    /// <summary>A league table with its promotion and relegation places marked. Compact leaves out W, D and L.</summary>
    private StackPanel Table(IReadOnlyList<StandingRow> rows, string? highlight, bool compact, League? league)
    {
        var vm = _vm!;
        var table = new StackPanel();
        var numbers = compact ? new[] { "P", "GD", "Pts" } : new[] { "P", "W", "D", "L", "GD", "Pts" };
        // Leagues without points are ranked on the share of games won.
        if (rows.Count > 0 && rows[0].Points.Contains('.')) numbers[^1] = "Win%";

        Grid Line(string rank, Brush? zone, UIElement? badge, string team, FontWeight weight, string[] cells)
        {
            var g = new Grid { Height = compact ? 22 : 26 };
            foreach (var width in new[] { 26.0, 5, 24, 0 }.Concat(cells.Select(_ => compact ? 32.0 : 40.0)))
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = width > 0 ? new GridLength(width) : new GridLength(1, GridUnitType.Star) });
            void Put(UIElement e, int column) { Grid.SetColumn(e, column); g.Children.Add(e); }
            Put(Tv.Text(rank, 11).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center), 0);
            if (zone != null) Put(new Border { Width = 3, Background = zone, Margin = new Thickness(0, 3, 0, 3), CornerRadius = new CornerRadius(2) }, 1);
            if (badge != null) Put(badge, 2);
            Put(Tv.Text(team, compact ? 11 : 12, weight).With(v: VerticalAlignment.Center), 3);
            for (var i = 0; i < cells.Length; i++)
                Put(Tv.Text(cells[i], 11, i == cells.Length - 1 ? FontWeights.Bold : weight).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center), 4 + i);
            return g;
        }

        var header = Line("#", null, null, "", FontWeights.Normal, numbers);
        header.Opacity = 0.65;
        header.Margin = new Thickness(6, 0, 6, 0);
        table.Children.Add(header);
        var group = "";
        foreach (var r in rows)
        {
            if (r.Group != group && rows.Any(x => x.Group != rows[0].Group)) table.Children.Add(Tv.Muted(r.Group, 11).With(margin: new Thickness(8, 6, 0, 2)));
            group = r.Group;
            var badge = new Grid { Width = 14, Height = 14 };
            badge.Children.Add(LogoImage.For(r.Logo, 36, Stretch.Uniform));
            var cells = compact
                ? new[] { r.Played.ToString(), r.GoalDiff, r.Points }
                : new[] { r.Played.ToString(), r.Won.ToString(), r.Drawn.ToString(), r.Lost.ToString(), r.GoalDiff, r.Points };
            var line = Line(r.Rank.ToString(), Zone(r), badge, r.Team, r.Team == highlight ? FontWeights.Bold : FontWeights.Normal, cells);
            var fill = r.Team == highlight || highlight == null && vm.IsFavouriteTeam(r.Team) ? "TvTrack" : "TvWashFaint";
            var button = Tv.Button("TvBase", line, () => Visit(r.Team, league));
            button.SetResourceReference(Control.BackgroundProperty, fill);
            button.Padding = new Thickness(6, 0, 6, 0); button.Margin = new Thickness(0, 0, 0, compact ? 2 : 3);
            Tv.SetRadius(button, new CornerRadius(6));
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Tag = "row" + r.Team;
            table.Children.Add(button);
        }

        // What the coloured marks mean.
        var key = new WrapPanel { Margin = new Thickness(6, 6, 0, 0) };
        foreach (var r in rows.Where(r => r.ZoneColour.Length > 0).DistinctBy(r => r.ZoneColour))
        {
            if (Zone(r) is not { } colour) continue;
            key.Children.Add(Tv.Row(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Background = colour, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center },
                Tv.Muted(r.Zone, 10)).With(margin: new Thickness(0, 0, 12, 4)));
        }
        table.Children.Add(key);
        return table;
    }

    private static Brush? Zone(StandingRow r)
    {
        if (r.ZoneColour.Length == 0) return null;
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(r.ZoneColour)); }
        catch (FormatException) { return null; }
    }

    private Button NextCard(GameItem g)
    {
        var content = new DockPanel();
        var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        foreach (var logo in new[] { g.HomeLogo, g.AwayLogo })
        {
            var box = new Grid { Width = 46, Height = 46, Margin = new Thickness(0, 0, 8, 0) };
            box.Children.Add(LogoImage.For(logo, 100, Stretch.Uniform));
            badges.Children.Add(box);
        }
        DockPanel.SetDock(badges, Dock.Left);
        content.Children.Add(badges);

        var when = g.IsLive ? "Live now · " + g.Game.StatusText : $"{NextGames.Countdown(g.Game.Start, DateTimeOffset.Now)} · {g.When}";
        var on = g.HasChannels ? (g.ChannelsAreGuesses ? "Possibly on " : "On ") + g.ChannelsText : "No channel found yet";
        content.Children.Add(Tv.Column(
            Tv.Text($"{g.Home} v {g.Away}", 17, FontWeights.Bold),
            Tv.Text(when, 13, FontWeights.Medium, g.IsLive ? "TvAccent" : null).With(margin: new Thickness(0, 4, 0, 0)),
            Tv.Text(string.Join(" · ", new[] { g.League, g.Venue }.Where(s => s.Length > 0)), 11, opacity: 0.75).With(margin: new Thickness(0, 4, 0, 0)),
            Tv.Text(on, 11, opacity: 0.75).With(margin: new Thickness(0, 3, 0, 0))));

        var card = Tv.Button("TvBase", content, () => Press(g));
        card.SetResourceReference(BackgroundProperty, "TvCell");
        Tv.SetRadius(card, new CornerRadius(12));
        card.Padding = new Thickness(16, 12, 16, 12); card.Margin = new Thickness(0, 0, 6, 8);
        card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        card.Tag = "next" + g.Game.Id;
        card.MouseRightButtonUp += (_, e) => { e.Handled = true; GameMenu(g); };
        return card;
    }

    // ---- Settings ----------------------------------------------------------------------------------------------------

    private async Task ShowSettingsAsync(int ticket)
    {
        Body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
        Body.RowDefinitions.Add(new RowDefinition());
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var (key, label) in new[] { ("teams", "My teams"), ("leagues", "My competitions"), ("options", "Options") })
        {
            var tab = Tv.Button("TvPill", label, () => { _section = key; _ = ShowAsync(keepFocus: true); });
            tab.Tag = "section" + key;
            Tv.SetSelected(tab, key == _section);
            tabs.Children.Add(tab);
        }
        Body.Children.Add(tabs);
        var host = new Grid();
        Grid.SetRow(host, 1);
        Body.Children.Add(host);
        if (_section == "leagues") ShowLeagues(host);
        else if (_section == "options") ShowOptions(host);
        else await ShowTeamsAsync(host, ticket);
    }

    // ---- Favourite competitions and options ------------------------------------------------------------------------

    private static Button SwitchRow(string label, bool on, Action click, string tag)
    {
        var row = new DockPanel();
        var sw = Tv.Switch(on);
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(sw);
        row.Children.Add(Tv.Text(label, 13).With(v: VerticalAlignment.Center));
        var button = Tv.Button("TvBase", row, click);
        button.SetResourceReference(BackgroundProperty, "TvCell");
        Tv.SetRadius(button, new CornerRadius(10));
        button.Height = 40; button.Padding = new Thickness(12, 0, 12, 0); button.Margin = new Thickness(0, 0, 6, 6);
        button.Tag = tag;
        return button;
    }

    private void ShowLeagues(Grid host)
    {
        var vm = _vm!;
        var stack = new StackPanel { Margin = new Thickness(12, 10, 6, 10) };
        foreach (var sport in vm.Sports.OrderBy(s => s == vm.Sport ? 0 : 1))
        {
            stack.Children.Add(Tv.Text(sport, 14, FontWeights.Bold).With(margin: new Thickness(0, 4, 0, 6)));
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            foreach (var l in EspnClient.Leagues.Where(l => l.Sport == sport))
                grid.Children.Add(SwitchRow(l.Name, vm.IsFavouriteLeague(l), () => vm.ToggleFavouriteLeagueCommand.Execute(l), "league" + l.Key));
            stack.Children.Add(grid);
        }
        var panel = Panel(Scroll(stack));
        panel.Margin = new Thickness(0, 6, 0, 0);
        host.Children.Add(panel);
    }

    private void ShowOptions(Grid host)
    {
        var vm = _vm!;
        var stack = new StackPanel { Margin = new Thickness(12, 12, 6, 12), Width = 460, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(SwitchRow("Hide scores until asked (spoiler-free)", vm.SpoilerFree, () => vm.SpoilerFree = !vm.SpoilerFree, "spoiler"));
        stack.Children.Add(SwitchRow("Only show my teams' games", vm.OnlyFavourites, () => { vm.OnlyFavourites = !vm.OnlyFavourites; _ = ShowAsync(keepFocus: true); }, "only"));
        stack.Children.Add(SwitchRow("Remind me before my teams play", vm.SportsReminders, () => vm.SportsReminders = !vm.SportsReminders, "remind"));
        stack.Children.Add(Tv.Muted("How long before a game starts", 12).With(margin: new Thickness(2, 8, 0, 6)));
        var leads = new WrapPanel();
        foreach (var minutes in new[] { 5, 10, 15, 30, 60 })
        {
            var choice = minutes;
            var pill = Tv.Button("TvPill", $"{choice} min", () => { vm.SportsReminderMinutes = choice; _ = ShowAsync(keepFocus: true); }, new Thickness(0, 0, 6, 6));
            pill.Tag = "lead" + choice;
            Tv.SetSelected(pill, choice == vm.SportsReminderMinutes);
            leads.Children.Add(pill);
        }
        stack.Children.Add(leads);
        var panel = Panel(stack);
        panel.Margin = new Thickness(0, 6, 0, 0);
        host.Children.Add(panel);
    }

    // ---- Favourite teams --------------------------------------------------------------------------------------------

    private async Task ShowTeamsAsync(Grid host, int ticket)
    {
        var vm = _vm!;
        var leagues = vm.Leagues;
        _teamLeague ??= leagues.FirstOrDefault();
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(223) });
        host.ColumnDefinitions.Add(new ColumnDefinition());

        var side = new StackPanel { Margin = new Thickness(8) };
        foreach (var l in leagues)
        {
            var league = l;
            var pill = Tv.Button("TvPill", l.Name, () => { _teamLeague = league; _ = ShowAsync(keepFocus: true); }, new Thickness(0, 0, 0, 5));
            pill.Tag = "side" + l.Key;
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            Tv.SetSelected(pill, l == _teamLeague);
            side.Children.Add(pill);
        }
        var sidePanel = Panel(Scroll(side));
        sidePanel.Margin = new Thickness(0, 6, 14, 0);
        host.Children.Add(sidePanel);

        var main = new StackPanel { Margin = new Thickness(12, 12, 6, 12) };
        var mainPanel = Panel(Scroll(main));
        mainPanel.Margin = new Thickness(0, 6, 0, 0);
        Grid.SetColumn(mainPanel, 1);
        host.Children.Add(mainPanel);

        var search = vm.Sport == "Football" ? AddTeamSearch(main) : null;
        main.Children.Add(Tv.Text("Your teams (select one to remove it)", 13, FontWeights.Medium));
        var mine = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
        foreach (var t in vm.Teams)
        {
            var team = t;
            var chip = Tv.Button("TvPill", "★ " + t, () => vm.ToggleTeamCommand.Execute(team), new Thickness(0, 0, 6, 6));
            chip.Tag = "mine" + t;
            mine.Children.Add(chip);
        }
        if (vm.Teams.Count == 0) mine.Children.Add(Tv.Muted("None yet", 12));
        main.Children.Add(mine);
        var note = Tv.Muted("Loading teams…", 12);
        main.Children.Add(note);

        var searched = search?.Invoke() ?? Task.CompletedTask; // results for what was already typed, if anything
        if (_teamLeague == null) return;
        var rows = await vm.StandingsForAsync(_teamLeague);
        await searched;
        if (ticket != _ticket) return;
        main.Children.Remove(note);
        if (rows.Count == 0)
        {
            main.Children.Add(Tv.Muted("No team list for this competition. Follow a team from one of its games instead.", 12));
            return;
        }
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (var r in rows.OrderBy(r => r.Team))
            grid.Children.Add(TeamCell(r.Team, r.Logo, null, "team" + r.Team, () => vm.ToggleTeamCommand.Execute(r.Team)));
        main.Children.Add(grid);
    }

    /// <summary>One club with its badge and a star showing whether it is followed.</summary>
    private Button TeamCell(string team, string? logo, string? where, string tag, Action click)
    {
            var r = (Team: team, Logo: logo);
            var content = new DockPanel();
            var badge = new Grid { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) };
            badge.Children.Add(LogoImage.For(r.Logo, 40, Stretch.Uniform));
            DockPanel.SetDock(badge, Dock.Left);
            content.Children.Add(badge);
            var followed = _vm!.IsFavouriteTeam(r.Team);
            var star = Tv.Text(followed ? "★" : "☆", 14, brush: followed ? "TvAccent" : null, opacity: followed ? 1 : 0.65).With(v: VerticalAlignment.Center);   // an empty star follows the highlight
            DockPanel.SetDock(star, Dock.Right);
            content.Children.Add(star);
            var name = Tv.Text(r.Team, 12);
            content.Children.Add((where == null ? (FrameworkElement)name : Tv.Column(name, Tv.Muted(where, 10))).With(v: VerticalAlignment.Center));
            var button = Tv.Button("TvBase", content, click);
            button.SetResourceReference(BackgroundProperty, "TvCell");
            Tv.SetRadius(button, new CornerRadius(8));
            button.Height = where == null ? 32 : 42; button.Padding = new Thickness(10, 0, 10, 0); button.Margin = new Thickness(0, 0, 6, 4);
            button.Tag = tag;
            return button;
    }

    /// <summary>The box for finding any football club, with its results under it. Returns the search, to run again.</summary>
    private Func<Task> AddTeamSearch(Panel into)
    {
        var vm = _vm!;
        into.Children.Add(Tv.Text("Find any football club", 13, FontWeights.Medium));
        var box = new TextBox { Text = _teamQuery, Tag = "teamsearch", Width = 360, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 8) };
        box.SetResourceReference(StyleProperty, "TvField");
        var found = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        var none = Tv.Muted("", 12);
        none.Visibility = Visibility.Collapsed;
        none.Margin = new Thickness(2, 0, 0, 0);
        into.Children.Add(box);
        into.Children.Add(found);
        into.Children.Add(none);
        into.Children.Add(new Border { Height = 12 });

        async Task Search()
        {
            var query = _teamQuery.Trim();
            var mine = ++_searchTicket;
            var hits = query.Length < 2 ? new List<TeamHit>() : await vm.SearchTeamsAsync(query);
            if (mine != _searchTicket) return; // more has been typed since
            found.Children.Clear();
            foreach (var hit in hits)
                found.Children.Add(TeamCell(hit.Name, hit.Logo, hit.Competition, "found" + hit.Id, () => vm.ToggleFound(hit)));
            none.Text = query.Length >= 2 && hits.Count == 0 ? vm.ScoresProblem ?? "No football club found by that name." : "";
            none.Visibility = none.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // Searched once the typing pauses, not on every letter.
        box.TextChanged += (_, _) => { _teamQuery = box.Text; _search = Search; _typing.Stop(); _typing.Start(); };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _typing.Stop(); _ = Search(); } };
        if (_focusSearch) { _focusSearch = false; Tv.FocusLater(box); }
        return Search;
    }

    // ---- Next two weeks (a choice on the Games page) ---------------------------------------------------------------

    private async Task ShowUpcomingAsync(int ticket, Grid host)
    {
        var vm = _vm!;
        var followed = vm.FollowedLeagues.Where(l => l.Sport == vm.Sport).ToList();
        if (followed.Count == 0)
        {
            var choose = Tv.Button("TvPill", "Choose competitions", () => { _section = "leagues"; Go("settings"); });
            choose.HorizontalAlignment = HorizontalAlignment.Left;
            choose.Tag = "choose";
            _firstCard = choose;
            var ask = Panel(Tv.Column(Tv.Muted($"Favourite a competition in {vm.Sport} to see its fixtures here.", 13).With(margin: new Thickness(0, 0, 0, 10)), choose)
                .With(margin: new Thickness(16)));
            ask.Margin = new Thickness(0, 6, 0, 0);
            host.Children.Add(ask);
            return;
        }
        if (_upcomingLeague != null && !followed.Contains(_upcomingLeague)) _upcomingLeague = null;
        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        host.ColumnDefinitions.Add(new ColumnDefinition());

        var side = new StackPanel { Margin = new Thickness(8) };
        var pills = new List<(Button, League?)>();
        Func<Task> reload = () => Task.CompletedTask;
        foreach (var l in followed.Cast<League?>().Prepend(null))
        {
            var league = l;
            // Another competition: only the fixtures change. The list beside them stays, and so do the old fixtures until the new ones are ready.
            var pill = Tv.Button("TvPill", l?.Name ?? "All favourites", () =>
            {
                _upcomingLeague = league;
                foreach (var (p, pl) in pills) Tv.SetSelected(p, pl == league);
                _ = reload();
            }, new Thickness(0, 0, 0, 5));
            pill.Tag = "upcoming" + l?.Key;
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            Tv.SetSelected(pill, l == _upcomingLeague);
            side.Children.Add(pill);
            pills.Add((pill, l));
        }
        PillReorder.Attach(side, pills, (moved, to) => MoveLeagueInPlace(side, pills, followed, moved, to));
        side.Children.Add(ReorderHint());
        var sidePanel = Panel(Scroll(side));
        sidePanel.Margin = new Thickness(0, 6, 14, 0);
        host.Children.Add(sidePanel);

        var main = new StackPanel { Margin = new Thickness(12, 4, 6, 10) };
        var panel = Panel(Scroll(main));
        panel.Margin = new Thickness(0, 6, 0, 0);
        Grid.SetColumn(panel, 1);
        host.Children.Add(panel);
        var note = Tv.Muted("Loading fixtures…", 12).With(margin: new Thickness(4, 8, 0, 0));
        main.Children.Add(note);

        // What was received last time is drawn at once; the channels and the newest scores follow when they are found.
        reload = () => LoadFixtures(++_ticket);
        await LoadFixtures(ticket);

        Task LoadFixtures(int t) => ShowSavedThenFreshAsync(t, async saved =>
        {
            var games = await vm.UpcomingAsync(_upcomingLeague == null ? followed : new[] { _upcomingLeague });
            if (games.Count == 0)
            {
                if (saved) return null; // nothing saved yet: keep "Loading fixtures…"
                var why = vm.ScoresProblem ?? "Nothing is due in the next two weeks.";
                return () => { main.Children.Clear(); main.Children.Add(Tv.Muted(why, 12).With(margin: new Thickness(4, 8, 0, 0))); };
            }
            return () =>
            {
                main.Children.Clear();
                foreach (var day in games.GroupBy(g => g.Game.Start.LocalDateTime.Date))
                {
                    main.Children.Add(Section(DayName(day.Key)));
                    foreach (var g in day) main.Children.Add(FixtureRow(g, g.IsLive ? g.Game.StatusText : g.Game.Start.LocalDateTime.ToString("HH:mm"), detail: true));
                }
            };
        });
    }

    private static TextBlock ReorderHint()
    {
        var hint = Tv.Muted("Drag to reorder, or press Ctrl+↑ / Ctrl+↓", 11);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(4, 10, 0, 0);
        return hint;
    }

    private static string DayName(DateTime day) =>
        day == DateTime.Today ? "Today" : day == DateTime.Today.AddDays(1) ? "Tomorrow" : day.ToString("dddd d MMMM");

    // ---- Standings ---------------------------------------------------------------------------------------------------

    private async Task ShowStandingsAsync(int ticket)
    {
        var vm = _vm!;
        // The followed team's own league is on the home page, so it goes last here.
        // Unless the person has put them in an order of their own, which then stands.
        var leagues = vm.Leagues.Where(SportsViewModel.HasTable).OrderBy(l => !vm.HasLeagueOrder && l == _homeLeague ? 1 : 0).ToList();
        if (_tableLeague == null || !leagues.Contains(_tableLeague)) _tableLeague = leagues.FirstOrDefault();
        if (_tableLeague == null)
        {
            Body.Children.Add(Panel(Tv.Muted("This sport has no league table.", 13).With(margin: new Thickness(16))));
            return;
        }
        Body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        Body.ColumnDefinitions.Add(new ColumnDefinition());

        var side = new StackPanel { Margin = new Thickness(8) };
        var pills = new List<(Button, League?)>();
        Func<Task> reload = () => Task.CompletedTask;
        foreach (var l in leagues)
        {
            var league = l;
            var pill = Tv.Button("TvPill", l.Name, () =>
            {
                // Only the table changes: the list stays, and the old table stays until the new one is ready.
                _tableLeague = league;
                foreach (var (p, pl) in pills) Tv.SetSelected(p, pl == league);
                _ = reload();
            }, new Thickness(0, 0, 0, 5));
            pill.Tag = "table" + l.Key;
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            Tv.SetSelected(pill, l == _tableLeague);
            side.Children.Add(pill);
            pills.Add((pill, l));
        }
        PillReorder.Attach(side, pills, (moved, to) => MoveLeagueInPlace(side, pills, leagues, moved, to));
        side.Children.Add(ReorderHint());
        var sidePanel = Panel(Scroll(side));
        sidePanel.Margin = new Thickness(0, 6, 14, 0);
        Body.Children.Add(sidePanel);

        var main = new StackPanel { Margin = new Thickness(12, 10, 6, 10) };
        var panel = Panel(Scroll(main));
        panel.Margin = new Thickness(0, 6, 0, 0);
        Grid.SetColumn(panel, 1);
        Body.Children.Add(panel);
        var note = Tv.Muted("Loading table…", 12);
        main.Children.Add(note);

        reload = () => LoadTable(++_ticket);
        await LoadTable(ticket);

        async Task LoadTable(int t)
        {
            var shown = _tableLeague;
            var rows = await vm.StandingsForAsync(shown);
            if (t != _ticket) return;
            main.Children.Clear();
            if (rows.Count == 0) main.Children.Add(Tv.Muted("No table for this competition, or the score service could not be reached.", 12));
            else main.Children.Add(Table(rows, highlight: null, compact: false, shown));
        }
    }

    // ---- Keys ---------------------------------------------------------------------------------------------------------

    public bool HandleKey(Key key, ModifierKeys mods)
    {
        // The sport picker stands apart at the far end of the tabs' row, which the arrows do not cross by themselves.
        if (key == Key.Right && _findPill?.IsKeyboardFocused == true) { _pills["sport"].Focus(); return true; }
        if (key == Key.Left && Picker.IsKeyboardFocusWithin) { _findPill?.Focus(); return true; }
        if (key == Key.Up && (Pills.IsKeyboardFocusWithin || Picker.IsKeyboardFocusWithin)) { (Window.GetWindow(this) as ShellWindow)?.GoToNav(); return true; }
        if (key == Key.Apps && _heroGame != null) { GameMenu(_heroGame); return true; }
        return false;
    }

    public bool HandleBack()
    {
        if (_page == "home") return false;
        if (_page == "match") { LeaveMatch(); return true; }
        if (_page == "team") { LeaveTeam(); return true; }
        Go("home");
        Tv.FocusLater(_pills["home"]);
        return true;
    }

    public void FocusDefault()
    {
        if (_firstCard != null) _firstCard.Focus();
        else if (_pills.TryGetValue(_page, out var pill)) pill.Focus();
    }

    public void Debug(string what)
    {
        if (what.StartsWith("team=")) Visit(what[5..].Replace('_', ' '), null);
        else if (what.StartsWith("sample=")) { _vm!.SampleFolder = what[7..]; _ = ShowAsync(keepFocus: false); }
        else if (what == "focus") FocusDefault();
        else if (what.StartsWith("find=")) { _teamQuery = what[5..].Replace('_', ' '); FindTeam(); }
        else if (what is "teams" or "leagues" or "options") { _section = what; Go("settings"); }
        else if (what.StartsWith("sport=")) { _vm!.Sport = what[6..].Replace('_', ' '); _team = null; _pills["sport"].Content = $"{_vm.Sport} ▾"; _ = ShowAsync(keepFocus: false); }
        else if (_pills.ContainsKey(what)) Go(what);
    }
}
