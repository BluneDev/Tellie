using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using Tellie.App.Infrastructure;
using Tellie.App.Services;
using Tellie.Core.Settings;

namespace Tellie.App.ViewModels;

/// <summary>A page whose lists must be rebuilt when playlists change.</summary>
public interface IReloadable { Task ReloadAsync(); }
/// <summary>A page showing what was watched, told when that changes from outside (not a full reload: the highlight stays).</summary>
public interface IHistoryAware { Task HistoryChangedAsync(); }

/// <summary>Told when another page is chosen, to drop what only belonged to that visit (what was typed to search).</summary>
public interface ILeaveAware { void Left(); }

/// <summary>A tab in the top navigation. <see cref="Icon"/> is 24x24 path data.</summary>
public sealed class NavItem
{
    public NavItem(string key, string title, string icon, Func<object> create) { Key = key; Title = title; Icon = icon; Create = create; }
    public string Key { get; }
    public string Title { get; }
    public string Icon { get; }
    public Func<object> Create { get; }
    public object? Instance { get; set; }
}

/// <summary>Full covers the window with the player; otherwise the Live screen shows the picture in its preview box.</summary>
public enum PlayerMode { Hidden, Full }

public sealed partial class ShellViewModel : ObservableObject, IPlayerHost
{
    private readonly StatusService _status;
    private readonly ParentalService _parental;
    private NavItem? _previous;
    private readonly SettingsStore _settings;
    private readonly UiTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    private readonly UiTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    public ObservableCollection<NavItem> Pages { get; } = new();
    public PlayerViewModel Player { get; }
    /// <summary>What is shown instead of the app while it is locked.</summary>
    public LockViewModel Lock { get; }

    [ObservableProperty] private NavItem? _selected;
    [ObservableProperty] private object? _currentPage;
    [ObservableProperty] private PlayerMode _mode = PlayerMode.Hidden;
    [ObservableProperty] private string _toast = "";
    [ObservableProperty] private bool _toastIsError;
    [ObservableProperty] private string _clock = "";
    [ObservableProperty] private bool _showClock;

    /// <summary>A settings group another screen asked for ("playlists"); the settings screen reads and clears it.</summary>
    public string? SettingsRequest { get; set; }
    public event Action? SettingsRequested;

    public ShellViewModel(IEnumerable<NavItem> pages, PlayerViewModel player, StatusService status, SettingsStore settings, ChannelIndex index, ParentalService parental)
    {
        _status = status; _settings = settings; Player = player; _parental = parental;
        Lock = new LockViewModel(parental);
        index.CatalogueChanged += () => Ui.Post(async () =>
        {
            foreach (var p in Pages.ToList()) if (p.Instance is IReloadable r) { try { await r.ReloadAsync(); } catch (Exception ex) { _status.Error("Could not refresh " + p.Title + ": " + ex.Message); } }
        });
        index.HistoryChanged += () => Ui.Post(async () =>
        {
            foreach (var p in Pages.ToList()) if (p.Instance is IHistoryAware h) { try { await h.HistoryChangedAsync(); } catch (Exception ex) { _status.Error("Could not refresh " + p.Title + ": " + ex.Message); } }
        });
        foreach (var p in pages) Pages.Add(p);
        parental.AppLockChanged += () => Ui.Post(() =>
        {
            if (!parental.AppLocked) return;
            Player.Playback.Stop(); // nothing carries on behind the lock screen
            Mode = PlayerMode.Hidden;
        });
        Player.CloseRequested += () => Mode = PlayerMode.Hidden;
        // One that ends while playing behind the pages is put away; on the full screen it stays where it ended.
        Player.Playback.Finished += () => Ui.Post(() => { if (Mode != PlayerMode.Full) Player.Playback.Stop(); });
        status.Posted += (t, err) => Ui.Post(() => ShowToast(t, err));
        status.Reminded += t => Ui.Post(() => ShowToast(t, false, 14));
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast = ""; };
        _clockTimer.Tick += (_, _) => UpdateClock();
        _clockTimer.Start(); UpdateClock();
        settings.Changed += _ => Ui.Post(UpdateClock);
    }

    private void UpdateClock()
    {
        var s = _settings.Current;
        ShowClock = s.ShowClock;
        Clock = DateTime.Now.ToString(s.Clock24h ? "HH:mm  ddd d/M" : "h:mm tt  ddd d/M");
    }

    private void ShowToast(string text, bool err, double seconds = 4.5)
    {
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        Toast = text; ToastIsError = err; _toastTimer.Stop(); _toastTimer.Start();
    }

    partial void OnSelectedChanged(NavItem? value)
    {
        if (value == null) return;
        _parental.EndChanges(); // the PIN for changing locks lasts one visit
        if (value.Key == "settings" && _settings.Current.LockSettings && !_parental.AllowChanges())
        {
            if (_previous != null && _previous != value) Selected = _previous;
            return;
        }
        if (_previous != value && _previous?.Instance is ILeaveAware left) left.Left();
        _previous = value;
        value.Instance ??= value.Create();
        CurrentPage = value.Instance;
        Mode = PlayerMode.Hidden; // sound carries on
    }

    /// <summary>Where the app opens: Home, unless it is switched off or there is a last channel to go back to.</summary>
    public string StartPage => _settings.Current is { HomePage: true } s && !(s.LastChannelOnStart && s.LastLiveChannelId != null) ? "home" : "live";

    public void Navigate(string key)
    {
        // The guide is part of the Live screen and playlists are part of Settings, as in the original.
        if (key == "guide") key = "live";
        if (key == "playlists") { SettingsRequest = "playlists"; key = "settings"; }
        Selected = Pages.FirstOrDefault(p => p.Key == key) ?? Selected;
        Mode = PlayerMode.Hidden;
        if (SettingsRequest != null) SettingsRequested?.Invoke();
    }

    public void ShowFull() => Mode = PlayerMode.Full;
    public void Dock() => Mode = PlayerMode.Hidden;
    public void Hide() => Mode = PlayerMode.Hidden;
}
