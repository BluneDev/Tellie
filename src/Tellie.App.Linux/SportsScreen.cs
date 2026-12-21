using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellie.App.ViewModels;
using Tellie.Core.Sports;

namespace Tellie.App.Linux;

/// <summary>SportsHub: what is on now and next, the games of a day, league tables, and which competitions and teams are followed.</summary>
public sealed class SportsScreen : Grid
{
    private readonly SportsViewModel _vm;
    private readonly StackPanel _body = new() { Spacing = 4 };
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly StackPanel _options = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 6) };
    private readonly Dictionary<string, Button> _tabButtons = new();
    private string _page = "home";
    private int _ticket;
    private League? _tableLeague;
    private string _query = "";
    private CancellationTokenSource? _typing;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(60) };

    private static readonly (string Key, string Title)[] Pages = { ("home", "Home"), ("games", "Games"), ("later", "Fixtures"), ("tables", "Tables"), ("following", "Following") };

    public SportsScreen(SportsViewModel vm)
    {
        _vm = vm;
        RowDefinitions = new RowDefinitions("Auto,Auto,*");
        Margin = new Thickness(24, 8, 24, 12);

        foreach (var (key, title) in Pages)
        {
            var b = new Button { Content = title, Padding = new Thickness(18, 8) };
            b.Classes.Add("action");
            var k = key;
            b.Click += (_, _) => Go(k);
            _tabButtons[key] = b;
            _tabs.Children.Add(b);
        }
        Children.Add(_tabs);
        SetRow(_options, 1); Children.Add(_options);
        var scroll = new ScrollViewer { Content = _body };
        SetRow(scroll, 2); Children.Add(scroll);

        vm.Changed += () => Show();
        _refresh.Tick += (_, _) => { if (IsVisible && _page == "home") Show(); };
        AttachedToVisualTree += (_, _) => { _refresh.Start(); Show(); Dispatcher.UIThread.Post(() => _tabButtons[_page].Focus()); };
        DetachedFromVisualTree += (_, _) => _refresh.Stop();
    }

    // ---- small builders -------------------------------------------------------------

    private static TextBlock Txt(string text, double size = 15, string brush = "TextBrush", bool bold = false, bool wrap = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        t.Bind(TextBlock.ForegroundProperty, t.GetResourceObservable(brush));
        return t;
    }

    private static TextBlock Heading(string text)
    {
        var h = Txt(text, 14, "Accent", true);
        h.Margin = new Thickness(2, 12, 0, 4);
        return h;
    }

    private static Button Pill(string text, Action click, bool chosen = false)
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 6) };
        b.Classes.Add("action");
        if (chosen) b.Classes.Add("chosen");
        b.Click += (_, _) => click();
        return b;
    }

    private static Border Row(Control child, Action? activate)
    {
        var row = new Border { Focusable = true, Padding = new Thickness(16, 9), CornerRadius = new CornerRadius(8), Child = child };
        row.Classes.Add("setting");
        if (activate != null)
        {
            row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { activate(); e.Handled = true; } };
            row.PointerPressed += (_, e) => { row.Focus(); activate(); e.Handled = true; };
        }
        return row;
    }

    private void Go(string page)
    {
        _page = page;
        Show();
    }

    private void Message(string text) { _body.Children.Add(Txt(text, 16, "Dim", wrap: true)); }

    // ---- paging ---------------------------------------------------------------------

    private async void Show()
    {
        var ticket = ++_ticket;
        foreach (var (k, b) in _tabButtons) b.Classes.Set("chosen", k == _page);
        BuildOptions();
        try
        {
            var fill = new StackPanel { Spacing = 4 };
            fill.Children.Add(Txt("Loading…", 15, "Dim"));
            _body.Children.Clear(); _body.Children.Add(fill);
            var made = new StackPanel { Spacing = 4 };
            switch (_page)
            {
                case "home": await HomeAsync(made); break;
                case "games": await GamesAsync(made); break;
                case "later": await LaterAsync(made); break;
                case "tables": await TablesAsync(made); break;
                default: await FollowingAsync(made); break;
            }
            if (ticket != _ticket) return;
            _body.Children.Clear();
            foreach (var c in made.Children.ToList()) { made.Children.Remove(c); _body.Children.Add(c); }
            if (_body.Children.Count == 0) Message("Nothing to show.");
            if (_vm.ScoresProblem is { Length: > 0 } p && _page != "following") _body.Children.Insert(0, Txt(p, 13, "Dim", wrap: true));
        }
        catch (Exception ex)
        {
            if (ticket != _ticket) return;
            _body.Children.Clear();
            Message("Could not load this page: " + ex.Message);
        }
    }

    private void BuildOptions()
    {
        _options.Children.Clear();
        _options.Children.Add(Pill(_vm.Sport + " ▾", async () =>
        {
            var pick = await MenuDialog.ShowAsync("Sport", _vm.Sports);
            if (pick is { } n) { _vm.Sport = _vm.Sports[n]; _tableLeague = null; Show(); }
        }));
        if (_page is "games")
            _options.Children.Add(Pill(_vm.Day.Label + " ▾", async () =>
            {
                var pick = await MenuDialog.ShowAsync("Day", _vm.Days.Select(d => d.Label).ToList());
                if (pick is { } n) { _vm.Day = _vm.Days[n]; Show(); }
            }));
        if (_page is "games" or "later")
            _options.Children.Add(Pill(_vm.OnlyFavourites ? "My teams only: on" : "My teams only: off", () => { _vm.OnlyFavourites = !_vm.OnlyFavourites; Show(); }, _vm.OnlyFavourites));
        if (_page is "home" or "games" or "later")
            _options.Children.Add(Pill(_vm.SpoilerFree ? "No spoilers: on" : "No spoilers: off", () => _vm.SpoilerFree = !_vm.SpoilerFree, _vm.SpoilerFree));
    }

    // ---- games ----------------------------------------------------------------------

    private Border GameRow(GameItem g, bool showLeague = true)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("150,*,Auto") };
        var when = Txt(g.When, 13, g.IsLive ? "Accent" : "Dim", g.IsLive);
        when.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(when);

        var teams = new StackPanel { Spacing = 1 };
        var line = Txt($"{(g.HomeFavourite ? "★ " : "")}{g.Home}  {g.HomeScore}  v  {g.AwayScore}  {(g.AwayFavourite ? "★ " : "")}{g.Away}".Replace("    ", "  "), 16, "TextBrush", true);
        teams.Children.Add(line);
        var sub = (showLeague ? g.League : "") + (g.Venue.Length > 0 ? (showLeague ? " · " : "") + g.Venue : "");
        if (sub.Length > 0) teams.Children.Add(Txt(sub, 12, "Dim"));
        Grid.SetColumn(teams, 1); grid.Children.Add(teams);

        var where = g.HasChannels ? (g.ChannelsAreGuesses ? "Maybe " : "") + g.ChannelsText : g.Broadcasts;
        var w = Txt(where, 12, g.HasChannels ? "Accent" : "Dim");
        w.VerticalAlignment = VerticalAlignment.Center; w.MaxWidth = 320;
        Grid.SetColumn(w, 2); grid.Children.Add(w);
        return Row(grid, () => _ = GameMenuAsync(g));
    }

    /// <summary>"Home 2 v 1 Away"; before kick-off there are no scores to show, only "Home v Away".</summary>
    public static string Line(GameItem g)
    {
        var home = (g.HomeFavourite ? "â˜… " : "") + g.Home; var away = g.Away + (g.AwayFavourite ? " â˜…" : "");
        return g.Game.State == GameState.Pre ? $"{home}  v  {away}" : $"{home}  {g.HomeScore}  v  {g.AwayScore}  {away}";
    }

    /// <summary>The options for a game, in the order shown.</summary>
    public static List<string> MenuFor(GameItem g)
    {
        var list = new List<string>();
        foreach (var c in g.Channels) list.Add("Watch on " + c.DisplayName);
        if (g.CanRemind) list.Add("Remind me");
        if (g.ScoreHidden) list.Add("Show score");
        if (list.Count == 0) list.Add("No channel of yours shows this game");
        return list;
    }

    private async Task GameMenuAsync(GameItem g)
    {
        var options = MenuFor(g);
        var pick = await MenuDialog.ShowAsync($"{g.Home} v {g.Away}", options);
        if (pick is not { } n) return;
        var text = options[n];
        if (text.StartsWith("Watch on ")) _vm.WatchChannelCommand.Execute(g.Channels[n]);
        else if (text == "Remind me") _vm.RemindCommand.Execute(g);
        else if (text == "Show score") g.ScoreHidden = false;
    }

    private async Task HomeAsync(StackPanel into)
    {
        var featured = _vm.FeaturedAsync();
        var next = _vm.Teams.Count > 0 ? _vm.NextGamesAsync() : Task.FromResult(new List<(string Team, GameItem? Game)>());
        await Task.WhenAll(featured, next);
        if (next.Result.Count > 0)
        {
            into.Children.Add(Heading("Your teams, next game"));
            foreach (var (team, game) in next.Result)
            {
                if (game != null) into.Children.Add(GameRow(game));
                else into.Children.Add(Row(Txt(team + " · no game found soon", 15, "Dim"), null));
            }
        }
        if (featured.Result.Count > 0)
        {
            into.Children.Add(Heading("Worth watching in " + _vm.Sport));
            foreach (var g in featured.Result) into.Children.Add(GameRow(g));
        }
        if (into.Children.Count == 0) into.Children.Add(Txt("Follow some teams and competitions on the Following page, and their games show here.", 16, "Dim", wrap: true));
    }

    private async Task GamesAsync(StackPanel into)
    {
        foreach (var league in _vm.GameLeagues)
        {
            var games = await _vm.GamesForAsync(league);
            if (games.Count == 0) continue;
            into.Children.Add(Heading(league.Name));
            foreach (var g in games) into.Children.Add(GameRow(g, showLeague: false));
        }
        if (into.Children.Count == 0) into.Children.Add(Txt("No games on " + _vm.Day.Label.ToLowerInvariant() + " in " + _vm.Sport + ". Try another day or competition.", 16, "Dim", wrap: true));
    }

    private async Task LaterAsync(StackPanel into)
    {
        var leagues = _vm.FollowedLeagues.Where(l => l.Sport == _vm.Sport).ToList();
        if (leagues.Count == 0) leagues = _vm.GameLeagues;
        var games = await _vm.UpcomingAsync(leagues);
        DateTime? day = null;
        foreach (var g in games)
        {
            var d = g.Game.Start.LocalDateTime.Date;
            if (d != day) { day = d; into.Children.Add(Heading(d.ToString("dddd d MMMM"))); }
            into.Children.Add(GameRow(g));
        }
        if (games.Count == 0) into.Children.Add(Txt("No fixtures in the next fortnight.", 16, "Dim"));
    }

    // ---- tables ---------------------------------------------------------------------

    private async Task TablesAsync(StackPanel into)
    {
        var leagues = _vm.Leagues.Where(EspnTable).ToList();
        if (leagues.Count == 0) { into.Children.Add(Txt("No tables for " + _vm.Sport + ".", 16, "Dim")); return; }
        if (_tableLeague == null || !leagues.Contains(_tableLeague)) _tableLeague = leagues[0];
        var picker = Pill(_tableLeague.Name + " ▾", async () =>
        {
            var pick = await MenuDialog.ShowAsync("Competition", leagues.Select(l => l.Name).ToList());
            if (pick is { } n) { _tableLeague = leagues[n]; Show(); }
        });
        picker.HorizontalAlignment = HorizontalAlignment.Left; picker.Margin = new Thickness(0, 0, 0, 6);
        into.Children.Add(picker);

        var rows = await _vm.StandingsForAsync(_tableLeague);
        if (rows.Count == 0) { into.Children.Add(Txt("No table available.", 16, "Dim")); return; }
        var f1 = _tableLeague.Key == "racing/f1";
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("56,*,50,50,50,50,60,60"), Margin = new Thickness(16, 0) };
        var titles = f1 ? new[] { "#", "Driver", "", "", "", "", "", "Pts" } : new[] { "#", "Team", "P", "W", "D", "L", "GD", "Pts" };
        for (var i = 0; i < titles.Length; i++)
        {
            var h = Txt(titles[i], 12, "Dim", true);
            if (i != 1) h.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(h, i); head.Children.Add(h);
        }
        into.Children.Add(head);
        string? group = null;
        foreach (var r in rows)
        {
            if (r.Group != group && r.Group.Length > 0) { group = r.Group; into.Children.Add(Heading(r.Group)); }
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("56,*,50,50,50,50,60,60") };
            var followed = _vm.IsFavouriteTeam(r.Team);
            var cells = f1
                ? new[] { r.Rank.ToString(), (followed ? "★ " : "") + r.Team, "", "", "", "", "", r.Points }
                : new[] { r.Rank.ToString(), (followed ? "★ " : "") + r.Team, r.Played.ToString(), r.Won.ToString(), r.Drawn.ToString(), r.Lost.ToString(), r.GoalDiff, r.Points };
            for (var i = 0; i < cells.Length; i++)
            {
                var t = Txt(cells[i], 15, i == 1 ? "TextBrush" : "Dim", i is 1 or 7);
                if (i != 1) t.HorizontalAlignment = HorizontalAlignment.Right;
                if (i == 1) t.Margin = new Thickness(14, 0, 0, 0);
                Grid.SetColumn(t, i); grid.Children.Add(t);
            }
            var team = r.Team;
            into.Children.Add(Row(grid, () => _vm.ToggleTeamCommand.Execute(team)));
        }
        into.Children.Add(Txt("Enter on a row follows or drops that team.", 12, "Dim"));
    }

    private static bool EspnTable(League l) => SportsViewModel.HasTable(l);

    // ---- following ------------------------------------------------------------------

    private async Task FollowingAsync(StackPanel into)
    {
        into.Children.Add(Heading("Competitions in " + _vm.Sport));
        foreach (var l in _vm.Leagues)
        {
            var on = _vm.IsFavouriteLeague(l);
            var league = l;
            into.Children.Add(Row(Switch(l.Name, on), () => _vm.ToggleFavouriteLeagueCommand.Execute(league)));
        }

        into.Children.Add(Heading("Teams"));
        foreach (var t in _vm.Teams)
        {
            var team = t;
            into.Children.Add(Row(Switch(t, true), () => _vm.ToggleTeamCommand.Execute(team)));
        }
        if (_vm.Teams.Count == 0) into.Children.Add(Txt("No teams followed yet. Search for one below.", 14, "Dim"));

        var box = new TextBox { Text = _query, Watermark = "Find a team to follow…", Margin = new Thickness(0, 8, 0, 4), MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left };
        var results = new StackPanel { Spacing = 4 };
        box.TextChanged += (_, _) =>
        {
            _query = box.Text ?? "";
            _typing?.Cancel();
            var cts = _typing = new CancellationTokenSource();
            _ = SearchAsync(results, _query, cts.Token);
        };
        into.Children.Add(box);
        into.Children.Add(results);
        if (_query.Length > 1) await SearchAsync(results, _query, CancellationToken.None);

        into.Children.Add(Heading("Reminders"));
        into.Children.Add(Row(Switch("Remind me before games I ask about", _vm.SportsReminders), () => _vm.SportsReminders = !_vm.SportsReminders));
        into.Children.Add(Row(Switch("No spoilers: hide scores until I choose to see them", _vm.SpoilerFree), () => _vm.SpoilerFree = !_vm.SpoilerFree));
    }

    private async Task SearchAsync(StackPanel results, string query, CancellationToken ct)
    {
        try
        {
            if (ct.CanBeCanceled) await Task.Delay(400, ct);
            if (query.Trim().Length < 2) { results.Children.Clear(); return; }
            var hits = await _vm.SearchTeamsAsync(query.Trim());
            if (ct.IsCancellationRequested) return;
            Dispatcher.UIThread.Post(() =>
            {
                results.Children.Clear();
                foreach (var h in hits.Take(10))
                {
                    var hit = h;
                    results.Children.Add(Row(Switch($"{h.Name}  ·  {h.Competition}", _vm.IsFavouriteTeam(h.Name)), () => { _vm.ToggleFound(hit); }));
                }
                if (hits.Count == 0) results.Children.Add(Txt("No team found.", 14, "Dim"));
            });
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private static Control Switch(string label, bool on)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        g.Children.Add(Txt(label, 15));
        var s = Txt(on ? "On" : "Off", 14, on ? "Accent" : "Dim", on);
        Grid.SetColumn(s, 1); g.Children.Add(s);
        return g;
    }
}
