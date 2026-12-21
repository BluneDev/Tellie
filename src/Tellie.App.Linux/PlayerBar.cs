using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;

namespace Tellie.App.Linux;

/// <summary>The player's controls, in a bar under the picture (a native video surface cannot be drawn over). What is playing, the seek bar, and the buttons.</summary>
public sealed class PlayerBar : Border
{
    private readonly PlayerViewModel _vm;
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _now = new() { FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _message = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _live = new() { Text = "LIVE", FontSize = 13, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _position = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private readonly TextBlock _length = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1, Height = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _mute;

    public Panel SeekBar { get; } = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 6, 0, 6) };
    public Button PlayButton { get; }
    public Button BackButton { get; }

    public PlayerBar(PlayerViewModel vm)
    {
        _vm = vm;
        Padding = new Thickness(24, 10);
        this.Bind(BackgroundProperty, this.GetResourceObservable("Panel"));

        _title.Bind(TextBlock.ForegroundProperty, _title.GetResourceObservable("TextBrush"));
        _now.Bind(TextBlock.ForegroundProperty, _now.GetResourceObservable("Dim"));
        _message.Bind(TextBlock.ForegroundProperty, _message.GetResourceObservable("Accent"));
        _live.Bind(TextBlock.ForegroundProperty, _live.GetResourceObservable("Accent"));
        _position.Bind(TextBlock.ForegroundProperty, _position.GetResourceObservable("Dim"));
        _length.Bind(TextBlock.ForegroundProperty, _length.GetResourceObservable("Dim"));
        _progress.Bind(ProgressBar.ForegroundProperty, _progress.GetResourceObservable("Accent"));

        Grid.SetColumn(_position, 0); Grid.SetColumn(_progress, 1); Grid.SetColumn(_length, 2);
        SeekBar.Children.Add(_position); SeekBar.Children.Add(_progress); SeekBar.Children.Add(_length);
        _progress.PointerPressed += (_, e) =>
        {
            if (!_vm.CanSeek || _progress.Bounds.Width <= 0) return;
            _vm.SeekTo(PlayTimeText.AtFraction(e.GetPosition(_progress).X / _progress.Bounds.Width, _vm.LengthMs));
            e.Handled = true;
        };

        BackButton = Action("Back", () => _vm.CloseCommand.Execute(null));
        PlayButton = Action("Pause", () => _vm.PlayPauseCommand.Execute(null));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(BackButton);
        buttons.Children.Add(Action("◀◀", () => _vm.SeekBackCommand.Execute(null)));
        buttons.Children.Add(PlayButton);
        buttons.Children.Add(Action("▶▶", () => _vm.SeekForwardCommand.Execute(null)));
        buttons.Children.Add(Action("Stop", () => _vm.StopCommand.Execute(null)));
        _mute = Action("Mute", () => _vm.ToggleMuteCommand.Execute(null));
        buttons.Children.Add(_mute);
        buttons.Children.Add(Action("Vol −", () => _vm.VolumeDownCommand.Execute(null)));
        buttons.Children.Add(Action("Vol +", () => _vm.VolumeUpCommand.Execute(null)));
        buttons.Children.Add(Action("More…", () => _ = PlayerMenu.ShowAsync(_vm)));

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(new StackPanel { Children = { _title, _now } });
        Grid.SetColumn(_message, 1);
        top.Children.Add(_message);

        var live = new StackPanel { Orientation = Orientation.Horizontal, Children = { _live } };
        var root = new StackPanel { Spacing = 2 };
        root.Children.Add(top);
        root.Children.Add(SeekBar);
        root.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { live, buttons } });
        Child = root;

        _vm.PropertyChanged += OnChanged;
        Update();
    }

    private static Button Action(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 7), FontSize = 14, Focusable = false };
        b.Classes.Add("action");
        b.Click += (_, _) => click();
        return b;
    }

    private void OnChanged(object? s, PropertyChangedEventArgs e) => Avalonia.Threading.Dispatcher.UIThread.Post(Update);

    private void Update()
    {
        _title.Text = _vm.Title;
        _now.Text = string.Join("  ·  ", new[] { _vm.NowLine, _vm.IsLive && _vm.NextLine.Length > 0 ? "Next: " + _vm.NextLine : _vm.Subtitle }.Where(x => !string.IsNullOrEmpty(x)));
        _message.Text = _vm.Message;
        _live.IsVisible = _vm.IsLive;
        SeekBar.IsVisible = _vm.CanSeek;
        _position.Text = PlayTimeText.Format(_vm.PositionMs);
        _length.Text = PlayTimeText.Format(_vm.LengthMs);
        _progress.Value = _vm.LengthMs > 0 ? Math.Clamp((double)_vm.PositionMs / _vm.LengthMs, 0, 1) : 0;
        PlayButton.Content = _vm.IsPaused ? "Play" : "Pause";
        _mute.Content = _vm.Muted ? "Unmute" : "Mute";
    }
}
