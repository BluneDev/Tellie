using CommunityToolkit.Mvvm.ComponentModel;
using Tellie.App.Infrastructure;
using Tellie.App.Services;

namespace Tellie.App.ViewModels;

/// <summary>The lock screen over the whole app: the PIN typed on its number pad or the keyboard.</summary>
public sealed partial class LockViewModel : ObservableObject
{
    private readonly ParentalService _parental;
    private string _digits = "";

    [ObservableProperty] private string _dots = "";
    [ObservableProperty] private string _message = "";

    public LockViewModel(ParentalService parental)
    {
        _parental = parental;
        parental.AppLockChanged += () => Ui.Post(() => { Clear(); Message = ""; Changed?.Invoke(); });
    }

    public bool Locked => _parental.AppLocked;

    /// <summary>Raised on the UI thread when the screen should appear or go.</summary>
    public event Action? Changed;

    public void Type(char digit)
    {
        if (!char.IsAsciiDigit(digit) || _digits.Length >= 8) return;
        _digits += digit;
        Message = "";
        Dots = new string('●', _digits.Length);
    }

    public void Erase()
    {
        if (_digits.Length == 0) return;
        _digits = _digits[..^1];
        Dots = new string('●', _digits.Length);
    }

    public void Clear() { _digits = ""; Dots = ""; }

    public void Submit()
    {
        if (_digits.Length == 0) return;
        var pin = _digits;
        Clear();
        Message = _parental.TryOpen(pin) ?? "";
    }

    /// <summary>"Forgot PIN": the backup word chosen with it.</summary>
    public void UseWord()
    {
        if (!_parental.HasWord) { Message = "No backup word was set for this PIN."; return; }
        if (Dialogs.Prompt("Forgot PIN", "Type your backup word.", "", secret: true) is not { } word) return;
        Clear();
        Message = _parental.TryOpen(word) ?? "";
    }
}
