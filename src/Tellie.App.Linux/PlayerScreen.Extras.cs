using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tellie.App.Controls;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.App.ViewModels;
using Tellie.Core.Models;
using Tellie.Core.Settings;
using Tellie.Core.Sports;

namespace Tellie.App.Linux;

/// <summary>The volume slider and the Scoreboard (scores and a small league table over one side of the picture).</summary>
public sealed partial class PlayerScreen
{
    // ---- Volume ------------------------------------------------------------------------------------------------

    private readonly Slider _slider = new() { Orientation = Orientation.Vertical, Minimum = 0, Maximum = 150, Height = 120, SmallChange = 5, LargeChange = 10, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border _volumePanel = new() { Width = ButtonSize, Height = 140, Padding = new Thickness(0, 10), CornerRadius = new CornerRadius(10), Background = Fill("#1C1A24"), IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private bool _volumeOpen, _settingSlider;

    internal bool VolumeOpen => _volumeOpen;

    /// <summary>The slider stands above the volume button, taking no room in the row.</summary>
    private Control BuildVolumePanel()
    {
        _slider.Classes.Add("volume");
        _slider.ValueChanged += (_, e) =>
        {
            if (_settingSlider) return;
            _vm.Muted = false;
            _vm.Volume = (int)Math.Round(e.NewValue);
            Restart();
        };
        _volumePanel.Child = _slider;
        LayoutUpdated += (_, _) => PlaceVolume();
        return _volumePanel;
    }

    private void SetSlider()
    {
        // Always, even while it has the focus or the pointer: the wheel changes the volume then too.
        _settingSlider = true;
        _slider.Value = _vm.Muted ? 0 : _vm.Volume;
        _settingSlider = false;
    }

    private void PlaceVolume()
    {
        if (!_volumeOpen || _muteButton?.TranslatePoint(default, this) is not { } at) return;
        var margin = new Thickness(Math.Max(0, at.X), Math.Max(0, at.Y - 8 - _volumePanel.Height), 0, 0);
        if (_volumePanel.Margin != margin) _volumePanel.Margin = margin;
    }

    private void ToggleVolume()
    {
        _volumeOpen = !_volumeOpen;
        _volumePanel.IsVisible = _volumeOpen;
        if (!_volumeOpen) return;
        SetSlider();
        PlaceVolume();
        Tv.FocusLater(_slider);
    }

    private void CloseVolume()
    {
        if (_volumeOpen) ToggleVolume();
    }

    /// <summary>A click anywhere else puts the volume slider away.</summary>
    private void OnPressOutsideVolume(object? sender, PointerPressedEventArgs e)
    {
        if (!_volumeOpen) return;
        var onButton = false;
        for (var at = e.Source as Visual; at != null && at != this; at = at.GetVisualParent())
        {
            if (at == _volumePanel || at == _muteButton) return;
            onButton |= at is Button;
        }
        CloseVolume();
        if (onButton) return;
        e.Handled = true; // on the picture it only closes the slider; the bar stays,
        Restart(); // for as long again
    }

    // ---- The Scoreboard -----------------------------------------------------------------------------------------

    private readonly DispatcherTimer _score = new() { Interval = TimeSpan.FromSeconds(60) };
    private Button? _scoreButton;
    private int _scoreTicket;
    /// <summary>The Scoreboard is switched on for what is playing; it stays hidden until its first update has been drawn (<see cref="_scoreReady"/>).</summary>
    private bool _scoreOn, _scoreReady;
    private long _scoreFor;

    private readonly Border _scorePanel = new() { IsVisible = false, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 52, 6, 96), Padding = new Thickness(6, 8), CornerRadius = new CornerRadius(10) };
    private readonly LayoutTransformControl _scoreScale = new();
    private readonly StackPanel _scoreBody = new() { Width = 222 };

    private static readonly IBrush ScoreRowBack = Fill("#26FFFFFF");
    private static readonly IBrush ScoreWatchBack = Fill("#4DFFFFFF");
    private static readonly IBrush ScoreMuted = Fill("#B3FFFFFF");

    internal Border ScorePanel => _scorePanel;

    private Control BuildScorePanel()
    {
        // Shrinks to fit between the top of the picture and the controls, rather than running under them.
        _scoreScale.Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Top, Child = _scoreBody };
        _scorePanel.Child = _scoreScale;
        return _scorePanel;
    }

