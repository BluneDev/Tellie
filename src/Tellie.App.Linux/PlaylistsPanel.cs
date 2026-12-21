using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Tellie.App.ViewModels;
using Tellie.Core.Models;

namespace Tellie.App.Linux;

/// <summary>Settings, Playlists: the sources, and the form to add or change one (Xtream, M3U, Stalker, Jellyfin, Emby).</summary>
public sealed class PlaylistsPanel : StackPanel
{
    private readonly PlaylistsViewModel _vm;
    private bool _queued;

    public PlaylistsPanel(PlaylistsViewModel vm)
    {
        _vm = vm;
        Spacing = 6;
        vm.Items.CollectionChanged += (_, _) => Queue();
        vm.PropertyChanged += OnChanged;
        Rebuild();
    }

    private void OnChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaylistsViewModel.FormOpen) or nameof(PlaylistsViewModel.SourceType) or nameof(PlaylistsViewModel.FormError) or nameof(PlaylistsViewModel.IsEmpty)) Queue();
    }

    private void Queue()
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() => { _queued = false; Rebuild(); }, DispatcherPriority.DataBind);
    }

    public void Rebuild()
    {
        var hadFocus = IsKeyboardFocusWithin;
        Children.Clear();
        if (_vm.FormOpen) BuildForm(); else BuildList();
        if (hadFocus) Dispatcher.UIThread.Post(FocusFirst);
    }

    public void FocusFirst() => (Children.OfType<Control>().Select(Find).FirstOrDefault(c => c != null))?.Focus();

    private static Control? Find(Control c) => c.Focusable && c.IsEffectivelyEnabled ? c : (c as Panel)?.Children.OfType<Control>().Select(Find).FirstOrDefault(x => x != null);

    private static Button Action(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(18, 9), FontSize = 15 };
        b.Classes.Add("action");
        b.Click += (_, _) => click();
        return b;
    }

    private void BuildList()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        bar.Children.Add(Action("Add a source", () => _vm.NewCommand.Execute(null)));
        if (_vm.Items.Count > 0) bar.Children.Add(Action("Update all", () => _vm.RefreshAllCommand.Execute(null)));
        Children.Add(bar);
        if (_vm.Items.Count == 0)
        {
            var none = new TextBlock { Text = "No sources yet. Add an Xtream, M3U, Stalker, Jellyfin or Emby source from a provider you are allowed to use.", FontSize = 16, TextWrapping = TextWrapping.Wrap, MaxWidth = 640 };
            none.Bind(TextBlock.ForegroundProperty, none.GetResourceObservable("Dim"));
            Children.Add(none);
            return;
        }
        foreach (var item in _vm.Items.ToList())
        {
            var row = new Border { Focusable = true, Padding = new Thickness(16, 11), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 4) };
            row.Classes.Add("setting");
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var name = new TextBlock { Text = item.Name, FontSize = 16, FontWeight = FontWeight.SemiBold };
            name.Bind(TextBlock.ForegroundProperty, name.GetResourceObservable("TextBrush"));
            var sub = new TextBlock { Text = item.Kind + " · " + item.LastSync, FontSize = 12 };
            sub.Bind(TextBlock.ForegroundProperty, sub.GetResourceObservable("Dim"));
            grid.Children.Add(new StackPanel { Children = { name, sub } });
            var more = new TextBlock { Text = "⋯", FontSize = 20, VerticalAlignment = VerticalAlignment.Center };
            more.Bind(TextBlock.ForegroundProperty, more.GetResourceObservable("Accent"));
            Grid.SetColumn(more, 1);
            grid.Children.Add(more);
            row.Child = grid;
            row.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space) { _ = MenuAsync(item); e.Handled = true; } };
            row.PointerPressed += (_, e) => { row.Focus(); _ = MenuAsync(item); e.Handled = true; };
            Children.Add(row);
        }
    }

    private async Task MenuAsync(PlaylistItem item)
    {
        var options = new[] { "Edit", "Update now", "Move up", "Move down", "Remove" };
        var pick = await MenuDialog.ShowAsync(item.Name, options);
        switch (pick)
        {
            case 0: _vm.EditCommand.Execute(item); break;
            case 1: _ = _vm.RefreshCommand.ExecuteAsync(item); break;
            case 2: await _vm.MoveAsync(item, -1); break;
            case 3: await _vm.MoveAsync(item, +1); break;
            case 4: await _vm.DeleteCommand.ExecuteAsync(item); break;
        }
    }

    // ---- The form -----------------------------------------------------------------------------------------------

    private static string TypeName(ProviderType t) => t switch
    {
        ProviderType.Xtream => "Xtream Codes", ProviderType.M3u => "M3U playlist", ProviderType.Stalker => "Stalker portal", ProviderType.Jellyfin => "Jellyfin server", ProviderType.Emby => "Emby server", _ => t.ToString(),
    };

    private void BuildForm()
    {
        var title = new TextBlock { Text = _vm.EditingId == 0 ? "Add a source" : "Edit source", FontSize = 22, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        title.Bind(TextBlock.ForegroundProperty, title.GetResourceObservable("TextBrush"));
        Children.Add(title);

        // The kind of source: left and right change it, and the fields below follow.
        var types = Enum.GetValues<ProviderType>().ToList();
        var type = new Border { Focusable = true, Padding = new Thickness(16, 11), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 4) };
        type.Classes.Add("setting");
        var typeGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var typeLabel = new TextBlock { Text = "Kind of source", FontSize = 16 };
        typeLabel.Bind(TextBlock.ForegroundProperty, typeLabel.GetResourceObservable("TextBrush"));
        var typeValue = new TextBlock { Text = "◀  " + TypeName(_vm.SourceType) + "  ▶", FontSize = 16, FontWeight = FontWeight.SemiBold };
        typeValue.Bind(TextBlock.ForegroundProperty, typeValue.GetResourceObservable("Accent"));
        Grid.SetColumn(typeValue, 1);
        typeGrid.Children.Add(typeLabel); typeGrid.Children.Add(typeValue);
        type.Child = typeGrid;
        void Step(int d) => _vm.SourceType = (ProviderType)Tellie.App.Infrastructure.SettingRow.NextChoice(types.Cast<object>().ToList(), _vm.SourceType, d);
        type.KeyDown += (_, e) => { if (e.Key is Key.Left) { Step(-1); e.Handled = true; } else if (e.Key is Key.Right or Key.Enter or Key.Space) { Step(+1); e.Handled = true; } };
        type.PointerPressed += (_, e) => { Step(+1); e.Handled = true; };
        Children.Add(type);

        Field("Name", "Optional", () => _vm.Name, v => _vm.Name = v);
        if (_vm.IsM3u)
        {
            Field("Playlist address or file", "http://… or a path", () => _vm.Url, v => _vm.Url = v);
            var choose = Action("Choose a file…", () => _vm.ChooseFileCommand.Execute(null));
            Children.Add(choose);
            _vm.PropertyChanged -= RefreshUrl; _vm.PropertyChanged += RefreshUrl;
        }
        else if (_vm.IsXtream) { Field("Server address", "http://server:port", () => _vm.Url, v => _vm.Url = v); Field("Username", "", () => _vm.Username, v => _vm.Username = v); Field("Password", "", () => _vm.Password, v => _vm.Password = v, secret: true); }
        else if (_vm.IsStalker)
        {
            Field("Portal address", "http://portal.example.com/c/", () => _vm.Url, v => _vm.Url = v);
            Field("MAC address", "00:1A:79:12:34:56", () => _vm.Username, v => _vm.Username = v);
            Field("Serial number", "Optional", () => _vm.Serial, v => _vm.Serial = v);
            Field("Device ID", "Optional", () => _vm.DeviceId, v => _vm.DeviceId = v);
            Field("Device ID 2", "Optional", () => _vm.DeviceId2, v => _vm.DeviceId2 = v);
            Field("Model", "Optional", () => _vm.Model, v => _vm.Model = v);
        }
        else { Field("Server address", "nas:8096", () => _vm.Url, v => _vm.Url = v); Field("Username", "", () => _vm.Username, v => _vm.Username = v); Field("Password", "", () => _vm.Password, v => _vm.Password = v, secret: true); }
        Field("Extra guide addresses", "Optional, one per line or separated by commas", () => _vm.ExtraGuides, v => _vm.ExtraGuides = v);

        if (!_vm.IsMediaServer) { Toggle("Load live channels", () => _vm.LoadLive, v => _vm.LoadLive = v); }
        Toggle("Load movies", () => _vm.LoadMovies, v => _vm.LoadMovies = v);
        Toggle("Load series", () => _vm.LoadSeries, v => _vm.LoadSeries = v);

        if (_vm.FormError.Length > 0)
        {
            var err = new TextBlock { Text = _vm.FormError, FontSize = 15, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.IndianRed, Margin = new Thickness(0, 4) };
            Children.Add(err);
        }
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        bar.Children.Add(Action("Save", () => _ = _vm.SaveCommand.ExecuteAsync(null)));
        bar.Children.Add(Action("Cancel", () => _vm.CancelCommand.Execute(null)));
        Children.Add(bar);
    }

    private void RefreshUrl(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaylistsViewModel.Url) or nameof(PlaylistsViewModel.Name) && _vm.FormOpen && _vm.IsM3u && !IsKeyboardFocusWithin) Queue();
    }

    private void Field(string label, string hint, Func<string> get, Action<string> set, bool secret = false)
    {
        var name = new TextBlock { Text = label, FontSize = 13, Margin = new Thickness(2, 6, 0, 2) };
        name.Bind(TextBlock.ForegroundProperty, name.GetResourceObservable("Dim"));
        var box = new TextBox { Text = get(), Watermark = hint, FontSize = 16, PasswordChar = secret ? '•' : '\0', MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 420 };
        box.TextChanged += (_, _) => set(box.Text ?? "");
        Children.Add(new StackPanel { Children = { name, box } });
    }

    private void Toggle(string label, Func<bool> get, Action<bool> set)
    {
        var box = new CheckBox { Content = label, IsChecked = get(), FontSize = 16, Margin = new Thickness(0, 4, 0, 0) };
        box.IsCheckedChanged += (_, _) => set(box.IsChecked == true);
        Children.Add(box);
    }
}
