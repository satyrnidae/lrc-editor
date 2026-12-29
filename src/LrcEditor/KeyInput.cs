// Reads a key press of a window for the keybinds: the modifiers, the keys that are down, and the repeat of a held key.
using System.Runtime.InteropServices;
using LrcEditor.Core;

namespace LrcEditor;

public static class KeyInput
{
    private const int WM_REPEAT_BIT = 30;

    public static KeyModifiers Modifiers(Keys keyData)
    {
        var modifiers = KeyModifiers.None;
        if (keyData.HasFlag(Keys.Control)) modifiers |= KeyModifiers.Ctrl;
        if (keyData.HasFlag(Keys.Alt)) modifiers |= KeyModifiers.Alt;
        if (keyData.HasFlag(Keys.Shift)) modifiers |= KeyModifiers.Shift;
        return modifiers;
    }

    /// <summary>True if the message comes from a key that stays down.</summary>
    public static bool IsRepeat(Message message) => ((message.LParam.ToInt64() >> WM_REPEAT_BIT) & 1) != 0;

    public static bool IsDown(int key) => GetKeyState(key) < 0;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);
}