    private bool ScoreboardShowing(AppSettings s) =>
        s.ScoreboardOn && s.ScoreboardButton && _vm.Playback.Current?.Kind == PlaybackKind.Live;

    private void SetUpScoreboard() => _score.Tick += (_, _) => { if (_active && _scoreOn) _ = RefreshScoreboardAsync(); };

    /// <summary>The football button beside Record: lit while the Scoreboard is up.</summary>
    private void ScoreboardButton(Panel row, bool live)
    {
        if (!live || !Settings.Current.ScoreboardButton) { _scoreButton = null; return; }
        _scoreButton = Control(row, Icon(Icons.Sports, 13), Scoreboard.Name + ": scores and the league table", ToggleScoreboard);
        StyleScoreboardButton();
    }

    /// <summary>The same as the Record button when off; filled purple while the Scoreboard shows, as Record goes red while recording.</summary>
    private void StyleScoreboardButton()
    {
        if (_scoreButton == null) return;
        var on = Settings.Current.ScoreboardOn;
        _scoreButton.Classes.Set("purple", on);
        ToolTip.SetTip(_scoreButton, on ? "Hide the " + Scoreboard.Name.ToLowerInvariant() : Scoreboard.Name + ": scores and the league table");
    }

    private void ToggleScoreboard()
    {
        var on = !Settings.Current.ScoreboardOn;
        Settings.Update(s => s.ScoreboardOn = on);
        ApplyScoreboard();
        RefreshButtons();
    }

    private void PlaceScoreboard(AppSettings s)
    {
        _scorePanel.HorizontalAlignment = s.ScoreboardSide == "Left" ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _scorePanel.VerticalAlignment = s.ScoreboardHeight switch { "Top" => VerticalAlignment.Top, "Middle" => VerticalAlignment.Center, _ => VerticalAlignment.Bottom };
        _scoreScale.LayoutTransform = new ScaleTransform(s.ScoreboardScale, s.ScoreboardScale);
    }

    /// <summary>Shows or hides the panel to match the settings and what is playing, and starts or stops its updates.</summary>
    internal void ApplyScoreboard()
    {
        var s = Settings.Current;
        var on = _active && ScoreboardShowing(s);
        // Nothing is shown until the scores have arrived: not an empty panel, and not the last channel's board.
        var channelId = _vm.Playback.Current?.Channel?.Id ?? 0;
        if (!on || !_scoreOn || channelId != _scoreFor) _scoreReady = false;
        _scoreOn = on; _scoreFor = channelId;
        _scorePanel.IsVisible = on && _scoreReady;
        StyleScoreboardButton();
        if (!on) { _score.Stop(); _scoreTicket++; return; }
        PlaceScoreboard(s);
        _score.Interval = TimeSpan.FromSeconds(Math.Clamp(s.ScoreboardRefreshSeconds, 15, 600));
        _score.Start();
        _ = RefreshScoreboardAsync();
    }

    /// <summary>Draws the panel with invented clubs, for screenshots: nothing is fetched.</summary>
    internal void PeekScoreboard()
    {
        var s = Settings.Current;
        _scorePanel.IsVisible = true;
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
        _scorePanel.IsVisible = true;
    }

    private async Task RefreshScoreboardAsync()
    {
        var ticket = ++_scoreTicket;
        var channel = _vm.Playback.Current?.Channel;
        try
        {
            var view = await Service<ScoreboardService>().LoadAsync(channel);
            if (ticket != _scoreTicket) return; // another channel, or switched off, while this was loading
            DrawScoreboard(view, Settings.Current);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException)
        {
            if (ticket == _scoreTicket) DrawScoreboard(new ScoreboardView("", new(), new(), new(), "Could not get the scores."), Settings.Current);
        }
    }

