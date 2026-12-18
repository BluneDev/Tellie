using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Tellie.App.Controls;
using Tellie.App.Services;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Core.Sports;
using Microsoft.Extensions.DependencyInjection;

namespace Tellie.App.Views;

/// <summary>The Scoreboard: scores and a small league table over one side of the picture, from the football button beside Record.</summary>
public sealed partial class PlayerView
{
    private readonly DispatcherTimer _score = new() { Interval = TimeSpan.FromSeconds(60) };
    private Button? _scoreButton;
    private int _scoreTicket;
    /// <summary>The Scoreboard is switched on for what is playing; it stays hidden until its first update has been drawn (<see cref="_scoreReady"/>).</summary>
    private bool _scoreOn, _scoreReady;
    private long _scoreFor;

    private static readonly Brush ScoreRowBack = Frozen(Color.FromArgb(0x26, 255, 255, 255));
    private static readonly Brush ScoreWatchBack = Frozen(Color.FromArgb(0x4D, 255, 255, 255));
    private static readonly Brush ScoreMuted = Frozen(Color.FromArgb(0xB3, 255, 255, 255));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private bool ScoreboardShowing(AppSettings s) =>
        s.ScoreboardOn && s.ScoreboardButton && _vm?.Playback.Current?.Kind == PlaybackKind.Live;

    private void SetUpScoreboard() => _score.Tick += (_, _) => { if (_active && _scoreOn) _ = RefreshScoreboardAsync(); };

    /// <summary>The football button beside Record: lit while the Scoreboard is up.</summary>
    private Button? ScoreboardButton(Panel row, bool live)
    {
        if (!live || !Service<SettingsStore>().Current.ScoreboardButton) return _scoreButton = null;
        _scoreButton = Control(row, Tv.Icon(Icons.Sports, 13), Scoreboard.Name + ": scores and the league table", ToggleScoreboard);
        StyleScoreboardButton();
        return _scoreButton;
    }

    private void PlaceScoreboard(AppSettings s) =>
        ScorePanel.VerticalAlignment = s.ScoreboardHeight switch { "Top" => VerticalAlignment.Top, "Middle" => VerticalAlignment.Center, _ => VerticalAlignment.Bottom };

    private static readonly Brush ScoreButtonOn = Frozen(Color.FromRgb(0x9B, 0x6B, 0xF0));

    /// <summary>The same as the Record button when off; filled purple while the Scoreboard shows, as Record goes red while recording.</summary>
    internal void StyleScoreboardButton()
    {
        if (_scoreButton == null) return;
        var on = Service<SettingsStore>().Current.ScoreboardOn;
        if (on) _scoreButton.Background = ScoreButtonOn;
        else _scoreButton.ClearValue(BackgroundProperty);
        _scoreButton.ToolTip = on ? "Hide the " + Scoreboard.Name.ToLowerInvariant() : Scoreboard.Name + ": scores and the league table";
    }

    private void ToggleScoreboard()
    {
        var on = !Service<SettingsStore>().Current.ScoreboardOn;
        Service<SettingsStore>().Update(s => s.ScoreboardOn = on);
        ApplyScoreboard();
        RefreshButtons();
    }

    /// <summary>Shows or hides the panel to match the settings and what is playing, and starts or stops its updates.</summary>
    internal void ApplyScoreboard()
    {
        var s = Service<SettingsStore>().Current;
        var on = _active && ScoreboardShowing(s);
        // Nothing is shown until the scores have arrived: not an empty panel, and not the last channel's board.
        var channelId = _vm?.Playback.Current?.Channel?.Id ?? 0;
        if (!on || !_scoreOn || channelId != _scoreFor) _scoreReady = false;
        _scoreOn = on; _scoreFor = channelId;
        ScorePanel.Visibility = on && _scoreReady ? Visibility.Visible : Visibility.Collapsed;
        StyleScoreboardButton();
        if (!on) { _score.Stop(); _scoreTicket++; return; }
        ScorePanel.HorizontalAlignment = s.ScoreboardSide == "Left" ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ScorePanel.LayoutTransform = new ScaleTransform(s.ScoreboardScale, s.ScoreboardScale);
        PlaceScoreboard(s);
        _score.Interval = TimeSpan.FromSeconds(Math.Clamp(s.ScoreboardRefreshSeconds, 15, 600));
        _score.Start();
        _ = RefreshScoreboardAsync();
    }

