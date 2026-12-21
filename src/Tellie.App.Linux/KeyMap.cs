using Avalonia.Input;
using Tellie.App.Infrastructure;

namespace Tellie.App.Linux;

/// <summary>Avalonia key to the shared <see cref="UiKey"/>, as <c>KeyMap</c> does for WPF.</summary>
public static class KeyMap
{
    public static UiKey ToUi(Key k) => k switch
    {
        Key.D0 => UiKey.D0, Key.D1 => UiKey.D1, Key.D2 => UiKey.D2, Key.D3 => UiKey.D3, Key.D4 => UiKey.D4,
        Key.D5 => UiKey.D5, Key.D6 => UiKey.D6, Key.D7 => UiKey.D7, Key.D8 => UiKey.D8, Key.D9 => UiKey.D9,
        Key.NumPad0 => UiKey.NumPad0, Key.NumPad1 => UiKey.NumPad1, Key.NumPad2 => UiKey.NumPad2, Key.NumPad3 => UiKey.NumPad3, Key.NumPad4 => UiKey.NumPad4,
        Key.NumPad5 => UiKey.NumPad5, Key.NumPad6 => UiKey.NumPad6, Key.NumPad7 => UiKey.NumPad7, Key.NumPad8 => UiKey.NumPad8, Key.NumPad9 => UiKey.NumPad9,
        Key.A => UiKey.A, Key.F => UiKey.F, Key.M => UiKey.M, Key.R => UiKey.R, Key.S => UiKey.S,
        Key.Left => UiKey.Left, Key.Right => UiKey.Right, Key.Up => UiKey.Up, Key.Down => UiKey.Down, Key.PageUp => UiKey.PageUp, Key.PageDown => UiKey.PageDown,
        Key.Enter => UiKey.Enter, Key.Escape => UiKey.Escape, Key.Space => UiKey.Space, Key.F11 => UiKey.F11, Key.MediaPlayPause => UiKey.MediaPlayPause,
        Key.OemOpenBrackets => UiKey.OemOpenBrackets, Key.OemCloseBrackets => UiKey.OemCloseBrackets,
        Key.None => UiKey.None,
        _ => UiKey.Other,
    };

    public static UiModifiers ToUi(KeyModifiers m) =>
        (m.HasFlag(KeyModifiers.Alt) ? UiModifiers.Alt : 0) | (m.HasFlag(KeyModifiers.Control) ? UiModifiers.Control : 0)
        | (m.HasFlag(KeyModifiers.Shift) ? UiModifiers.Shift : 0) | (m.HasFlag(KeyModifiers.Meta) ? UiModifiers.Windows : 0);
}
