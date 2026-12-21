using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;

namespace Tellie.App.Linux;

/// <summary>Settings: the groups down the left, the chosen group's rows on the right. Playlists are managed here.</summary>
public sealed class SettingsScreen : Grid
{
    private readonly SettingsViewModel _vm;
    private readonly PlaylistsViewModel _lists;
    private readonly ShellViewModel _shell;
    private readonly StackPanel _groups = new() { Spacing = 4 };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly Dictionary<string, Button> _buttons = new();
    private PlaylistsPanel? _playlists;
    private string _group = "playlists";

    public SettingsScreen(SettingsViewModel vm, IServiceProvider services)
    {
        _vm = vm; _lists = services.GetRequiredService<PlaylistsViewModel>(); _shell = services.GetRequiredService<ShellViewModel>();
        ColumnDefinitions = new ColumnDefinitions("280,*");
        Margin = new Thickness(24, 8, 24, 12);

        foreach (var g in SettingsPages.Groups.Append(new SettingGroup("about", "About", Array.Empty<SettingRow>())))
        {
            var b = new Button { Content = g.Title, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, FontSize = 16 };
            b.Classes.Add("nav");
            var key = g.Key;
            b.Click += (_, _) => { Show(key); FocusContent(); };
            b.GotFocus += (_, _) => { if (_group != key) Show(key); };
            _groups.Children.Add(b);
            _buttons[key] = b;
        }
        Children.Add(new ScrollViewer { Content = _groups, Margin = new Thickness(0, 0, 16, 0) });
        SetColumn(_scroll, 1);
        Children.Add(_scroll);

        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Back or Key.BrowserBack)
            {
                if (_lists.FormOpen) _lists.CancelCommand.Execute(null);
                else _shell.Navigate("live");
                e.Handled = true;
            }
            else if (e.Key == Key.Left && _buttons.Values.All(b => !b.IsFocused) && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not TextBox) { _buttons[_group].Focus(); e.Handled = true; }
        };
        _shell.SettingsRequested += () => Dispatcher.UIThread.Post(() => TakeRequest());
        AttachedToVisualTree += (_, _) => { if (!TakeRequest()) { Show(_group); Dispatcher.UIThread.Post(() => _buttons[_group].Focus()); } };
        Show(_group);
    }

    public string Group => _group;

    private bool TakeRequest()
    {
        if (_shell.SettingsRequest is not { } request) return false;
        _shell.SettingsRequest = null;
        if (request == "playlists")
        {
            Show("playlists");
            if (_lists.Items.Count == 0 && !_lists.FormOpen) _lists.NewCommand.Execute(null);
            Dispatcher.UIThread.Post(FocusContent);
        }
        return true;
    }

    private void FocusContent()
    {
        if (_group == "playlists") _playlists?.FocusFirst();
        else (FindFocusable(_scroll.Content as Control))?.Focus();
    }

    private static Control? FindFocusable(Control? c) => c == null ? null : c.Focusable && c.IsEffectivelyEnabled ? c : (c as Panel)?.Children.OfType<Control>().Select(FindFocusable).FirstOrDefault(x => x != null);

    public void Show(string key)
    {
        _group = key;
        _scroll.Content = null;
        (_playlists?.Parent as Panel)?.Children.Remove(_playlists); // kept between visits, so a half-filled form survives a look at another group
        foreach (var (k, b) in _buttons) b.Classes.Set("selected", k == key);
        var page = new StackPanel { Spacing = 2, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        var title = new TextBlock { Text = key == "about" ? "About" : SettingsPages.Groups.First(g => g.Key == key).Title, FontSize = 26, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
        title.Bind(TextBlock.ForegroundProperty, title.GetResourceObservable("TextBrush"));
        page.Children.Add(title);
        if (key == "playlists") page.Children.Add(_playlists ??= new PlaylistsPanel(_lists));
        else if (key == "about") About(page);
        else
        {
            if (key == "appearance") page.Children.Add(ThemeCards());
            foreach (var row in SettingsPages.Groups.First(g => g.Key == key).Rows) page.Children.Add(new SettingRowControl(_vm, row));
        }
        _scroll.Content = page;
    }

    private Control ThemeCards()
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var card in _vm.Themes)
        {
            var preview = new Border { Width = 150, Height = 84, CornerRadius = new CornerRadius(8), Background = Brush(card.Bg), Padding = new Thickness(10),
                Child = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { new Border { Height = 18, CornerRadius = new CornerRadius(4), Background = Brush(card.Panel), Margin = new Thickness(0, 0, 0, 4) },
                    new Border { Height = 4, Width = 60, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = Brush(card.Accent) } } } };
            var name = new TextBlock { Text = card.Name, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            name.Bind(TextBlock.ForegroundProperty, name.GetResourceObservable("TextBrush"));
            var tile = new Border { Focusable = true, Padding = new Thickness(6), Margin = new Thickness(0, 0, 10, 10), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2), Child = new StackPanel { Children = { preview, name } } };
            tile.Classes.Add("tile");
            tile.Classes.Set("chosen", card.Id == _vm.SelectedTheme?.Id);
            void Choose() { _vm.SelectedTheme = card; foreach (var t in wrap.Children.OfType<Border>()) t.Classes.Set("chosen", ReferenceEquals(t, tile)); }
            tile.PointerPressed += (_, e) => { tile.Focus(); Choose(); e.Handled = true; };
            tile.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { Choose(); e.Handled = true; } };
            wrap.Children.Add(tile);
        }
        return wrap;
    }

    private static IBrush Brush(string hex) => new SolidColorBrush(Color.TryParse(hex.Trim(), out var c) ? c : Colors.Gray);

    private void About(StackPanel page)
    {
        void Line(string text, bool dim = false)
        {
            var t = new TextBlock { Text = text, FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            t.Bind(TextBlock.ForegroundProperty, t.GetResourceObservable(dim ? "Dim" : "TextBrush"));
            page.Children.Add(t);
        }
        Line("Tellie " + _vm.Version);
        Line("A player for the TV you are allowed to watch. Free, no ads, no accounts.", dim: true);
        Line("Data folder: " + _vm.DataFolder, dim: true);
        Line("Logs: " + _vm.LogFolder, dim: true);
    }
}