    private void DrawScoreboard(ScoreboardView view, AppSettings s)
    {
        // Mostly see-through: just enough shade behind the writing to read it over any picture.
        var alpha = (byte)(255 * Math.Clamp(s.ScoreboardOpacity, 20, 100) / 100.0 * 0.85);
        _scorePanel.Background = new SolidColorBrush(Color.FromArgb(alpha, 8, 10, 24));
        _scoreBody.Children.Clear();

        if (view.LeagueName.Length > 0)
            _scoreBody.Children.Add(Line(view.LeagueName, 13, FontWeight.SemiBold, null, new Thickness(2, 0, 0, 6)));
        foreach (var line in view.Scores) _scoreBody.Children.Add(ScoreRow(line));
        if (view.Table.Count > 0)
        {
            if (view.Scores.Count > 0) _scoreBody.Children.Add(new Border { Height = 8 });
            if (view.TableIsLive) _scoreBody.Children.Add(Line("Live table, as the scores stand", 10.5, FontWeight.Normal, ScoreMuted, new Thickness(2, 0, 0, 3)));
            _scoreBody.Children.Add(TableHeader());
            foreach (var row in view.Table) _scoreBody.Children.Add(TableRow(row));
        }
        if (view.Others.Count > 0)
        {
            _scoreBody.Children.Add(Line("Other games", 11, FontWeight.SemiBold, ScoreMuted, new Thickness(2, 10, 0, 4)));
            foreach (var line in view.Others) _scoreBody.Children.Add(ScoreRow(line));
        }
        if (view.Note.Length > 0) _scoreBody.Children.Add(Line(view.Note, 12, FontWeight.Normal, ScoreMuted, new Thickness(2, 0, 0, 0)));
        _scoreReady = true;
        if (_scoreOn) _scorePanel.IsVisible = true;
    }

    private static TextBlock Line(string text, double size, FontWeight weight, IBrush? brush, Thickness margin) => new()
    {
        Text = text, FontSize = size, FontWeight = weight, Foreground = brush ?? White, Margin = margin,
        TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border ScoreRow(ScoreLine line) => new()
    {
        Child = Line(line.Text, 11.5, line.Watching ? FontWeight.Bold : FontWeight.Normal, null, default),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 3), Margin = new Thickness(0, 0, 0, 3),
        Background = line.Watching ? ScoreWatchBack : ScoreRowBack,
    };

    private static Grid TableGrid() => new() { ColumnDefinitions = new ColumnDefinitions("20,*,22,30,28"), Margin = new Thickness(0, 0, 0, 2) };

    private static Grid TableHeader()
    {
        var grid = TableGrid();
        grid.Margin = new Thickness(7, 0, 6, 3);
        var heads = new[] { "", "", "P", "GD", "Pts" };
        for (var i = 0; i < heads.Length; i++)
        {
            var t = Line(heads[i], 10, FontWeight.Normal, ScoreMuted, default);
            if (i >= 2) t.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(t, i); grid.Children.Add(t);
        }
        return grid;
    }

    private static Border TableRow(TableLine r)
    {
        var grid = TableGrid();
        grid.Margin = default;
        var weight = r.Highlight ? FontWeight.Bold : FontWeight.Normal;
        void Cell(string text, int column, bool right, Thickness margin = default)
        {
            var t = Line(text, 11.5, weight, null, margin);
            if (right) t.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(t, column); grid.Children.Add(t);
        }
        Cell(r.Rank.ToString(), 0, false);
        Cell(r.Team, 1, false, new Thickness(0, 0, 4, 0));
        Cell(r.Played.ToString(), 2, true);
        Cell(r.GoalDiff, 3, true);
        Cell(r.Points, 4, true);

        // The coloured edge marks promotion, play-offs and relegation places, as in SportsHub.
        IBrush edge = Brushes.Transparent;
        if (r.ZoneColour.Length > 0 && Color.TryParse(r.ZoneColour.StartsWith('#') ? r.ZoneColour : "#" + r.ZoneColour, out var colour))
            edge = new SolidColorBrush(colour);
        return new Border
        {
            Child = grid, CornerRadius = new CornerRadius(7), Padding = new Thickness(4, 2, 6, 2), Margin = new Thickness(0, 0, 0, 2),
            Background = r.Highlight ? ScoreWatchBack : ScoreRowBack, BorderBrush = edge, BorderThickness = new Thickness(3, 0, 0, 0),
        };
    }
}
