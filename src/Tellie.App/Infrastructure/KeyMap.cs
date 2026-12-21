using System.Windows.Input;

namespace Tellie.App.Infrastructure;

/// <summary>WPF keys to the shared key type the player's key handling uses.</summary>
public static class KeyMap
{
    public static UiKey ToUi(Key key) => key switch
    {
        Key.None => UiKey.None,
        Key.Return => UiKey.Enter,
        >= Key.D0 and <= Key.D9 => UiKey.D0 + (key - Key.D0),
        >= Key.NumPad0 and <= Key.NumPad9 => UiKey.NumPad0 + (key - Key.NumPad0),
        _ => Enum.TryParse<UiKey>(key.ToString(), out var k) ? k : UiKey.Other,
    };

    public static UiModifiers ToUi(ModifierKeys mods) => (UiModifiers)(int)mods;
}
