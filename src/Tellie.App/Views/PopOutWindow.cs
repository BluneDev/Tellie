using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using Tellie.App.Controls;
using Tellie.App.ViewModels;

namespace Tellie.App.Views;

/// <summary>
/// The picture in a small window that stays on top of other programs. It shows the same frames as the main window,
/// so popping out never restarts the stream. Drag it anywhere; double-click to go back to the app.
/// </summary>
public sealed class PopOutWindow : Window
{
    private readonly PlayerViewModel _player;
    private readonly StackPanel _bar;
    private readonly Button _muteButton;

    /// <summary>The user asked to go back to the full player.</summary>
    public event Action? ReturnRequested;

    public PopOutWindow(PlayerViewModel player)
    {
        _player = player;
        Title = "Tellie";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0) });
        Topmost = true;
        Width = 480; Height = 270; MinWidth = 260; MinHeight = 146;
        Left = SystemParameters.WorkArea.Right - Width - 16;
        Top = SystemParameters.WorkArea.Bottom - Height - 16;
        RestoreBounds();
        AllowsTransparency = true; // the video window behind shows through
        Background = Brushes.Transparent;
        SetResourceReference(FontFamilyProperty, "TvFont");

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

        var root = new Grid();
        var backdrop = new System.Windows.Shapes.Rectangle { Fill = Brushes.Black };
        Services.VideoStage.SetBackdrop(backdrop, true);
        root.Children.Add(backdrop);
        root.Children.Add(new VideoSurface { Priority = 2 });
        root.Children.Add(_bar);
        Content = root;

        MouseEnter += (_, _) => Fade(1);
        MouseLeave += (_, _) => Fade(0);
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) ReturnRequested?.Invoke();
            else DragMove();
        };
        KeyDown += OnKey;
        MouseWheel += (_, e) => _player.Wheel(e.Delta / (double)Mouse.MouseWheelDeltaForOneLine);
    }

    // ---- Remembering where it was left ---------------------------------------------------------------------------

    private static Tellie.Core.Settings.SettingsStore Store => App.Services.GetRequiredService<Tellie.Core.Settings.SettingsStore>();
    private readonly System.Windows.Threading.DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(600) };

    /// <summary>Opens where and as big as it was last left, if that is still on a screen (a monitor may have gone since).</summary>
    private void RestoreBounds()
    {
        var s = Store.Current;
        if (s.PopOutLeft is double left && s.PopOutTop is double top && s.PopOutWidth is double width && s.PopOutHeight is double height)
        {
            width = Math.Max(MinWidth, width); height = Math.Max(MinHeight, height);
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var seen = Rect.Intersect(screen, new Rect(left, top, width, height));
            if (!seen.IsEmpty && seen.Width >= 80 && seen.Height >= 60) { Left = left; Top = top; Width = width; Height = height; }
        }
        // Saved a moment after the last move or resize, and again as it closes.
        _save.Tick += (_, _) => { _save.Stop(); SaveBounds(); };
        LocationChanged += (_, _) => { _save.Stop(); _save.Start(); };
        SizeChanged += (_, _) => { _save.Stop(); _save.Start(); };
        Closing += (_, _) => { _save.Stop(); SaveBounds(); };
    }

    private void SaveBounds()
    {
        if (WindowState != WindowState.Normal || !IsLoaded) return;
        Store.Update(s => { s.PopOutLeft = Left; s.PopOutTop = Top; s.PopOutWidth = Width; s.PopOutHeight = Height; });
    }

    /// <summary>For screenshot checks: show the buttons without a mouse over the window.</summary>
    internal void ShowControls() { _bar.BeginAnimation(OpacityProperty, null); _bar.Opacity = 1; }

    private void Fade(double to) => _bar.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(Motion.Enabled ? Motion.Quick : 0)));

    /// <summary>The speaker is crossed out while the sound is off.</summary>
    private void ShowMuted() => _muteButton.Content = Tv.Icon(_player.Muted ? Icons.Muted : Icons.Volume, 13);

    private void OnPlayerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlayerViewModel.Muted)) ShowMuted();
    }

    private Button Add(string icon, string tip, Action click)
    {
        var button = new Button { Content = Tv.Icon(icon, 13), ToolTip = tip, Focusable = false, Width = 32, Height = 32, Margin = new Thickness(3, 0, 3, 0), Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)) };
        button.SetResourceReference(StyleProperty, "TvButton");
        Tv.SetRadius(button, new CornerRadius(16)); // round, like the player's controls
        button.Click += (_, _) => click();
        _bar.Children.Add(button);
        return button;
    }

    private void OnKey(object sender, KeyEventArgs e)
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
