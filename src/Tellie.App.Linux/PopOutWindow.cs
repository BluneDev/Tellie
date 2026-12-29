using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellie.App.Controls;
using Tellie.App.ViewModels;
using Tellie.Core.Settings;
using Tellie.Playback;

namespace Tellie.App.Linux;

/// <summary>
/// The picture in a small window that stays on top of other programs. It shows the same frames as the main window,
/// so popping out never restarts the stream. Drag it anywhere; double-click to go back to the app.
/// </summary>
public sealed class PopOutWindow : Window
{
    private readonly PlayerViewModel _player;
    private readonly SettingsStore _settings;
    private readonly StackPanel _bar;
    private readonly Button _muteButton;
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(600) };

    /// <summary>The user asked to go back to the full player.</summary>
    public event Action? ReturnRequested;

    public PopOutWindow(PlayerViewModel player, PlayerService engine, SettingsStore settings)
    {
        _player = player; _settings = settings;
        Title = "Tellie";
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        Width = 480; Height = 270; MinWidth = 260; MinHeight = 146;
        Background = Brushes.Black;

        _bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 10), Opacity = 0 };
        Add(Icons.Previous, "Previous channel (Page Down)", () => _player.PreviousChannelCommand.Execute(null));
        Add(Icons.Pause, "Pause or play (Space)", () => _player.PlayPauseCommand.Execute(null));
        Add(Icons.Next, "Next channel (Page Up)", () => _player.NextChannelCommand.Execute(null));
        _muteButton = Add(Icons.Volume, "Mute (M)", () => _player.ToggleMuteCommand.Execute(null));
        Add(Icons.Fullscreen, "Back to Tellie (P)", () => ReturnRequested?.Invoke());
        Add(Icons.Close, "Stop and close", Close);
        ShowMuted(); // it may already be muted
        _player.PropertyChanged += OnPlayerChanged;
        Closed += (_, _) => _player.PropertyChanged -= OnPlayerChanged;
        Motion.Prepare(_bar);

        var root = new Panel { Background = Brushes.Black };
        root.Children.Add(new VideoImage(engine));
        root.Children.Add(_bar);
        Content = root;

        PointerEntered += (_, _) => _bar.Opacity = 1;
        PointerExited += (_, _) => _bar.Opacity = 0;
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Bubble);
        PointerMoved += (_, e) => Cursor = EdgeAt(e.GetPosition(this)) switch
        {
            WindowEdge.West or WindowEdge.East => new Cursor(StandardCursorType.SizeWestEast),
            WindowEdge.North or WindowEdge.South => new Cursor(StandardCursorType.SizeNorthSouth),
            WindowEdge.NorthWest => new Cursor(StandardCursorType.TopLeftCorner),
            WindowEdge.NorthEast => new Cursor(StandardCursorType.TopRightCorner),
            WindowEdge.SouthWest => new Cursor(StandardCursorType.BottomLeftCorner),
            WindowEdge.SouthEast => new Cursor(StandardCursorType.BottomRightCorner),
            _ => Cursor.Default,
        };
        KeyDown += OnKey;
        PointerWheelChanged += (_, e) => _player.Wheel(e.Delta.Y);
        RestorePlace();
    }

    private WindowEdge? EdgeAt(Point p)
    {
        const double grip = 6;
        bool l = p.X < grip, r = p.X > ClientSize.Width - grip, t = p.Y < grip, b = p.Y > ClientSize.Height - grip;
        return t && l ? WindowEdge.NorthWest : t && r ? WindowEdge.NorthEast : b && l ? WindowEdge.SouthWest : b && r ? WindowEdge.SouthEast
            : l ? WindowEdge.West : r ? WindowEdge.East : t ? WindowEdge.North : b ? WindowEdge.South : null;
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (EdgeAt(e.GetPosition(this)) is { } edge) BeginResizeDrag(edge, e);
        else if (e.ClickCount == 2) ReturnRequested?.Invoke();
        else BeginMoveDrag(e);
    }

    // ---- Remembering where it was left ---------------------------------------------------------------------------

    /// <summary>Opens where and as big as it was last left, if that is still on a screen (a monitor may have gone since); else bottom right.</summary>
    private void RestorePlace()
    {
        var s = _settings.Current;
        if (s.PopOutWidth is double width && s.PopOutHeight is double height) { Width = Math.Max(MinWidth, width); Height = Math.Max(MinHeight, height); }
        Opened += (_, _) =>
        {
            if (s.PopOutLeft is double left && s.PopOutTop is double top && Screens.All.Any(x => x.WorkingArea.Contains(new PixelPoint((int)left + 40, (int)top + 30))))
                Position = new PixelPoint((int)left, (int)top);
            else if (Screens.Primary is { } screen)
                Position = new PixelPoint((int)(screen.WorkingArea.Right - (Width + 16) * screen.Scaling), (int)(screen.WorkingArea.Bottom - (Height + 16) * screen.Scaling));
            // Saved a moment after the last move or resize, and again as it closes.
            _save.Tick += (_, _) => { _save.Stop(); SavePlace(); };
            PositionChanged += (_, _) => { _save.Stop(); _save.Start(); };
            SizeChanged += (_, _) => { _save.Stop(); _save.Start(); };
        };
        Closing += (_, _) => { _save.Stop(); SavePlace(); };
    }

    private void SavePlace()
    {
        if (WindowState != WindowState.Normal || !IsLoaded) return;
        _settings.Update(s => { s.PopOutLeft = Position.X; s.PopOutTop = Position.Y; s.PopOutWidth = ClientSize.Width; s.PopOutHeight = ClientSize.Height; });
    }

    /// <summary>The speaker is crossed out while the sound is off.</summary>
    private void ShowMuted() => _muteButton.Content = Tv.Icon(_player.Muted ? Icons.Muted : Icons.Volume, 13);

    private void OnPlayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.Muted)) ShowMuted();
    }

    private Button Add(string icon, string tip, Action click)
    {
        var button = Tv.Button("btn", Tv.Icon(icon, 13), click);
        button.Focusable = false;
        button.Margin = new Thickness(3, 0);
        button.Width = button.Height = 32; // round, like the player's controls
        button.CornerRadius = new CornerRadius(16);
        button.Padding = new Thickness(0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.Foreground = Brushes.White;
        button.Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0));
        ToolTip.SetTip(button, tip);
        _bar.Children.Add(button);
        return button;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space: _player.PlayPauseCommand.Execute(null); break;
            case Key.M: _player.ToggleMuteCommand.Execute(null); break;
            case Key.PageUp or Key.Up: _player.NextChannelCommand.Execute(null); break;
            case Key.PageDown or Key.Down: _player.PreviousChannelCommand.Execute(null); break;
            case Key.P or Key.Escape: ReturnRequested?.Invoke(); break;
            default: return;
        }
        e.Handled = true;
    }
}