    /// <summary>Draws the panel with invented clubs, for screenshots: nothing is fetched.</summary>
    internal void PeekScoreboard()
    {
        Visibility = Visibility.Visible; // nothing is playing in a screenshot
        Show();
        var s = Service<SettingsStore>().Current;
        ScorePanel.Visibility = Visibility.Visible;
        ScorePanel.HorizontalAlignment = s.ScoreboardSide == "Left" ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        ScorePanel.LayoutTransform = new ScaleTransform(s.ScoreboardScale, s.ScoreboardScale);
        PlaceScoreboard(s);
        Competitor C(string id, string name, string abbrev, string? score) => new(id, name, abbrev, score, null, false);
        Game G(string id, GameState st, Competitor h, Competitor a, string status) =>
            new(id, "soccer/eng.2", "Example League", DateTimeOffset.Now.AddHours(1), st, status, h, a, Array.Empty<string>(), null);
        var watching = G("1", GameState.In, C("2", "Northgate Rovers", "NOR", "1"), C("5", "Eastfield United", "EAS", "0"), "63'");
        var scores = Scoreboard.Lines(new[]
        {
            watching,
            G("2", GameState.In, C("3", "Harbour Town", "HAR", "2"), C("4", "Millside City", "MIL", "2"), "78'"),
            G("3", GameState.Post, C("5", "Ashford Athletic", "ASH", "0"), C("6", "Brookvale", "BRO", "3"), "FT"),
            G("4", GameState.Pre, C("7", "Lakeside", "LAK", null), C("8", "Stonebridge", "STO", null), ""),
        }, watching, 8);
        var names = new[] { "Westmoor", "Northgate Rovers", "Harbour Town", "Brookvale", "Eastfield United", "Millside City", "Ashford Athletic", "Lakeside", "Stonebridge", "Redhill" };
        var rows = names.Select((n, i) => new StandingRow(i + 1, n, null, 20, 12 - i / 2, 4, 4 + i / 2, (40 - i * 2).ToString()) { Id = (i + 1).ToString() }).ToList();
        var table = Scoreboard.Table(rows, watching, s.ScoreboardRows);
        DrawScoreboard(new ScoreboardView("Example League", scores, new() { Scoreboard.Line(G("9", GameState.In, C("a", "Greenfield", "GRE", "1"), C("b", "Oakham", "OAK", "1"), "45'+2")) }, table, ""), s);
    }

    private async Task RefreshScoreboardAsync()
    {
        var ticket = ++_scoreTicket;
        var channel = _vm?.Playback.Current?.Channel;
        try
        {
            var view = await Service<ScoreboardService>().LoadAsync(channel);
            if (ticket != _scoreTicket) return; // another channel, or switched off, while this was loading
            DrawScoreboard(view, Service<SettingsStore>().Current);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException)
        {
            if (ticket == _scoreTicket) DrawScoreboard(new ScoreboardView("", new(), new(), new(), "Could not get the scores."), Service<SettingsStore>().Current);
        }
    }

