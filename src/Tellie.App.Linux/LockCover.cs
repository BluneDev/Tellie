using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Tellie.App.ViewModels;

namespace Tellie.App.Linux;

/// <summary>Everything in front of the app while it is locked: a number pad that works by mouse, keys and remote. The same as on Windows.</summary>
public sealed class LockCover : Panel
{
    private readonly LockViewModel _vm;
    private readonly Button _enter;
    private readonly Button _middle = null!;

    public LockCover(LockViewModel vm, Action close)
    {
        _vm = vm;
        this[!BackgroundProperty] = this.GetResourceObservable("TvBg").ToBinding();

        var logo = new Image { Source = new Bitmap(AssetLoader.Open(new Uri("avares://Tellie/Assets/logo.png"))), Height = 40, Width = 40, Margin = new Thickness(0, 0, 0, 8) };
        var title = Tv.Text("Tellie is locked", 18, FontWeight.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var dots = Tv.Text("", 20);
        var hint = Tv.Muted("Enter your PIN", 13);
        foreach (var t in new[] { dots, hint }) { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }
        var entry = new Panel { Height = 32, Margin = new Thickness(0, 8, 0, 0), Children = { hint, dots } };
        var message = Tv.Muted("", 12);
        message.TextWrapping = TextWrapping.Wrap;
        message.TextAlignment = TextAlignment.Center;
        message.MinHeight = 34;

        var pad = new UniformGrid { Columns = 3, Width = 180 };
        Button Key(string label, Action press)
        {
            var text = Tv.Text(label, 17);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var button = Tv.Button("pill", text, press, new Thickness(3));
            button.Height = 36;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            pad.Children.Add(button);
            return button;
        }
        foreach (var d in "123456789") { var b = Key(d.ToString(), () => vm.Type(d)); if (d == '5') _middle = b; }
        Key("⌫", vm.Erase);
        Key("0", () => vm.Type('0'));
        _enter = Key("✓", vm.Submit);

        var links = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        links.Children.Add(Tv.Button("pill", Tv.Text("Forgot PIN", 12), vm.UseWord));
        links.Children.Add(Tv.Button("pill", Tv.Text("Close", 12), close, new Thickness(8, 0, 0, 0)));

        var column = new StackPanel { Width = 260, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in new Control[] { logo, title, entry, message, pad, links }) column.Children.Add(child);
        Children.Add(column);

        vm.PropertyChanged += (_, _) =>
        {
            dots.Text = vm.Dots;
            hint.IsVisible = vm.Dots.Length == 0;
            message.Text = vm.Message;
        };
    }

    public void FocusPad() => Dispatcher.UIThread.Post(() => _middle.Focus(NavigationMethod.Directional), DispatcherPriority.Background);

    /// <summary>Digits typed on a keyboard or remote, and arrows round the pad. Enter is left to the button it is on.</summary>
    public bool HandleKey(Key key)
    {
        int? digit = key is >= Key.D0 and <= Key.D9 ? key - Key.D0 : key is >= Key.NumPad0 and <= Key.NumPad9 ? key - Key.NumPad0 : null;
        if (digit is int d)
        {
            _vm.Type((char)('0' + d));
            _enter.Focus(NavigationMethod.Directional); // so Enter finishes what was typed
            return true;
        }
        if (key == Key.Back) { _vm.Erase(); return true; }
        if (key == Key.Escape) { _vm.Clear(); return true; }
        if (key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Tab)
        {
            if (key == Key.Tab) return false;
            if (!Tv.Move(this, key)) _middle.Focus(NavigationMethod.Directional);
            return true;
        }
        return false;
    }
}
