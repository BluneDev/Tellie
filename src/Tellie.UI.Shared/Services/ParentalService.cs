using Tellie.Core.Models;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Tellie.Data;

namespace Tellie.App.Services;

/// <summary>
/// Parental controls: a PIN that locks either the whole app or only what is chosen (channels, categories, unrated, over the age limit).
/// For locks, a correct PIN unlocks for the app session, for an hour, or always, following the user's choice.
/// An age rating over the limit asks for each title.
/// </summary>
public sealed class ParentalService
{
    private readonly SettingsStore _settings;
    private readonly CatalogueRepository _cat;
    private HashSet<long>? _lockedCategories;
    private DateTimeOffset? _unlockedUntil;
    private bool _unlockedForSession;
    private int _failures;
    private DateTimeOffset _lockoutUntil;

    /// <summary>Asks the user for the PIN. Set by the UI; returns the entry or null if cancelled.</summary>
    public Func<string, string?>? AskPin { get; set; }

    public ParentalService(SettingsStore settings, CatalogueRepository cat)
    {
        _settings = settings; _cat = cat;
        _shut = LocksApp; // a locked app starts locked
    }

    // ---- The whole app --------------------------------------------------------------------------------------------

    private bool _shut;

    /// <summary>The PIN is wanted to open Tellie at all.</summary>
    public bool LocksApp => Enabled && _settings.Current.LockApp;

    /// <summary>Locked now: nothing is shown and nothing plays until the PIN is given.</summary>
    public bool AppLocked => _shut && LocksApp;

    /// <summary>Raised when the app is locked or opened.</summary>
    public event Action? AppLockChanged;

    public void LockTheApp()
    {
        if (!LocksApp) return;
        _shut = true;
        _allowed.Clear();
        AppLockChanged?.Invoke();
    }

    /// <summary>The PIN typed on the lock screen. Null when the app is now open, else what to say.</summary>
    public string? TryOpen(string pin)
    {
        if (Wait() is { } wait) return wait;
        if (!VerifyPin(pin))
        {
            if (++_failures >= 3) { _lockoutUntil = DateTimeOffset.UtcNow.AddSeconds(30); _failures = 0; }
            return Wait() ?? "That PIN is not right.";
        }
        _failures = 0;
        _shut = false;
        AppLockChanged?.Invoke();
        return null;
    }

    private string? Wait() => DateTimeOffset.UtcNow < _lockoutUntil ? $"Too many wrong PINs. Try again in {Math.Ceiling((_lockoutUntil - DateTimeOffset.UtcNow).TotalSeconds)} seconds." : null;

    // ---- Changing the locks ----------------------------------------------------------------------------------------

    private bool _mayChange;

    /// <summary>The PIN before the locks themselves are changed. It lasts for one visit to Settings and unlocks nothing to watch.</summary>
    public bool AllowChanges() => !Enabled || _mayChange || (_mayChange = Ask("Enter your PIN to change the locks."));

    public void EndChanges() => _mayChange = false;

    public async Task SetCategoryLockAsync(long categoryId, bool locked)
    {
        await _cat.UpdateCategoryAsync(categoryId, parentalLock: locked);
        InvalidateLocks();
    }

    public async Task<bool> NeedsPinForCategoryAsync(long? categoryId) =>
        Enabled && !IsUnlocked && categoryId is long c && (await LockedCategoriesAsync()).Contains(c);

    public bool Enabled => _settings.Current.ParentalOn && !string.IsNullOrEmpty(_settings.Current.PinHash);
    public void InvalidateLocks() => _lockedCategories = null;

    public bool IsUnlocked
    {
        get
        {
            if (!Enabled) return true;
            var s = _settings.Current;
            return s.UnlockFor switch
            {
                UnlockFor.Always => _unlockedUntil != null,
                UnlockFor.Hour => _unlockedUntil > DateTimeOffset.UtcNow,
                _ => _unlockedForSession,
            };
        }
    }

    public async Task<bool> NeedsPinAsync(Channel ch)
    {
        if (!Enabled || IsUnlocked) return false;
        return ch.ParentalLock || await NeedsPinForCategoryAsync(ch.CategoryId);
    }

    public async Task<bool> NeedsPinAsync(Category c) => Enabled && !IsUnlocked && c.ParentalLock;

    // ---- Age ratings, as on a set-top box: anything over the limit asks, and the PIN opens that one title ----

    private readonly HashSet<string> _allowed = new();

    /// <summary>True when something with this rating needs the PIN. A limit of 0 is "off".</summary>
    public bool OverAge(int? age)
    {
        if (!Enabled) return false;
        var s = _settings.Current;
        return age is int a ? s.AgeLimit > 0 && a > s.AgeLimit : s.LockUnrated;
    }

    public static string ProgrammeKey(long channelId, Programme p) => $"p:{channelId}:{p.Stop}:{p.Title}";

    /// <summary>A channel with no guide is showing something with no rating.</summary>
    public static string NoGuideKey(long channelId) => $"c:{channelId}";

    public bool NeedsPin(Programme? p, long channelId) => OverAge(p?.AgeRating) && !_allowed.Contains(p == null ? NoGuideKey(channelId) : ProgrammeKey(channelId, p));

    /// <summary>Asks for the PIN if this title is over the age limit. True when it may be watched.</summary>
    public bool AllowRated(string key, int? age, string title)
    {
        if (!OverAge(age) || _allowed.Contains(key)) return true;
        if (!Ask($"{title} {(age is int a ? $"is rated {a}" : "has no age rating")}. Enter your PIN to watch.")) return false;
        _allowed.Add(key);
        return true;
    }

    /// <summary>The PIN has just been given for this title, so its rating does not ask again.</summary>
    public void Allow(string key) => _allowed.Add(key);

    private async Task<HashSet<long>> LockedCategoriesAsync()
    {
        if (_lockedCategories != null) return _lockedCategories;
        var set = new HashSet<long>();
        foreach (var k in new[] { Kind.Live, Kind.Movie, Kind.Series })
            foreach (var c in await _cat.GetCategoriesAsync(null, k, includeHidden: true)) if (c.ParentalLock) set.Add(c.Id);
        return _lockedCategories = set;
    }

    /// <summary>Asks for the PIN (up to a few tries, then a short lock-out). True when unlocked.</summary>
    public bool RequestUnlock(string reason)
    {
        if (!Enabled || IsUnlocked) return true;
        if (!Ask(reason)) return false;
        Grant();
        return true;
    }

    private bool Ask(string reason)
    {
        if (DateTimeOffset.UtcNow < _lockoutUntil) { AskPin?.Invoke($"Too many wrong PINs. Try again in {(int)(_lockoutUntil - DateTimeOffset.UtcNow).TotalSeconds} seconds."); return false; }
        var prompt = reason;
        for (var i = 0; i < 3; i++)
        {
            var pin = AskPin?.Invoke(prompt);
            if (pin == null) return false;
            if (VerifyPin(pin)) { _failures = 0; return true; }
            _failures++;
            prompt = "That PIN is not right. " + reason;
        }
        if (_failures >= 3) { _lockoutUntil = DateTimeOffset.UtcNow.AddSeconds(30); _failures = 0; }
        return false;
    }

    private void Grant()
    {
        _unlockedForSession = true;
        _unlockedUntil = _settings.Current.UnlockFor == UnlockFor.Hour ? DateTimeOffset.UtcNow.AddHours(1) : DateTimeOffset.MaxValue;
    }

    /// <summary>Locks again now (the "lock now" button).</summary>
    public void Lock() { _unlockedForSession = false; _unlockedUntil = null; _allowed.Clear(); _mayChange = false; }

    /// <summary>The PIN, or the backup word for when it has been forgotten.</summary>
    public bool VerifyPin(string pin) => Pin.Verify(pin, _settings.Current.PinHash) || Pin.Verify(pin, _settings.Current.WordHash);

    public bool HasWord => !string.IsNullOrEmpty(_settings.Current.WordHash);
    public void SetWord(string word) => _settings.Update(s => s.WordHash = Pin.Hash(word));

    public void SetPin(string pin) => _settings.Update(s => { s.PinHash = Pin.Hash(pin); s.ParentalOn = true; });
    public void ClearPin() => _settings.Update(s => { s.PinHash = null; s.WordHash = null; s.ParentalOn = false; s.LockApp = false; });
}
