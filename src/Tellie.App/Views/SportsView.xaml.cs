using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Tellie.App.Controls;
using Tellie.App.ViewModels;
using Tellie.Core.Sports;

namespace Tellie.App.Views;

/// <summary>SportsHub: page pills, the focused game, a row of games per competition, followed teams and tables.</summary>
public partial class SportsView : UserControl, ITvPage
{
    private SportsViewModel? _vm;
    private string _page = "games";
    private int _ticket;
    private League? _tableLeague, _teamLeague;
    private Grid? _hero;
    private GameItem? _heroGame;
    private readonly Dictionary<string, Button> _pills = new();
    private Button? _firstCard;

    public SportsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm != null || DataContext is not SportsViewModel vm) return;
            _vm = vm;
            vm.Changed += () => _ = ShowAsync(keepFocus: true);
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
            Content = content, Focusable = false,
            HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = horizontal ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden,
        };
        return s;
    }

    private void BuildPills()
    {
        Pills.Children.Clear();
        _pills.Clear();
        var sport = Tv.Button("TvPill", $"Sport: {_vm!.Sport} ▾", ChooseSport);
        _pills["sport"] = sport;
        Pills.Children.Add(sport);
        foreach (var (key, label) in new[] { ("games", "Games"), ("nextgame", "Next game"), ("teams", "Favourite teams"), ("leagues", "Favourite competitions"), ("standings", "Standings"), ("settings", "SportsHub settings") })
        {
            var pill = Tv.Button("TvPill", label, () => Go(key));
            Tv.SetSelected(pill, key == _page);
            _pills[key] = pill;
            Pills.Children.Add(pill);
        }
    }

    private void Go(string page)
    {
        _page = page;
        foreach (var (key, pill) in _pills) if (key != "sport") Tv.SetSelected(pill, key == page);
        _ = ShowAsync(keepFocus: true);
    }

    private void ChooseSport()
    {
        var entries = _vm!.Sports.Select(s => new MenuEntry(s, () =>
        {
            _vm.Sport = s;
            _tableLeague = _teamLeague = null;
            _pills["sport"].Content = $"Sport: {s} ▾";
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
        Body.Children.Clear();
        Body.RowDefinitions.Clear();
        Body.ColumnDefinitions.Clear();
        _hero = null; _heroGame = null; _firstCard = null;
        if (!keepFocus) Motion.Pulse(Body);
        switch (_page)
        {
            case "games": await ShowGamesAsync(ticket); break;
            case "nextgame": await ShowNextAsync(ticket); break;
            case "teams": await ShowTeamsAsync(ticket); break;
            case "leagues": ShowLeagues(); break;
            case "standings": await ShowStandingsAsync(ticket); break;
            case "settings": ShowOptions(); break;
        }
        if (ticket != _ticket || !had || focusKey == null) return;
        _ = Dispatcher.BeginInvoke(() => Tv.Descendant<Button>(Body, b => b.Tag as string == focusKey)?.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // ---- Games ------------------------------------------------------------------------------------------------------

    private async Task ShowGamesAsync(int ticket)
    {
        var vm = _vm!;
        foreach (var h in new[] { new GridLength(38), new GridLength(220), new GridLength(1, GridUnitType.Star) })
            Body.RowDefinitions.Add(new RowDefinition { Height = h });

        var days = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var d in vm.Days)
        {
            var day = d;
            var pill = Tv.Button("TvPill", d.Label, () => { vm.Day = day; _ = ShowAsync(keepFocus: true); });
            pill.Tag = "day" + d.Offset;
            Tv.SetSelected(pill, d.Offset == vm.Day.Offset);
            days.Children.Add(pill);
        }
        Body.Children.Add(days);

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

        var leagues = vm.GameLeagues;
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
            scroll.PreviewMouseWheel += (_, e) =>
            {
                if (Keyboard.Modifiers == ModifierKeys.Shift) { scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta); e.Handled = true; }
            };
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

        var card = Tv.Button("TvBase", grid, () =>
        {
            if (g.IsLive && g.HasChannels) _ = _vm!.WatchCommand.ExecuteAsync(g);
            else GameMenu(g);
        });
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

    private void GameMenu(GameItem g)
    {
        var vm = _vm!;
        var entries = g.Channels.Take(12).Select(c => new MenuEntry("Watch on " + c.DisplayName, () => _ = vm.WatchChannelCommand.ExecuteAsync(c))).ToList();
        if (entries.Count == 0) entries.Add(new MenuEntry("None of your channels shows this game"));
        if (g.CanRemind) entries.Add(new MenuEntry("Remind me", () => _ = vm.RemindCommand.ExecuteAsync(g)));
        if (g.ScoreHidden) entries.Add(new MenuEntry("Show score", () => { g.ScoreHidden = false; _ = ShowAsync(keepFocus: true); }));
        entries.Add(new MenuEntry((g.HomeFavourite ? "Stop following " : "Follow ") + g.Home, () => vm.ToggleTeamCommand.Execute(g.Home)));
        entries.Add(new MenuEntry((g.AwayFavourite ? "Stop following " : "Follow ") + g.Away, () => vm.ToggleTeamCommand.Execute(g.Away)));
        TvMenu.Show($"{g.Home} v {g.Away}", entries);
    }

    // ---- Next game -------------------------------------------------------------------------------------------------

    private async Task ShowNextAsync(int ticket)
    {
        var vm = _vm!;
        var stack = new StackPanel { Margin = new Thickness(12, 12, 6, 12) };
        var panel = Panel(Scroll(stack));
        panel.Margin = new Thickness(0, 6, 0, 0);
        Body.Children.Add(panel);
        if (vm.Teams.Count == 0) { stack.Children.Add(Tv.Muted("Follow a team first, under Favourite teams.", 13)); return; }
        stack.Children.Add(Tv.Muted("Looking for the next game…", 13));

        var next = await vm.NextGamesAsync();
        if (ticket != _ticket) return;
        stack.Children.Clear();
        foreach (var (team, g) in next.OrderBy(n => n.Game?.Game.Start ?? DateTimeOffset.MaxValue))
        {
            if (g == null) { stack.Children.Add(Tv.Muted(vm.ScoresProblem ?? $"No game found for {team} in the next three months.", 13).With(margin: new Thickness(4, 0, 0, 10))); continue; }
            var card = NextCard(g);
            _firstCard ??= card;
            stack.Children.Add(card);
        }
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

        var card = Tv.Button("TvBase", content, () =>
        {
            if (g.IsLive && g.HasChannels) _ = _vm!.WatchCommand.ExecuteAsync(g);
            else GameMenu(g);
        });
        card.SetResourceReference(BackgroundProperty, "TvCell");
        Tv.SetRadius(card, new CornerRadius(12));
        card.Padding = new Thickness(16, 12, 16, 12); card.Margin = new Thickness(0, 0, 6, 8);
        card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        card.Tag = "next" + g.Game.Id;
        card.MouseRightButtonUp += (_, e) => { e.Handled = true; GameMenu(g); };
        return card;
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

    private void ShowLeagues()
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
        Body.Children.Add(panel);
    }

    private void ShowOptions()
    {
        var vm = _vm!;
        var stack = new StackPanel { Margin = new Thickness(12, 12, 6, 12), Width = 460, HorizontalAlignment = HorizontalAlignment.Left };
        stack.Children.Add(SwitchRow("Hide scores until asked (spoiler-free)", vm.SpoilerFree, () => vm.SpoilerFree = !vm.SpoilerFree, "spoiler"));
        stack.Children.Add(SwitchRow("Only show my teams' games", vm.OnlyFavourites, () => { vm.OnlyFavourites = !vm.OnlyFavourites; _ = ShowAsync(keepFocus: true); }, "only"));
        stack.Children.Add(SwitchRow("Remind me before my teams play", vm.SportsReminders, () => vm.SportsReminders = !vm.SportsReminders, "remind"));
        var panel = Panel(stack);
        panel.Margin = new Thickness(0, 6, 0, 0);
        Body.Children.Add(panel);
    }

    // ---- Favourite teams --------------------------------------------------------------------------------------------

    private async Task ShowTeamsAsync(int ticket)
    {
        var vm = _vm!;
        var leagues = vm.Leagues;
        _teamLeague ??= leagues.FirstOrDefault();
        Body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(223) });
        Body.ColumnDefinitions.Add(new ColumnDefinition());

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
        Body.Children.Add(sidePanel);

        var main = new StackPanel { Margin = new Thickness(12, 12, 6, 12) };
        var mainPanel = Panel(Scroll(main));
        mainPanel.Margin = new Thickness(0, 6, 0, 0);
        Grid.SetColumn(mainPanel, 1);
        Body.Children.Add(mainPanel);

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

        if (_teamLeague == null) return;
        var rows = await vm.StandingsForAsync(_teamLeague);
        if (ticket != _ticket) return;
        main.Children.Remove(note);
        if (rows.Count == 0)
        {
            main.Children.Add(Tv.Muted("No team list for this competition. Follow a team from one of its games instead.", 12));
            return;
        }
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (var r in rows.OrderBy(r => r.Team))
        {
            var content = new DockPanel();
            var badge = new Grid { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) };
            badge.Children.Add(LogoImage.For(r.Logo, 40, Stretch.Uniform));
            DockPanel.SetDock(badge, Dock.Left);
            content.Children.Add(badge);
            var followed = vm.IsFavouriteTeam(r.Team);
            var star = Tv.Text(followed ? "★" : "☆", 14, brush: followed ? "TvAccent" : null, opacity: followed ? 1 : 0.65).With(v: VerticalAlignment.Center);   // an empty star follows the highlight
            DockPanel.SetDock(star, Dock.Right);
            content.Children.Add(star);
            content.Children.Add(Tv.Text(r.Team, 12).With(v: VerticalAlignment.Center));
            var button = Tv.Button("TvBase", content, () => vm.ToggleTeamCommand.Execute(r.Team));
            button.SetResourceReference(BackgroundProperty, "TvCell");
            Tv.SetRadius(button, new CornerRadius(8));
            button.Height = 32; button.Padding = new Thickness(10, 0, 10, 0); button.Margin = new Thickness(0, 0, 6, 4);
            button.Tag = "team" + r.Team;
            grid.Children.Add(button);
        }
        main.Children.Add(grid);
    }

    // ---- Standings ---------------------------------------------------------------------------------------------------

    private async Task ShowStandingsAsync(int ticket)
    {
        var vm = _vm!;
        var leagues = vm.Leagues;
        _tableLeague ??= leagues.FirstOrDefault();
        Body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        Body.RowDefinitions.Add(new RowDefinition());
        if (_tableLeague == null) return;

        var pick = Tv.Button("TvPill", _tableLeague.Name + " ▾", () => TvMenu.Show("Competition",
            leagues.Select(l => new MenuEntry(l.Name, () => { _tableLeague = l; _ = ShowAsync(keepFocus: true); }, Ticked: l == _tableLeague)).ToList()));
        pick.Tag = "pick";
        pick.HorizontalAlignment = HorizontalAlignment.Left; pick.VerticalAlignment = VerticalAlignment.Center;
        Body.Children.Add(pick);

        var table = new DockPanel { Margin = new Thickness(12, 8, 12, 8) };
        var panel = Panel(table);
        Grid.SetRow(panel, 1);
        Body.Children.Add(panel);
        var note = Tv.Muted("Loading table…", 12);
        table.Children.Add(note);

        var rows = await vm.StandingsForAsync(_tableLeague);
        if (ticket != _ticket) return;
        if (rows.Count == 0) { note.Text = "No table for this competition, or the score service could not be reached."; return; }
        table.Children.Clear();

        static Grid Line(string rank, UIElement? badge, string team, FontWeight weight, params string[] numbers)
        {
            var g = new Grid { Height = 26 };
            void Column(double width) => g.ColumnDefinitions.Add(new ColumnDefinition { Width = width > 0 ? new GridLength(width) : new GridLength(1, GridUnitType.Star) });
            Column(34); Column(26); Column(230);
            foreach (var _ in numbers) Column(40);
            Column(0);
            void Put(UIElement e, int column) { System.Windows.Controls.Grid.SetColumn(e, column); g.Children.Add(e); }
            Put(Tv.Text(rank, 12).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center), 0);
            if (badge != null) Put(badge, 1);
            Put(Tv.Text(team, 12).With(v: VerticalAlignment.Center), 2);
            for (var i = 0; i < numbers.Length; i++)
                Put(Tv.Text(numbers[i], 12, i == numbers.Length - 1 ? weight : null).With(v: VerticalAlignment.Center, h: HorizontalAlignment.Center), 3 + i);
            return g;
        }

        var header = Line("#", null, "", FontWeights.Bold, "P", "W", "D", "L", "Pts");
        header.Opacity = 0.65;
        DockPanel.SetDock(header, Dock.Top);
        table.Children.Add(header);
        var body = new StackPanel();
        foreach (var r in rows)
        {
            var badge = new Grid { Width = 16, Height = 16 };
            badge.Children.Add(LogoImage.For(r.Logo, 40, Stretch.Uniform));
            var line = Line(r.Rank.ToString(), badge, r.Team, FontWeights.Bold,
                r.Played.ToString(), r.Won.ToString(), r.Drawn.ToString(), r.Lost.ToString(), r.Points);
            var button = Tv.Button("TvBase", line, () => vm.ToggleTeamCommand.Execute(r.Team));
            button.SetResourceReference(Control.BackgroundProperty, vm.IsFavouriteTeam(r.Team) ? "TvTrack" : "TvWashFaint");
            button.Margin = new Thickness(0, 0, 0, 3);
            button.Tag = "row" + r.Team;
            body.Children.Add(button);
        }
        table.Children.Add(Scroll(body));
    }

    // ---- Keys ---------------------------------------------------------------------------------------------------------

    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (key == Key.Up && Pills.IsKeyboardFocusWithin) { (Window.GetWindow(this) as ShellWindow)?.GoToNav(); return true; }
        if (key == Key.Apps && _heroGame != null) { GameMenu(_heroGame); return true; }
        return false;
    }

    public bool HandleBack()
    {
        if (_page == "games") return false;
        Go("games");
        Tv.FocusLater(_pills["games"]);
        return true;
    }

    public void FocusDefault()
    {
        if (_firstCard != null) _firstCard.Focus();
        else if (_pills.TryGetValue(_page, out var pill)) pill.Focus();
    }

    public void Debug(string what)
    {
        if (what.StartsWith("sample=")) { _vm!.SampleFolder = what[7..]; _ = ShowAsync(keepFocus: false); }
        else if (what == "focus") FocusDefault();
        else if (_pills.ContainsKey(what)) Go(what);
    }
}
