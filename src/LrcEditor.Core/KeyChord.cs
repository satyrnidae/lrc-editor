// A key combination: modifiers and one or more other keys that are held together. The text form is for the UI and for
// keybinds.json, for example "Ctrl+Shift+S" or "Q+W". Keys are Windows virtual-key codes.
using System.Globalization;

namespace LrcEditor.Core;

[Flags]
public enum KeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
}

public sealed class KeyChord : IEquatable<KeyChord>
{
    private const int FIRST_FUNCTION_KEY = 0x70;
    private const int LAST_FUNCTION_KEY = 0x87;
    private const int LAST_KEY = 0xFE;
    private const string UNNAMED_PREFIX = "Key";

    /// <summary>Names of the keys. The punctuation keys have the names of the US layout.</summary>
    private static readonly Dictionary<int, string> NAMES = BuildNames();

    private static readonly Dictionary<string, int> CODES =
        NAMES.ToDictionary(n => n.Value, n => n.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Keys that a text field uses together with Ctrl.</summary>
    private static readonly HashSet<int> EDIT_KEYS =
    [
        'A', 'C', 'V', 'X', 'Y', 'Z', CODES["Left"], CODES["Right"], CODES["Up"], CODES["Down"], CODES["Home"],
        CODES["End"], CODES["Backspace"], CODES["Del"], CODES["Ins"],
    ];

    /// <exception cref="ArgumentException">There is no key, or a key cannot be part of a chord.</exception>
    public KeyChord(KeyModifiers modifiers, IEnumerable<int> keys)
    {
        Modifiers = modifiers;
        Keys = [.. keys.Distinct().Order()];
        if (Keys.Count == 0 || !Keys.All(IsKey))
            throw new ArgumentException("A key combination needs at least 1 key that is not a modifier.", nameof(keys));
    }

    public KeyModifiers Modifiers { get; }

    /// <summary>The keys that are not modifiers, in ascending order.</summary>
    public IReadOnlyList<int> Keys { get; }

    /// <summary>
    /// True if a text field needs these keys for typing or editing. Ctrl+Alt also types characters, because it equals
    /// AltGr.
    /// </summary>
    public bool IsTextInput
    {
        get
        {
            if (Keys.All(k => k is >= FIRST_FUNCTION_KEY and <= LAST_FUNCTION_KEY)) return false;
            var ctrl = Modifiers.HasFlag(KeyModifiers.Ctrl);
            var alt = Modifiers.HasFlag(KeyModifiers.Alt);
            if (ctrl == alt) return true;
            return ctrl && Keys.Any(EDIT_KEYS.Contains);
        }
    }

    /// <summary>The modifier that a virtual-key code stands for, or None.</summary>
    public static KeyModifiers ModifierOf(int key) => key switch
    {
        0x10 or 0xA0 or 0xA1 => KeyModifiers.Shift,
        0x11 or 0xA2 or 0xA3 => KeyModifiers.Ctrl,
        0x12 or 0xA4 or 0xA5 => KeyModifiers.Alt,
        _ => KeyModifiers.None,
    };

    /// <summary>
    /// True for a key that can be part of a chord. Mouse buttons, modifiers, the Windows keys and the codes of input
    /// methods cannot.
    /// </summary>
    public static bool IsKey(int key) =>
        key is > 0x07 and <= LAST_KEY and not (0x5B or 0x5C or 0xE5 or 0xE7) && ModifierOf(key) == KeyModifiers.None;

    /// <summary>Reads the text form. Letter case does not count. Returns null if the text is not a chord.</summary>
    public static KeyChord? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var modifiers = KeyModifiers.None;
        List<int> keys = [];
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (part.Length > 0 && char.IsLetter(part[0]) &&
                Enum.TryParse<KeyModifiers>(part, true, out var modifier) && modifier != KeyModifiers.None)
                modifiers |= modifier;
            else if (CODES.TryGetValue(part, out var key))
                keys.Add(key);
            else if (part.StartsWith(UNNAMED_PREFIX, StringComparison.OrdinalIgnoreCase) &&
                     int.TryParse(part.AsSpan(UNNAMED_PREFIX.Length), NumberStyles.None, CultureInfo.InvariantCulture,
                         out key) && IsKey(key))
                keys.Add(key);
            else
                return null;
        }
        return keys.Count == 0 ? null : new KeyChord(modifiers, keys);
    }

    public override string ToString() => Describe(Modifiers, Keys);

    /// <summary>
    /// The text form of keys that need not be a full chord, for example while the user still presses keys.
    /// </summary>
    public static string Describe(KeyModifiers modifiers, IEnumerable<int> keys)
    {
        List<string> parts = [];
        foreach (var modifier in new[] { KeyModifiers.Ctrl, KeyModifiers.Alt, KeyModifiers.Shift })
            if (modifiers.HasFlag(modifier)) parts.Add(modifier.ToString());
        parts.AddRange(keys.Order().Select(k => NAMES.TryGetValue(k, out var name) ? name : UNNAMED_PREFIX + k));
        return string.Join("+", parts);
    }

    public bool Equals(KeyChord? other) =>
        other is not null && Modifiers == other.Modifiers && Keys.SequenceEqual(other.Keys);

    public override bool Equals(object? obj) => Equals(obj as KeyChord);

    public override int GetHashCode() => HashCode.Combine(Modifiers, Keys.Count, Keys[0]);

    private static Dictionary<int, string> BuildNames()
    {
        var names = new Dictionary<int, string>
        {
            [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x13] = "Pause", [0x14] = "CapsLock",
            [0x1B] = "Esc", [0x20] = "Space", [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home",
            [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down", [0x2C] = "PrintScreen", [0x2D] = "Ins",
            [0x2E] = "Del", [0x5D] = "Menu", [0x6A] = "Num*", [0x6B] = "NumPlus", [0x6D] = "Num-", [0x6E] = "Num.",
            [0x6F] = "Num/", [0x90] = "NumLock", [0x91] = "ScrollLock", [0xBA] = ";", [0xBB] = "=", [0xBC] = ",",
            [0xBD] = "-", [0xBE] = ".", [0xBF] = "/", [0xC0] = "`", [0xDB] = "[", [0xDC] = ((char)0x5C).ToString(),
            [0xDD] = "]", [0xDE] = "'",
        };
        for (var key = '0'; key <= '9'; key++) names[key] = key.ToString();
        for (var key = 'A'; key <= 'Z'; key++) names[key] = key.ToString();
        for (var i = 0; i <= 9; i++) names[0x60 + i] = $"Num{i}";
        for (var key = FIRST_FUNCTION_KEY; key <= LAST_FUNCTION_KEY; key++)
            names[key] = $"F{key - FIRST_FUNCTION_KEY + 1}";
        return names;
    }
}
