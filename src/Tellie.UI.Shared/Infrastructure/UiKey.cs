namespace Tellie.App.Infrastructure;

/// <summary>The keys the player's shared key handling cares about, named as in WPF and Avalonia. Each head maps its own key type to this.</summary>
public enum UiKey
{
    None, Other,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    NumPad0, NumPad1, NumPad2, NumPad3, NumPad4, NumPad5, NumPad6, NumPad7, NumPad8, NumPad9,
    A, F, M, R, S,
    Left, Right, Up, Down, PageUp, PageDown,
    Enter, Escape, Space, F11, MediaPlayPause, OemOpenBrackets, OemCloseBrackets,
}

[Flags]
public enum UiModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }
