using Tellie.Core.Models;
using Tellie.Core.Security;
using Tellie.Core.Settings;
using Tellie.Data;

namespace Tellie.App.Services;

/// <summary>
/// Parental controls: a PIN, an age limit on guide ratings, and locks on channels and categories.
/// A correct PIN unlocks for the app session, for an hour, or always, following the user's choice.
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

    public ParentalService(SettingsStore settings, CatalogueRepository cat) { _settings = settings; _cat = cat; }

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
        if (ch.ParentalLock) return true;
        if (ch.CategoryId is long c && (await LockedCategoriesAsync()).Contains(c)) return true;
        return false;
    }

    public async Task<bool> NeedsPinAsync(Category c) => Enabled && !IsUnlocked && c.ParentalLock;

    public bool NeedsPin(Programme? p)
    {
        if (!Enabled || IsUnlocked || p == null) return false;
        var s = _settings.Current;
        return p.AgeRating is int age ? age > s.AgeLimit : s.LockUnrated;
    }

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
        if (!Enabled) return true;
        if (IsUnlocked) return true;
        if (DateTimeOffset.UtcNow < _lockoutUntil) { AskPin?.Invoke($"Too many wrong PINs. Try again in {(int)(_lockoutUntil - DateTimeOffset.UtcNow).TotalSeconds} seconds."); return false; }
        var prompt = reason;
        for (var i = 0; i < 3; i++)
        {
            var pin = AskPin?.Invoke(prompt);
            if (pin == null) return false;
            if (Pin.Verify(pin, _settings.Current.PinHash)) { Grant(); _failures = 0; return true; }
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
    public void Lock() { _unlockedForSession = false; _unlockedUntil = null; }

    public bool VerifyPin(string pin) => Pin.Verify(pin, _settings.Current.PinHash);

    public void SetPin(string pin) => _settings.Update(s => { s.PinHash = Pin.Hash(pin); s.ParentalOn = true; });
    public void ClearPin() => _settings.Update(s => { s.PinHash = null; s.ParentalOn = false; });
}
