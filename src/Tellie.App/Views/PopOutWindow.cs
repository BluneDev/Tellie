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
        AllowsTransparency = true; // the video window behind shows through
        Background = Brushes.Transparent;
        SetResourceReference(FontFamilyProperty, "TvFont");

        _bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 10), Opacity = 0 };
        Add(Icons.Previous, "Previous channel (Page Down)", () => _player.PreviousChannelCommand.Execute(null));
        Add(Icons.Pause, "Pause or play (Space)", () => _player.PlayPauseCommand.Execute(null));
        Add(Icons.Next, "Next channel (Page Up)", () => _player.NextChannelCommand.Execute(null));
        Add(Icons.Volume, "Mute (M)", () => _player.ToggleMuteCommand.Execute(null));
        Add(Icons.Fullscreen, "Back to Tellie (P)", () => ReturnRequested?.Invoke());
        Add(Icons.Close, "Stop and close", Close);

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
    }

    /// <summary>For screenshot checks: show the buttons without a mouse over the window.</summary>
    internal void ShowControls() { _bar.BeginAnimation(OpacityProperty, null); _bar.Opacity = 1; }

    private void Fade(double to) => _bar.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(Motion.Enabled ? Motion.Quick : 0)));

    private void Add(string icon, string tip, Action click)
    {
        var button = new Button { Content = Tv.Icon(icon, 13), ToolTip = tip, Focusable = false, Margin = new Thickness(3, 0, 3, 0), Padding = new Thickness(10, 7, 10, 7), Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)) };
        button.SetResourceReference(StyleProperty, "TvButton");
        button.Click += (_, _) => click();
        _bar.Children.Add(button);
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
