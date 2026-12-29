using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;
using Tellie.Core.Sports;
using Tellie.Playback;

namespace Tellie.App.Linux;

/// <summary>SportsHub: the followed team's home page, the games of a day, league tables and the settings. As <c>SportsView</c> on Windows.</summary>
public sealed class SportsScreen : Panel, ITvPage
{
    private readonly SportsViewModel _vm;
    private readonly PlayerService? _engine;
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
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(400) };
    /// <summary>Brings the home page's scores up to date while it stays open.</summary>
    private readonly DispatcherTimer _liveRefresh = new() { Interval = TimeSpan.FromSeconds(60) };
    private League? _tableLeague, _teamLeague;
    private readonly DispatcherTimer _matchRefresh = new() { Interval = TimeSpan.FromSeconds(30) };
    private GameItem? _match;
    private string _matchBack = "home";
    private StackPanel? _matchInfo;
    private TextBlock? _matchScore, _matchStatus;
    private bool _later;                 // the Games page is showing the fortnight ahead rather than one day
    private League? _gamesLeague;        // null for every competition shown on the Games page
    private League? _upcomingLeague;     // null for all the followed competitions
    private Grid? _hero;
    private GameItem? _heroGame;
    private readonly Dictionary<string, Button> _pills = new();
    private Button? _firstCard;
    private Button? _findPill;
    private bool _skipChanged; // the next change was made by this page and is already on screen
    private StackPanel? _homeStack;   // the home page as drawn
    private string? _drawn;           // what it was drawn for
    private string? _wanted;          // the button the highlight should go back to

    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(24, 62, 0, 0) };
    private readonly StackPanel _picker = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 62, 24, 0) };
    private readonly Grid _body = new() { Margin = new Thickness(24, 98, 24, 12) };

    public SportsScreen(SportsViewModel vm, PlayerService? engine = null)
    {
        _vm = vm; _engine = engine;
        Children.Add(_tabs); Children.Add(_picker); Children.Add(_body);
        _typing.Tick += (_, _) => { _typing.Stop(); _ = _search?.Invoke(); };
        // Home only: the other pages are cleared and redrawn from nothing, which would flicker once a minute.
        _liveRefresh.Tick += (_, _) => { if (IsEffectivelyVisible && _page == "home") _ = ShowAsync(keepFocus: true); };
        _matchRefresh.Tick += (_, _) => { if (IsEffectivelyVisible && _page == "match") _ = FillMatchAsync(_ticket); };
        AttachedToVisualTree += (_, _) => { _liveRefresh.Start(); _matchRefresh.Start(); };
        DetachedFromVisualTree += (_, _) => { _liveRefresh.Stop(); _matchRefresh.Stop(); };
        vm.Changed += () =>
        {
            if (_skipChanged) { _skipChanged = false; return; }
            Dispatcher.UIThread.Post(() => _ = ShowAsync(keepFocus: true));
        };
        BuildPills();
        _ = ShowAsync(keepFocus: false);
    }

    private static Border Frame(Control? child = null)
    {
        var panel = new Border { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Child = child };
        panel.Brush(Border.BackgroundProperty, "TvWashFaint");
        panel.Brush(Border.BorderBrushProperty, "TvWash");
        return panel;
    }

    private static ScrollViewer Scroll(Control content, bool horizontal = false) => new()
    {
        Content = content, Focusable = false,
        HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden,
    };

    private static Button Pill(string label, Action click, Thickness? margin = null) => Tv.Button("pill", label, click, margin);
    private static void Selected(Button b, bool on) => b.Classes.Set("selected", on);

    /// <summary>A card or a line that lies on its own dim background until it is highlighted.</summary>
    private static Button Cell(Control content, Action click, double radius, string fill = "cell")
    {
        var button = Tv.Button("base", content, click);
        button.Classes.Add(fill);
        button.CornerRadius = new CornerRadius(radius);
        return button;
    }

    private static void OnRightClick(Button button, Action menu) => button.PointerReleased += (_, e) =>
    {
        if (e.InitialPressMouseButton != MouseButton.Right) return;
        e.Handled = true;
        menu();
    };

    private void BuildPills()
    {
        _tabs.Children.Clear();
        _pills.Clear();
        var sport = Pill($"{_vm.Sport} ▾", ChooseSport, new Thickness(0));
        _pills["sport"] = sport;
        _picker.Children.Clear();
        _picker.Children.Add(Tv.Muted("Sport", 11).With(v: VerticalAlignment.Center, margin: new Thickness(0, 0, 6, 0)));
        _picker.Children.Add(sport);
        foreach (var (key, label) in new[] { ("home", "My Sport"), ("games", "Games"), ("standings", "Standings"), ("settings", "SportsHub settings") })
        {
            var pill = Pill(label, () => Go(key));
            Selected(pill, key == _page);
            _pills[key] = pill;
            _tabs.Children.Add(pill);
        }
        var find = Tv.Button("pill", Tv.Row(Tv.Icon(Icons.Search, 12).With(v: VerticalAlignment.Center, margin: new Thickness(0, 0, 6, 0)), Tv.Text("Find a team", 13)), FindTeam);
        _tabs.Children.Add(find);
        _findPill = find;
    }

    private void MarkPage()
    {
        foreach (var (key, pill) in _pills) if (key != "sport") Selected(pill, key == _page);
    }

    private void Go(string page)
    {
        _page = page;
        MarkPage();
        _ = ShowAsync(keepFocus: true);
    }

    /// <summary>Straight to the search box, from any SportsHub page.</summary>
    private void FindTeam()
    {
        _vm.Sport = "Football";
        _pills["sport"].Content = "Football ▾";
        _teamLeague = null;
        _section = "teams";
        _focusSearch = true;
        Go("settings");
    }

    private void ChooseSport() => TvMenu.Show("Sport", _vm.Sports.Select(s => new MenuEntry(s, () =>
    {
        _vm.Sport = s;
        _tableLeague = _teamLeague = null;
        _team = _visit = null;
        if (_page == "team") _page = "home"; // another sport's team page makes no sense now
        MarkPage();
        _pills["sport"].Content = $"{s} ▾";
        _ = ShowAsync(keepFocus: false);
        Tv.FocusLater(_pills["sport"]);
    }, Ticked: s == _vm.Sport)).ToList());

    private IEnumerable<Button> Buttons() => _body.GetLogicalButtons();
    private Control? Focused => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;

    private async Task ShowAsync(bool keepFocus)
    {
        var ticket = ++_ticket;
        var had = keepFocus && Tv.HasFocusWithin(_body);
        var focusKey = Focused?.Tag as string;
        _wanted = had ? focusKey : null; // for a page drawn before it has finished
        try
        {
            // The home page already on screen stays there while it is brought up to date.
            var standing = _page == "home" && _homeStack != null && _drawn == HomeKey() && _body.Children.Count > 0;
            if (!standing)
            {
                _body.Children.Clear();
                _body.RowDefinitions.Clear();
                _body.ColumnDefinitions.Clear();
                _hero = null; _heroGame = null; _firstCard = null;
                _homeStack = null; _drawn = null;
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
        }
        catch (Exception ex)
        {
            if (ticket != _ticket) return;
            _homeStack = null; _drawn = null;
            _body.Children.Clear(); _body.RowDefinitions.Clear(); _body.ColumnDefinitions.Clear();
            _body.Children.Add(Tv.Muted("Could not load this page: " + ex.Message, 13));
        }
        // Not if a page drawn early has put the highlight back already: the user may have moved on since.
        if (ticket != _ticket || !had || focusKey == null || Tv.HasFocusWithin(_body)) return;
        Tv.FocusLater(Buttons().FirstOrDefault(b => b.Tag as string == focusKey));
    }

    private static void Row(Grid grid, Control child, int row) { Grid.SetRow(child, row); grid.Children.Add(child); }
    private static void Column(Grid grid, Control child, int column) { Grid.SetColumn(child, column); grid.Children.Add(child); }

    // ---- Games ------------------------------------------------------------------------------------------------------

    private async Task ShowGamesAsync(int ticket)
    {
        var vm = _vm;
        foreach (var h in _later ? new[] { new GridLength(38), new GridLength(1, GridUnitType.Star) }
                                 : new[] { new GridLength(38), new GridLength(220), new GridLength(1, GridUnitType.Star) })
            _body.RowDefinitions.Add(new RowDefinition(h));

        var days = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var d in vm.Days)
        {
            var day = d;
            var pill = Pill(d.Label, () => { _later = false; vm.Day = day; _ = ShowAsync(keepFocus: true); });
            pill.Tag = "day" + d.Offset;
            Selected(pill, !_later && d.Offset == vm.Day.Offset);
            days.Children.Add(pill);
        }
        var later = Pill($"Next {UpcomingGames.Days} days", () => { _later = true; _ = ShowAsync(keepFocus: true); });
        later.Tag = "daylater";
        Selected(later, _later);
        days.Children.Add(later);
        if (!_later)
        {
            var shown = vm.GameLeagues;
            if (_gamesLeague != null && !shown.Contains(_gamesLeague)) _gamesLeague = null;
            var pick = Pill((_gamesLeague?.Name ?? "All competitions") + " ▾", () =>
                TvMenu.Show("Competition", shown.Cast<League?>().Prepend(null).Select(l => new MenuEntry(l?.Name ?? "All competitions", () =>
                {
                    _gamesLeague = l;
                    _ = ShowAsync(keepFocus: false);
                }, Ticked: l == _gamesLeague)).ToList()));
            pick.Tag = "gamesleague";
            pick.Margin = new Thickness(16, 0, 0, 0);
            days.Children.Add(pick);
        }
        _body.Children.Add(days);

        if (_later)
        {
            var host = new Grid();
            Row(_body, host, 1);
            await ShowUpcomingAsync(ticket, host);
            return;
        }

        _hero = new Grid { ClipToBounds = true };
        var heroPanel = Frame(_hero);
        heroPanel.Margin = new Thickness(0, 0, 0, 8);
        Row(_body, heroPanel, 1);

        var list = new StackPanel { Margin = new Thickness(11, 6) };
        Row(_body, Frame(Scroll(list)), 2);
        list.Children.Add(Tv.Muted("Loading games…", 13).With(margin: new Thickness(6, 8, 0, 0)));

        var leagues = vm.GameLeagues.Where(l => _gamesLeague == null || l == _gamesLeague).ToList();
        var results = await Task.WhenAll(leagues.Select(vm.GamesForAsync));
        if (ticket != _ticket) return;
        list.Children.Clear();
        for (var i = 0; i < leagues.Count; i++)
        {
            if (results[i].Count == 0) continue;
            var name = (vm.IsFavouriteLeague(leagues[i]) ? "★ " : "") + leagues[i].Name;
            list.Children.Add(Tv.Text(name, 11, FontWeight.Medium).With(margin: new Thickness(4, 2, 0, 2), height: 16));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var g in results[i]) row.Children.Add(Card(g));
            var scroll = Scroll(row, horizontal: true);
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

    /// <summary>"2 – 1"; before kick-off there are no scores to show, only "v".</summary>
    public static string Score(GameItem g) => g.Game.State == GameState.Pre ? "v" : $"{g.HomeScore} – {g.AwayScore}";

    private Button Card(GameItem g)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,26,46"), RowDefinitions = new RowDefinitions("*,*") };
        void Team(int row, string? logo, string name, string score, bool favourite)
        {
            var badge = new Panel { Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0) };
            badge.Children.Add(LogoImage.For(logo, 32));
            var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(badge, Dock.Left);
            line.Children.Add(badge);
            line.Children.Add(Tv.Text(name, 12, favourite ? FontWeight.Bold : FontWeight.Normal).With(v: VerticalAlignment.Center));
            Row(grid, line, row);
            var points = Tv.Text(score, 13, FontWeight.Bold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center);
            Grid.SetRow(points, row);
            Column(grid, points, 1);
        }
        var pre = g.Game.State == GameState.Pre;
        Team(0, g.HomeLogo, g.Home, pre ? "" : g.HomeScore, g.HomeFavourite);
        Team(1, g.AwayLogo, g.Away, pre ? "" : g.AwayScore, g.AwayFavourite);
        var state = pre ? g.Game.Start.LocalDateTime.ToString("HH:mm") : g.IsLive ? g.Game.StatusText : "FT";
        var status = Tv.Text(state, 10, FontWeight.SemiBold, g.IsLive ? "TvAccent" : null).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Right);
        Grid.SetRowSpan(status, 2);
        Column(grid, status, 2);

        var card = Cell(grid, () => Press(g), 10);
        card.Width = 217; card.Height = 56; card.Padding = new Thickness(9, 6); card.Margin = new Thickness(0, 0, 6, 0);
        card.VerticalContentAlignment = VerticalAlignment.Stretch;
        card.Tag = "game" + g.Game.Id;
        card.GotFocus += (_, _) => ShowHero(g);
        OnRightClick(card, () => GameMenu(g));
        _firstCard ??= card;
        return card;
    }

    /// <summary>A game that has started opens its match screen; one still to come offers what can be done with it.</summary>
    private void Press(GameItem g)
    {
        if (_vm.HasMatch(g)) OpenMatch(g);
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
        Tv.FocusLater(Buttons().FirstOrDefault(b => (b.Tag as string)?.EndsWith(id ?? "?") == true));
    }

    private async Task ShowMatchAsync(int ticket)
    {
        if (_match is not { } g) return;
        var page = new StackPanel { MaxWidth = 900 };
        page.Children.Add(Tv.Muted(g.League, 11).With(h: HorizontalAlignment.Center));

        var top = new Grid { Margin = new Thickness(0, 6, 0, 0), ColumnDefinitions = new ColumnDefinitions("*,150,*") };
        Column(top, Tv.Text(g.Home, 20, g.HomeFavourite ? FontWeight.Bold : FontWeight.SemiBold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Right), 0);
        _matchScore = Tv.Text($"{g.HomeScore} – {g.AwayScore}", 30, FontWeight.Bold).With(h: HorizontalAlignment.Center);
        Column(top, _matchScore, 1);
        Column(top, Tv.Text(g.Away, 20, g.AwayFavourite ? FontWeight.Bold : FontWeight.SemiBold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Left), 2);
        page.Children.Add(top);
        _matchStatus = Tv.Text(g.When, 14, FontWeight.Medium, g.IsLive ? "TvAccent" : "TvMuted").With(h: HorizontalAlignment.Center);
        page.Children.Add(_matchStatus);

        var actions = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 6) };
        Button? first = null;
        void Action(string label, string tag, Action click)
        {
            var b = Pill(label, click);
            b.Tag = tag;
            actions.Children.Add(b);
            first ??= b;
        }
        if (g.IsLive && g.HasChannels) Action("Watch", "matchwatch", () => _ = _vm.WatchCommand.ExecuteAsync(g));
        if (g.ScoreHidden) Action("Show score", "matchreveal", () => { g.ScoreHidden = false; _ = ShowAsync(keepFocus: false); });
        Action("More", "matchmore", () => GameMenu(g));
        Action("Back", "matchback", LeaveMatch);
        page.Children.Add(actions);

        _matchInfo = new StackPanel();
        page.Children.Add(_matchInfo);
        _body.Children.Add(new ScrollViewer { Content = page });
        _firstCard = first;
        Tv.FocusLater(first);
        await FillMatchAsync(ticket);
    }

    /// <summary>The score and lists, read again while the screen stays open; the list is only redrawn when it has changed.</summary>
    private async Task FillMatchAsync(int ticket)
    {
        if (_match is not { } g || _matchInfo is not { } into) return;
        var detail = await _vm.MatchAsync(g);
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
        var had = Focused?.Tag as string;
        into.Tag = drawn;
        into.Children.Clear();
        if (sections.Count == 0) into.Children.Add(Tv.Muted("Nothing to show yet.", 12).With(h: HorizontalAlignment.Center));
        foreach (var section in sections)
        {
            var rows = new StackPanel();
            rows.Children.Add(Tv.Text(section.Title, 13, FontWeight.SemiBold).With(h: HorizontalAlignment.Center, margin: new Thickness(0, 0, 0, 4)));
            foreach (var row in section.Rows)
            {
                var line = new Grid { Margin = new Thickness(0, 1), ColumnDefinitions = new ColumnDefinitions("*,120,*") };
                void Text(string text, int column, HorizontalAlignment side, string? brush = null)
                {
                    var t = Tv.Text(text, 12, FontWeight.Normal, brush).With(h: side);
                    t.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
                    Column(line, t, column);
                }
                Text(row.Home, 0, HorizontalAlignment.Right);
                Text(row.Middle, 1, HorizontalAlignment.Center, "TvMuted");
                Text(row.Away, 2, HorizontalAlignment.Left);
                rows.Children.Add(line);
            }
            // A button, so the arrows walk down the page and it scrolls with them.
            var card = Cell(rows, () => { }, 10);
            card.Padding = new Thickness(14, 10); card.Margin = new Thickness(0, 0, 0, 8);
            card.HorizontalAlignment = HorizontalAlignment.Stretch;
            card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            card.Tag = "match" + section.Title;
            into.Children.Add(card);
        }
        if (had != null) Tv.FocusLater(Buttons().FirstOrDefault(b => b.Tag as string == had));
    }

    private void ShowHero(GameItem? g)
    {
        if (_hero == null) return;
        _heroGame = g;
        _hero.Children.Clear();
        if (g == null)
        {
            _hero.Children.Add(Tv.Muted("Scores and channels for your competitions.", 13).With(margin: new Thickness(40, 0, 0, 0), v: VerticalAlignment.Center));
            return;
        }
        var vm = _vm;

        // Large faint badges behind the names.
        void Badge(string? logo, double left)
        {
            var box = new Panel { Width = 130, Height = 150, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(left, 0, 0, 0), Opacity = 0.22 };
            box.Children.Add(LogoImage.For(logo, 260));
            _hero.Children.Add(box);
        }
        Badge(g.HomeLogo, 44);
        Badge(g.AwayLogo, 414);

        if (vm.IsPlaying(g))
        {
            var preview = new Border { Width = 320, Height = 180, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 16, 0) };
            var fade = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative) };
            foreach (var (colour, at) in new[] { (Colors.Transparent, 0.0), (Colors.Black, 0.25), (Colors.Black, 0.9), (Colors.Transparent, 1.0) })
                fade.GradientStops.Add(new GradientStop(colour, at));
            preview.OpacityMask = fade;
            if (_engine != null) preview.Child = new VideoImage(_engine);
            _hero.Children.Add(preview);
            var full = Pill("Watch full screen", vm.ShowPlayer);
            full.Tag = "full";
            full.HorizontalAlignment = HorizontalAlignment.Right; full.VerticalAlignment = VerticalAlignment.Bottom; full.Margin = new Thickness(0, 0, 210, 14);
            _hero.Children.Add(full);
        }

        var text = new StackPanel { Margin = new Thickness(40, 34, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        text.Children.Add(Tv.Muted(g.League, 11));
        var names = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        void Name(string value, bool favourite) => names.Children.Add(Tv.Text(value, favourite ? 21 : 18, favourite ? FontWeight.Bold : FontWeight.Normal).With(v: VerticalAlignment.Center));
        Name(g.Home, g.HomeFavourite);
        names.Children.Add(Tv.Text(Score(g), 22, FontWeight.Bold).With(margin: new Thickness(13, 0), v: VerticalAlignment.Center));
        Name(g.Away, g.AwayFavourite);
        text.Children.Add(names);
        text.Children.Add(Tv.Text(g.IsLive ? g.Game.StatusText : g.When, 16, FontWeight.Medium, g.IsLive ? "TvAccent" : "TvMuted").With(margin: new Thickness(0, 6, 0, 0)));

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var streams = Pill(g.HasChannels ? "Watch / All streams" : "Options", () => GameMenu(g));
        streams.Tag = "streams";
        actions.Children.Add(streams);
        if (g.ScoreHidden)
        {
            var reveal = Pill("Show score", () => { g.ScoreHidden = false; _ = ShowAsync(keepFocus: true); });
            reveal.Tag = "reveal";
            actions.Children.Add(reveal);
        }
        var on = g.HasChannels ? "On " + g.ChannelsText : g.Broadcasts;
        actions.Children.Add(Tv.Muted(on, 11).With(v: VerticalAlignment.Center, width: 280));
        text.Children.Add(actions);
        if (g.Venue.Length > 0) text.Children.Add(Tv.Muted(g.Venue, 11).With(margin: new Thickness(0, 10, 0, 0)));
        _hero.Children.Add(text);
    }

    private void GameMenu(GameItem g)
    {
        var vm = _vm;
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

    private static TextBlock Section(string text) => Tv.Text(text, 14, FontWeight.SemiBold).With(margin: new Thickness(4, 12, 0, 6));

    private async Task ShowHomeAsync(int ticket)
    {
        var vm = _vm;
        if (_homeStack is { } shown)
        {
            var newer = await ReadHomeAsync(shown, saved: false);
            if (ticket == _ticket && newer != null) Redraw(newer);
            return;
        }
        var stack = new StackPanel { Margin = new Thickness(12, 10, 6, 12) };
        var panel = Frame(Scroll(stack));
        panel.Margin = new Thickness(0, 6, 0, 0);
        _body.Children.Add(panel);
        stack.Children.Add(Tv.Muted(vm.Teams.Count == 0 ? "Loading…" : "Loading your team…", 13).With(margin: new Thickness(4, 4, 0, 0)));
        await ShowSavedThenFreshAsync(ticket, saved => ReadHomeAsync(stack, saved));
    }

    private string HomeKey() => $"{_vm.Sport}|{_team}|{string.Join(',', _vm.Teams)}|{string.Join(',', _vm.FollowedLeagues.Select(l => l.Key))}|{_vm.SpoilerFree}";

    /// <summary>Gathers the home page and returns what draws it; null when the saved copies hold nothing worth showing.</summary>
    private async Task<Action?> ReadHomeAsync(StackPanel stack, bool saved)
    {
        var vm = _vm;
        var featured = vm.FeaturedAsync();
        var next = vm.Teams.Count == 0 ? new List<(string Team, GameItem? Game)>() : await vm.NextGamesAsync();
        var mine = next.Where(n => vm.SportOf(n.Team, n.Game) == vm.Sport).ToList(); // the chosen sport only
        var games = await featured;

        if (mine.Count == 0)
            return saved && games.Count == 0 ? null : () =>
            {
                stack.Children.Clear();
                var choose = Pill("Choose your team", () => { _section = "teams"; Go("settings"); });
                choose.HorizontalAlignment = HorizontalAlignment.Left;
                choose.Tag = "choose";
                _firstCard = choose;
                stack.Children.Add(Tv.Text(vm.Teams.Count > 0 ? $"No team followed in {vm.Sport}" : "Make this your home page", 18, FontWeight.Bold).With(margin: new Thickness(4, 4, 0, 4)));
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
                    var chip = Pill(chosen, () => { _team = chosen; _ = ShowAsync(keepFocus: true); }, new Thickness(0, 0, 6, 8));
                    chip.Tag = "chip" + chosen;
                    Selected(chip, chosen == team);
                    chips.Children.Add(chip);
                }
                stack.Children.Add(chips);
            }
            AddFeatured(TeamBody(stack, page, game), games);
            _homeStack = stack; _drawn = HomeKey();
        };
    }

    // ---- Drawn at once, then refreshed --------------------------------------------------------------------------

    /// <summary>Draws what was received last time straight away, then again with what the score service says now.</summary>
    private async Task ShowSavedThenFreshAsync(int ticket, Func<bool, Task<Action?>> read)
    {
        Action? old;
        using (_vm.ServeSaved()) old = await read(true);
        if (ticket != _ticket) return;
        if (old != null) Redraw(old);
        var fresh = await read(false);
        if (ticket != _ticket || fresh == null) return;
        Redraw(fresh);
    }

    /// <summary>A redraw replaces every button, so the highlight is put back on the one it was on.</summary>
    private void Redraw(Action draw)
    {
        var within = Tv.HasFocusWithin(_body);
        var at = within && Focused is Button now ? Buttons().ToList().IndexOf(now) : -1;
        var tag = within ? Focused?.Tag as string : _wanted;
        _wanted = null;
        draw();
        if (!within && tag == null) return;
        Dispatcher.UIThread.Post(() =>
        {
            var all = Buttons().ToList();
            var again = all.FirstOrDefault(b => tag != null && b.Tag as string == tag) ?? all.ElementAtOrDefault(at) ?? _firstCard;
            again?.Focus(NavigationMethod.Directional);
        }, DispatcherPriority.Background);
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
        var vm = _vm;
        var team = _visit!;
        var stack = new StackPanel { Margin = new Thickness(12, 10, 6, 12) };
        var panel = Frame(Scroll(stack));
        panel.Margin = new Thickness(0, 6, 0, 0);
        _body.Children.Add(panel);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var back = Pill("‹ Back", LeaveTeam);
        back.Tag = "back";
        var follow = Pill(vm.IsFavouriteTeam(team) ? "★ Following" : "☆ Follow", () => vm.ToggleTeamCommand.Execute(team));
        follow.Tag = "follow";
        buttons.Children.Add(back);
        buttons.Children.Add(follow);
        stack.Children.Add(buttons);
        _firstCard = follow;
        stack.Children.Add(Tv.Muted($"Loading {team}…", 13).With(margin: new Thickness(4, 4, 0, 0)));
        Tv.FocusLater(follow);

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
        var vm = _vm;
        stack.Children.Add(TeamHeader(page));

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,340") };
        var left = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        var right = new StackPanel();
        Column(columns, left, 0);
        Column(columns, right, 1);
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
        var vm = _vm;
        var row = page.Row;
        var dock = new DockPanel();

        var badge = new Panel { Width = 64, Height = 64, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        badge.Children.Add(LogoImage.For(row?.Logo, 140));
        DockPanel.SetDock(badge, Dock.Left);
        dock.Children.Add(badge);

        var tiles = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        void Tile(string value, string label) => tiles.Children.Add(Tv.Column(
            Tv.Text(value, 18, FontWeight.Bold).With(h: HorizontalAlignment.Center),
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
        about.Children.Add(Tv.Text(page.Team, 22, FontWeight.Bold));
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
                var letter = Tv.Text(result.ToString(), 10, FontWeight.Bold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center);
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

        var header = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12), Margin = new Thickness(0, 0, 6, 0), Child = dock };
        header.Brush(Border.BackgroundProperty, "TvCell");
        return header;
    }

    private static string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

    /// <summary>One fixture or result on a line.</summary>
    private Button FixtureRow(GameItem g, string when, bool detail)
    {
        // The empty last column is as wide as the time, so the match sits in the middle of the row.
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("74,*,22,46,22,*,74"), RowDefinitions = new RowDefinitions("Auto,Auto") };
        void Badge(string? logo, int column)
        {
            var box = new Panel { Width = 16, Height = 16 };
            box.Children.Add(LogoImage.For(logo, 40));
            Column(grid, box, column);
        }
        Column(grid, Tv.Text(when, 11, brush: g.IsLive ? "TvAccent" : null, opacity: 0.8).With(v: VerticalAlignment.Center), 0);
        Column(grid, Tv.Text(g.Home, 12, g.HomeFavourite ? FontWeight.Bold : FontWeight.Normal).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Right, margin: new Thickness(0, 0, 6, 0)), 1);
        Badge(g.HomeLogo, 2);
        Column(grid, Tv.Text(Score(g), 12, FontWeight.Bold).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center), 3);
        Badge(g.AwayLogo, 4);
        Column(grid, Tv.Text(g.Away, 12, g.AwayFavourite ? FontWeight.Bold : FontWeight.Normal).With(v: VerticalAlignment.Center, margin: new Thickness(6, 0, 0, 0)), 5);
        if (detail)
        {
            var on = g.HasChannels ? (g.ChannelsAreGuesses ? "Possibly on " : "On ") + g.ChannelsText : "";
            var under = Tv.Text(string.Join(" · ", new[] { g.League, on }.Where(s => s.Length > 0)), 10, opacity: 0.65).With(margin: new Thickness(0, 2, 0, 0), h: HorizontalAlignment.Center);
            Grid.SetColumnSpan(under, 7);
            Row(grid, under, 1);
        }

        var button = Cell(grid, () => Press(g), 8);
        button.Padding = new Thickness(10, 6); button.Margin = new Thickness(0, 0, 0, 4);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Tag = "fixture" + g.Game.Id + (g.IsLive ? "live" : when);
        OnRightClick(button, () => GameMenu(g));
        return button;
    }

    // ---- Tables ----------------------------------------------------------------------------------------------------

    /// <summary>A league table with its promotion and relegation places marked. Compact leaves out W, D and L.</summary>
    private StackPanel Table(IReadOnlyList<StandingRow> rows, string? highlight, bool compact, League? league)
    {
        var vm = _vm;
        var table = new StackPanel();
        var numbers = compact ? new[] { "P", "GD", "Pts" } : new[] { "P", "W", "D", "L", "GD", "Pts" };
        // Leagues without points are ranked on the share of games won.
        if (rows.Count > 0 && rows[0].Points.Contains('.')) numbers[^1] = "Win%";

        Grid Line(string rank, IBrush? zone, Control? badge, string team, FontWeight weight, string[] cells)
        {
            var g = new Grid { Height = compact ? 22 : 26 };
            foreach (var width in new[] { 26.0, 5, 24, 0 }.Concat(cells.Select(_ => compact ? 32.0 : 40.0)))
                g.ColumnDefinitions.Add(new ColumnDefinition(width > 0 ? new GridLength(width) : new GridLength(1, GridUnitType.Star)));
            Column(g, Tv.Text(rank, 11).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center), 0);
            if (zone != null) Column(g, new Border { Width = 3, Background = zone, Margin = new Thickness(0, 3), CornerRadius = new CornerRadius(2) }, 1);
            if (badge != null) Column(g, badge, 2);
            Column(g, Tv.Text(team, compact ? 11 : 12, weight).With(v: VerticalAlignment.Center), 3);
            for (var i = 0; i < cells.Length; i++)
                Column(g, Tv.Text(cells[i], 11, i == cells.Length - 1 ? FontWeight.Bold : weight).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center), 4 + i);
            return g;
        }

        var header = Line("#", null, null, "", FontWeight.Normal, numbers);
        header.Opacity = 0.65;
        header.Margin = new Thickness(6, 0);
        table.Children.Add(header);
        var group = "";
        foreach (var r in rows)
        {
            if (r.Group != group && rows.Any(x => x.Group != rows[0].Group)) table.Children.Add(Tv.Muted(r.Group, 11).With(margin: new Thickness(8, 6, 0, 2)));
            group = r.Group;
            var badge = new Panel { Width = 14, Height = 14 };
            badge.Children.Add(LogoImage.For(r.Logo, 36));
            var cells = compact
                ? new[] { r.Played.ToString(), r.GoalDiff, r.Points }
                : new[] { r.Played.ToString(), r.Won.ToString(), r.Drawn.ToString(), r.Lost.ToString(), r.GoalDiff, r.Points };
            var line = Line(r.Rank.ToString(), Zone(r), badge, r.Team, r.Team == highlight ? FontWeight.Bold : FontWeight.Normal, cells);
            var fill = r.Team == highlight || highlight == null && vm.IsFavouriteTeam(r.Team) ? "track" : "washfaint";
            var button = Cell(line, () => Visit(r.Team, league), 6, fill);
            button.Padding = new Thickness(6, 0); button.Margin = new Thickness(0, 0, 0, compact ? 2 : 3);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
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

    private static IBrush? Zone(StandingRow r) => r.ZoneColour.Length > 0 && Color.TryParse(r.ZoneColour, out var c) ? new SolidColorBrush(c) : null;

    private Button NextCard(GameItem g)
    {
        var content = new DockPanel();
        var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        foreach (var logo in new[] { g.HomeLogo, g.AwayLogo })
        {
            var box = new Panel { Width = 46, Height = 46, Margin = new Thickness(0, 0, 8, 0) };
            box.Children.Add(LogoImage.For(logo, 100));
            badges.Children.Add(box);
        }
        DockPanel.SetDock(badges, Dock.Left);
        content.Children.Add(badges);

        var when = g.IsLive ? "Live now · " + g.Game.StatusText : $"{NextGames.Countdown(g.Game.Start, DateTimeOffset.Now)} · {g.When}";
        var on = g.HasChannels ? (g.ChannelsAreGuesses ? "Possibly on " : "On ") + g.ChannelsText : "No channel found yet";
        content.Children.Add(Tv.Column(
            Tv.Text($"{g.Home} v {g.Away}", 17, FontWeight.Bold),
            Tv.Text(when, 13, FontWeight.Medium, g.IsLive ? "TvAccent" : null).With(margin: new Thickness(0, 4, 0, 0)),
            Tv.Text(string.Join(" · ", new[] { g.League, g.Venue }.Where(s => s.Length > 0)), 11, opacity: 0.75).With(margin: new Thickness(0, 4, 0, 0)),
            Tv.Text(on, 11, opacity: 0.75).With(margin: new Thickness(0, 3, 0, 0))));

        var card = Cell(content, () => Press(g), 12);
        card.Padding = new Thickness(16, 12); card.Margin = new Thickness(0, 0, 6, 8);
        card.HorizontalAlignment = HorizontalAlignment.Stretch;
        card.Tag = "next" + g.Game.Id;
        OnRightClick(card, () => GameMenu(g));
        return card;
    }

    // ---- Settings ----------------------------------------------------------------------------------------------------

    private async Task ShowSettingsAsync(int ticket)
    {
        _body.RowDefinitions.Add(new RowDefinition(new GridLength(34)));
        _body.RowDefinitions.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var (key, label) in new[] { ("teams", "My teams"), ("leagues", "My competitions"), ("options", "Options") })
        {
            var tab = Pill(label, () => { _section = key; _ = ShowAsync(keepFocus: true); });
            tab.Tag = "section" + key;
            Selected(tab, key == _section);
            tabs.Children.Add(tab);
        }
        _body.Children.Add(tabs);
        var host = new Grid();
        Row(_body, host, 1);
        if (_section == "leagues") ShowLeagues(host);
        else if (_section == "options") ShowOptions(host);
        else await ShowTeamsAsync(host, ticket);
    }

    private static Button SwitchRow(string label, bool on, Action click, string tag)
    {
        var row = new DockPanel();
        var sw = Tv.Switch(on);
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(sw);
        row.Children.Add(Tv.Text(label, 13).With(v: VerticalAlignment.Center));
        var button = Cell(row, click, 10);
        button.Height = 40; button.Padding = new Thickness(12, 0); button.Margin = new Thickness(0, 0, 6, 6);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Tag = tag;
        return button;
    }

    private void ShowLeagues(Grid host)
    {
        var vm = _vm;
        var stack = new StackPanel { Margin = new Thickness(12, 10, 6, 10) };
        foreach (var sport in vm.Sports.OrderBy(s => s == vm.Sport ? 0 : 1))
        {
            stack.Children.Add(Tv.Text(sport, 14, FontWeight.Bold).With(margin: new Thickness(0, 4, 0, 6)));
            var grid = new UniformGrid { Columns = 2 };
            foreach (var l in EspnClient.Leagues.Where(l => l.Sport == sport))
                grid.Children.Add(SwitchRow(l.Name, vm.IsFavouriteLeague(l), () => vm.ToggleFavouriteLeagueCommand.Execute(l), "league" + l.Key));
            stack.Children.Add(grid);
        }
        var panel = Frame(Scroll(stack));
        panel.Margin = new Thickness(0, 6, 0, 0);
        host.Children.Add(panel);
    }

    private void ShowOptions(Grid host)
    {
        var vm = _vm;
        var stack = new StackPanel { Margin = new Thickness(12, 12, 6, 12), Width = 460, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(SwitchRow("Hide scores until asked (spoiler-free)", vm.SpoilerFree, () => vm.SpoilerFree = !vm.SpoilerFree, "spoiler"));
        stack.Children.Add(SwitchRow("Only show my teams' games", vm.OnlyFavourites, () => { vm.OnlyFavourites = !vm.OnlyFavourites; _ = ShowAsync(keepFocus: true); }, "only"));
        stack.Children.Add(SwitchRow("Remind me before my teams play", vm.SportsReminders, () => vm.SportsReminders = !vm.SportsReminders, "remind"));
        stack.Children.Add(Tv.Muted("How long before a game starts", 12).With(margin: new Thickness(2, 8, 0, 6)));
        var leads = new WrapPanel();
        foreach (var minutes in new[] { 5, 10, 15, 30, 60 })
        {
            var choice = minutes;
            var pill = Pill($"{choice} min", () => { vm.SportsReminderMinutes = choice; _ = ShowAsync(keepFocus: true); }, new Thickness(0, 0, 6, 6));
            pill.Tag = "lead" + choice;
            Selected(pill, choice == vm.SportsReminderMinutes);
            leads.Children.Add(pill);
        }
        stack.Children.Add(leads);
        var panel = Frame(stack);
        panel.Margin = new Thickness(0, 6, 0, 0);
        host.Children.Add(panel);
    }

    // ---- Favourite teams --------------------------------------------------------------------------------------------

    private async Task ShowTeamsAsync(Grid host, int ticket)
    {
        var vm = _vm;
        var leagues = vm.Leagues;
        _teamLeague ??= leagues.FirstOrDefault();
        host.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(223)));
        host.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));

        var side = new StackPanel { Margin = new Thickness(8) };
        foreach (var l in leagues)
        {
            var league = l;
            var pill = Pill(l.Name, () => { _teamLeague = league; _ = ShowAsync(keepFocus: true); }, new Thickness(0, 0, 0, 5));
            pill.Tag = "side" + l.Key;
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            Selected(pill, l == _teamLeague);
            side.Children.Add(pill);
        }
        var sidePanel = Frame(Scroll(side));
        sidePanel.Margin = new Thickness(0, 6, 14, 0);
        host.Children.Add(sidePanel);

        var main = new StackPanel { Margin = new Thickness(12, 12, 6, 12) };
        var mainPanel = Frame(Scroll(main));
        mainPanel.Margin = new Thickness(0, 6, 0, 0);
        Column(host, mainPanel, 1);

        var search = vm.Sport == "Football" ? AddTeamSearch(main) : null;
        main.Children.Add(Tv.Text("Your teams (select one to remove it)", 13, FontWeight.Medium));
        var mine = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
        foreach (var t in vm.Teams)
        {
            var team = t;
            var chip = Pill("★ " + t, () => vm.ToggleTeamCommand.Execute(team), new Thickness(0, 0, 6, 6));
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
        var grid = new UniformGrid { Columns = 3 };
        foreach (var r in rows.OrderBy(r => r.Team))
            grid.Children.Add(TeamCell(r.Team, r.Logo, null, "team" + r.Team, () => vm.ToggleTeamCommand.Execute(r.Team)));
        main.Children.Add(grid);
    }

    /// <summary>One club with its badge and a star showing whether it is followed.</summary>
    private Button TeamCell(string team, string? logo, string? where, string tag, Action click)
    {
        var content = new DockPanel();
        var badge = new Panel { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) };
        badge.Children.Add(LogoImage.For(logo, 40));
        DockPanel.SetDock(badge, Dock.Left);
        content.Children.Add(badge);
        var followed = _vm.IsFavouriteTeam(team);
        var star = Tv.Text(followed ? "★" : "☆", 14, brush: followed ? "TvAccent" : null, opacity: followed ? 1 : 0.65).With(v: VerticalAlignment.Center); // an empty star follows the highlight
        DockPanel.SetDock(star, Dock.Right);
        content.Children.Add(star);
        var name = Tv.Text(team, 12);
        content.Children.Add((where == null ? (Control)name : Tv.Column(name, Tv.Muted(where, 10))).With(v: VerticalAlignment.Center));
        var button = Cell(content, click, 8);
        button.Height = where == null ? 32 : 42; button.Padding = new Thickness(10, 0); button.Margin = new Thickness(0, 0, 6, 4);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Tag = tag;
        return button;
    }

    /// <summary>The box for finding any football club, with its results under it. Returns the search, to run again.</summary>
    private Func<Task> AddTeamSearch(Panel into)
    {
        var vm = _vm;
        into.Children.Add(Tv.Text("Find any football club", 13, FontWeight.Medium));
        var box = new TextBox { Text = _teamQuery, Tag = "teamsearch", Width = 360, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 8) };
        box.Classes.Add("tvfield");
        var found = new UniformGrid { Columns = 3 };
        var none = Tv.Muted("", 12);
        none.IsVisible = false;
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
            none.IsVisible = none.Text.Length > 0;
        }

        // Searched once the typing pauses, not on every letter.
        box.TextChanged += (_, _) =>
        {
            if ((box.Text ?? "") == _teamQuery) return; // the box being filled in as it is made
            _teamQuery = box.Text ?? ""; _search = Search; _typing.Stop(); _typing.Start();
        };
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _typing.Stop(); _ = Search(); } };
        if (_focusSearch) { _focusSearch = false; Tv.FocusLater(box); }
        return Search;
    }

    // ---- Next two weeks (a choice on the Games page) ---------------------------------------------------------------

    private async Task ShowUpcomingAsync(int ticket, Grid host)
    {
        var vm = _vm;
        var followed = vm.FollowedLeagues.Where(l => l.Sport == vm.Sport).ToList();
        if (followed.Count == 0)
        {
            var choose = Pill("Choose competitions", () => { _section = "leagues"; Go("settings"); });
            choose.HorizontalAlignment = HorizontalAlignment.Left;
            choose.Tag = "choose";
            _firstCard = choose;
            var ask = Frame(Tv.Column(Tv.Muted($"Favourite a competition in {vm.Sport} to see its fixtures here.", 13).With(margin: new Thickness(0, 0, 0, 10)), choose)
                .With(margin: new Thickness(16)));
            ask.Margin = new Thickness(0, 6, 0, 0);
            host.Children.Add(ask);
            return;
        }
        if (_upcomingLeague != null && !followed.Contains(_upcomingLeague)) _upcomingLeague = null;
        host.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(190)));
        host.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));

        var side = new StackPanel { Margin = new Thickness(8) };
        var pills = new List<(Button Pill, League? League)>();
        Func<Task> reload = () => Task.CompletedTask;
        foreach (var l in followed.Cast<League?>().Prepend(null))
        {
            var league = l;
            // Another competition: only the fixtures change. The list beside them stays, and so do the old fixtures until the new ones are ready.
            var pill = Pill(l?.Name ?? "All favourites", () =>
            {
                _upcomingLeague = league;
                foreach (var (p, pl) in pills) Selected(p, pl == league);
                _ = reload();
            }, new Thickness(0, 0, 0, 5));
            pill.Tag = "upcoming" + l?.Key;
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            Selected(pill, l == _upcomingLeague);
            side.Children.Add(pill);
            pills.Add((pill, l));
        }
        Reorderable(side, pills, followed);
        side.Children.Add(ReorderHint());
        var sidePanel = Frame(Scroll(side));
        sidePanel.Margin = new Thickness(0, 6, 14, 0);
        host.Children.Add(sidePanel);

        var main = new StackPanel { Margin = new Thickness(12, 4, 6, 10) };
        var panel = Frame(Scroll(main));
        panel.Margin = new Thickness(0, 6, 0, 0);
        Column(host, panel, 1);
        main.Children.Add(Tv.Muted("Loading fixtures…", 12).With(margin: new Thickness(4, 8, 0, 0)));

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

    // ---- Competitions in the person's own order ---------------------------------------------------------------------

    /// <summary>
    /// A competition held and dragged, or moved with Ctrl+Up / Ctrl+Down, to a new place. The buttons are moved where they
    /// are and the order saved, without drawing the page again.
    /// </summary>
    private void Reorderable(StackPanel side, List<(Button Pill, League? League)> pills, IReadOnlyList<League> shown)
    {
        var order = shown.ToList();
        League? Of(Control c) => pills.FirstOrDefault(p => p.Pill == c).League;
        void Save()
        {
            var now = side.Children.Select(Of).OfType<League>().ToList();
            // The one that moved is the one without which the two orders agree.
            var moved = order.FirstOrDefault(l => order.Where(x => x != l).SequenceEqual(now.Where(x => x != l)) && order.IndexOf(l) != now.IndexOf(l));
            if (moved == null) return;
            _skipChanged = true;
            _vm.MoveLeague(order, moved, now.IndexOf(moved));
            _skipChanged = false;
            order = now;
        }
        HoldReorder.Attach(side, line => Of(line) != null ? "league" : null, Save, atOnce: true);
        foreach (var (pill, league) in pills.Where(p => p.League != null))
            pill.KeyDown += (_, e) =>
            {
                if (e.KeyModifiers != KeyModifiers.Control || e.Key is not (Key.Up or Key.Down)) return;
                e.Handled = true;
                var movable = side.Children.OfType<Button>().Where(b => Of(b) != null).ToList();
                var to = movable.IndexOf(pill) + (e.Key == Key.Up ? -1 : 1);
                if (to < 0 || to >= movable.Count) return;
                var slot = side.Children.IndexOf(movable[to]);
                side.Children.Remove(pill);
                side.Children.Insert(slot, pill);
                Save();
                Tv.FocusLater(pill);
            };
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
        var vm = _vm;
        // The followed team's own league is on the home page, so it goes last here, unless the person has an order of their own.
        var leagues = vm.Leagues.Where(SportsViewModel.HasTable).OrderBy(l => !vm.HasLeagueOrder && l == _homeLeague ? 1 : 0).ToList();
        if (_tableLeague == null || !leagues.Contains(_tableLeague)) _tableLeague = leagues.FirstOrDefault();
        if (_tableLeague == null)
        {
            _body.Children.Add(Frame(Tv.Muted("This sport has no league table.", 13).With(margin: new Thickness(16))));
            return;
        }
        _body.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(190)));
        _body.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));

        var side = new StackPanel { Margin = new Thickness(8) };
        var pills = new List<(Button Pill, League? League)>();
        Func<Task> reload = () => Task.CompletedTask;
        foreach (var l in leagues)
        {
            var league = l;
            var pill = Pill(l.Name, () =>
            {
                // Only the table changes: the list stays, and the old table stays until the new one is ready.
                _tableLeague = league;
                foreach (var (p, pl) in pills) Selected(p, pl == league);
                _ = reload();
            }, new Thickness(0, 0, 0, 5));
            pill.Tag = "table" + l.Key;
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            Selected(pill, l == _tableLeague);
            side.Children.Add(pill);
            pills.Add((pill, l));
        }
        Reorderable(side, pills, leagues);
        side.Children.Add(ReorderHint());
        var sidePanel = Frame(Scroll(side));
        sidePanel.Margin = new Thickness(0, 6, 14, 0);
        _body.Children.Add(sidePanel);

        var main = new StackPanel { Margin = new Thickness(12, 10, 6, 10) };
        var panel = Frame(Scroll(main));
        panel.Margin = new Thickness(0, 6, 0, 0);
        Column(_body, panel, 1);
        main.Children.Add(Tv.Muted("Loading table…", 12));

        reload = () => LoadTable(++_ticket);
        await LoadTable(ticket);

        async Task LoadTable(int t)
        {
            var shown = _tableLeague;
            var rows = await vm.StandingsForAsync(shown!);
            if (t != _ticket) return;
            main.Children.Clear();
            if (rows.Count == 0) main.Children.Add(Tv.Muted("No table for this competition, or the score service could not be reached.", 12));
            else main.Children.Add(Table(rows, highlight: null, compact: false, shown));
        }
    }

    // ---- Keys ---------------------------------------------------------------------------------------------------------

    public bool HandleKey(Key key, KeyModifiers mods)
    {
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
        if (_firstCard != null) _firstCard.Focus(NavigationMethod.Directional);
        else if (_pills.TryGetValue(_page, out var pill)) pill.Focus(NavigationMethod.Directional);
    }
}
