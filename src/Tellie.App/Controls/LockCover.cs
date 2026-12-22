using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Tellie.App.ViewModels;

namespace Tellie.App.Controls;

/// <summary>Everything in front of the app while it is locked: a number pad that works by mouse, keys and remote.</summary>
public sealed class LockCover : Grid
{
    private readonly LockViewModel _vm;
    private readonly Button _enter;
    private Button _middle = null!;

    public LockCover(LockViewModel vm, Action close)
    {
        _vm = vm;
        SetResourceReference(BackgroundProperty, "TvBg");

        var logo = new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Resources/logo.png")),
            Height = 40, Width = 40, Margin = new Thickness(0, 0, 0, 8),
        };
        var title = Tv.Text("Tellie is locked", 18, FontWeights.SemiBold);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        var dots = Tv.Text("", 20);
        var hint = Tv.Muted("Enter your PIN", 13);
        foreach (var t in new[] { dots, hint }) { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }
        var entry = new Grid { Height = 32, Margin = new Thickness(0, 8, 0, 0), Children = { hint, dots } };
        var message = Tv.Muted("", 12);
        message.TextWrapping = TextWrapping.Wrap;
        message.TextAlignment = TextAlignment.Center;
        message.MinHeight = 34;

        var pad = new UniformGrid { Columns = 3, Width = 180 };
        Button Key(string label, Action press)
        {
            var text = Tv.Text(label, 17);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            var button = Tv.Button("TvPill", text, press);
            button.Margin = new Thickness(3);
            button.Height = 36;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            pad.Children.Add(button);
            return button;
        }
        foreach (var d in "123456789") { var b = Key(d.ToString(), () => vm.Type(d)); if (d == '5') _middle = b; }
        Key("⌫", vm.Erase);
        Key("0", () => vm.Type('0'));
        _enter = Key("✓", vm.Submit);

        var links = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        links.Children.Add(Tv.Button("TvPill", Tv.Text("Forgot PIN", 12), vm.UseWord));
        var exit = Tv.Button("TvPill", Tv.Text("Close", 12), close);
        exit.Margin = new Thickness(8, 0, 0, 0);
        links.Children.Add(exit);

        var column = new StackPanel { Width = 260, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in new UIElement[] { logo, title, entry, message, pad, links }) column.Children.Add(child);
        KeyboardNavigation.SetDirectionalNavigation(column, KeyboardNavigationMode.Contained);
        KeyboardNavigation.SetTabNavigation(column, KeyboardNavigationMode.Cycle);
        Children.Add(column);

        vm.PropertyChanged += (_, _) =>
        {
            dots.Text = vm.Dots;
            hint.Visibility = vm.Dots.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            message.Text = vm.Message;
        };
    }

    public void FocusPad() => Dispatcher.BeginInvoke(() => _middle.Focus(), System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>Digits typed on a keyboard or remote. Arrows and Enter are left to the buttons.</summary>
    public bool HandleKey(Key key)
    {
        int? digit = key is >= System.Windows.Input.Key.D0 and <= System.Windows.Input.Key.D9 ? key - System.Windows.Input.Key.D0
            : key is >= System.Windows.Input.Key.NumPad0 and <= System.Windows.Input.Key.NumPad9 ? key - System.Windows.Input.Key.NumPad0 : null;
        if (digit is int d)
        {
            _vm.Type((char)('0' + d));
            _enter.Focus(); // so Enter finishes what was typed
            return true;
        }
        if (key == System.Windows.Input.Key.Back) { _vm.Erase(); return true; }
        if (key == System.Windows.Input.Key.Escape) { _vm.Clear(); return true; }
        return false;
    }
}