    private void DrawScoreboard(ScoreboardView view, AppSettings s)
    {
        // Mostly see-through: just enough shade behind the writing to read it over any picture.
        var alpha = (byte)(255 * Math.Clamp(s.ScoreboardOpacity, 20, 100) / 100.0 * 0.85);
        ScorePanel.Background = Frozen(Color.FromArgb(alpha, 8, 10, 24));
        ScoreBody.Children.Clear();

        if (view.LeagueName.Length > 0)
            ScoreBody.Children.Add(Text(view.LeagueName, 13, FontWeights.SemiBold, null, new Thickness(2, 0, 0, 6)));
        foreach (var line in view.Scores) ScoreBody.Children.Add(ScoreRow(line));
        if (view.Table.Count > 0)
        {
            if (view.Scores.Count > 0) ScoreBody.Children.Add(new Border { Height = 8 });
            if (view.TableIsLive) ScoreBody.Children.Add(Text("Live table, as the scores stand", 10.5, FontWeights.Normal, ScoreMuted, new Thickness(2, 0, 0, 3)));
            ScoreBody.Children.Add(TableHeader());
            foreach (var row in view.Table) ScoreBody.Children.Add(TableRow(row));
        }
        if (view.Others.Count > 0)
        {
            ScoreBody.Children.Add(Text("Other games", 11, FontWeights.SemiBold, ScoreMuted, new Thickness(2, 10, 0, 4)));
            foreach (var line in view.Others) ScoreBody.Children.Add(ScoreRow(line));
        }
        if (view.Note.Length > 0) ScoreBody.Children.Add(Text(view.Note, 12, FontWeights.Normal, ScoreMuted, new Thickness(2, 0, 0, 0)));
        _scoreReady = true;
        if (_scoreOn) ScorePanel.Visibility = Visibility.Visible;
    }

    private static TextBlock Text(string text, double size, FontWeight weight, Brush? brush, Thickness margin) => new()
    {
        Text = text, FontSize = size, FontWeight = weight, Foreground = brush ?? Brushes.White, Margin = margin,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border ScoreRow(ScoreLine line)
    {
        var text = Text(line.Text, 11.5, line.Watching ? FontWeights.Bold : FontWeights.Normal, null, new Thickness(0));
        return new Border
        {
            Child = text, CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 0, 3),
            Background = line.Watching ? ScoreWatchBack : ScoreRowBack,
        };
    }

    private static readonly GridLength[] TableColumns =
        { new(20), new(1, GridUnitType.Star), new(22), new(30), new(28) };

    private static Grid TableGrid()
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 2) };
        foreach (var width in TableColumns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private static Grid TableHeader()
    {
        var grid = TableGrid();
        grid.Margin = new Thickness(7, 0, 6, 3);
        var heads = new[] { "", "", "P", "GD", "Pts" };
        for (var i = 0; i < heads.Length; i++)
        {
            var t = Text(heads[i], 10, FontWeights.Normal, ScoreMuted, new Thickness(0));
            if (i >= 2) t.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(t, i); grid.Children.Add(t);
        }
        return grid;
    }

    private static Border TableRow(TableLine r)
    {
        var grid = TableGrid();
        grid.Margin = new Thickness(0);
        var weight = r.Highlight ? FontWeights.Bold : FontWeights.Normal;
        void Cell(string text, int column, bool right, Thickness? margin = null)
        {
            var t = Text(text, 11.5, weight, null, margin ?? new Thickness(0));
            if (right) t.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(t, column); grid.Children.Add(t);
        }
        Cell(r.Rank.ToString(), 0, false);
        Cell(r.Team, 1, false, new Thickness(0, 0, 4, 0));
        Cell(r.Played.ToString(), 2, true);
        Cell(r.GoalDiff, 3, true);
        Cell(r.Points, 4, true);

        // The coloured edge marks promotion, play-offs and relegation places, as in SportsHub.
        Brush edge = Brushes.Transparent;
        if (r.ZoneColour.Length > 0)
        {
            try { edge = (Brush)new BrushConverter().ConvertFromString(r.ZoneColour.StartsWith('#') ? r.ZoneColour : "#" + r.ZoneColour)!; }
            catch (FormatException) { /* an odd colour from the service: no edge */ }
        }
        return new Border
        {
            Child = grid, CornerRadius = new CornerRadius(7), Padding = new Thickness(4, 2, 6, 2), Margin = new Thickness(0, 0, 0, 2),
            Background = r.Highlight ? ScoreWatchBack : ScoreRowBack, BorderBrush = edge, BorderThickness = new Thickness(3, 0, 0, 0),
        };
    }
}
