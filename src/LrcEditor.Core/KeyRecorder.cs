// Records a key combination from key presses and releases. The combination is ready when all keys are up again.
namespace LrcEditor.Core;

/// <summary>
/// Keeps the largest set of keys that were down at the same time. Of two sets of the same size, the later one counts,
/// so that the user can correct a wrong key while Ctrl stays down.
/// </summary>
public sealed class KeyRecorder
{
    private readonly HashSet<int> _held = [];
    private HashSet<int> _best = [];

    /// <summary>The keys so far, for display. Empty before the first key.</summary>
    public string Text => KeyChord.Describe(ModifiersOf(_best), _best.Where(KeyChord.IsKey));

    /// <summary>A key goes down. The repeats of a held key change nothing.</summary>
    public void Down(int key)
    {
        key = Normalize(key);
        if (KeyChord.ModifierOf(key) == KeyModifiers.None && !KeyChord.IsKey(key)) return;
        if (_held.Add(key) && _held.Count >= _best.Count) _best = [.. _held];
    }

    /// <summary>
    /// A key goes up. Returns the chord if this was the last held key. Modifiers alone are not a chord, and the
    /// recording then starts again.
    /// </summary>
    public KeyChord? Up(int key)
    {
        if (!_held.Remove(Normalize(key)) || _held.Count > 0) return null;
        var best = _best;
        _best = [];
        var keys = best.Where(KeyChord.IsKey).ToList();
        return keys.Count == 0 ? null : new KeyChord(ModifiersOf(best), keys);
    }

    private static KeyModifiers ModifiersOf(IEnumerable<int> keys) =>
        keys.Aggregate(KeyModifiers.None, (all, key) => all | KeyChord.ModifierOf(key));

    /// <summary>The left and the right modifier key count as one key.</summary>
    private static int Normalize(int key) => KeyChord.ModifierOf(key) switch
    {
        KeyModifiers.Shift => 0x10,
        KeyModifiers.Ctrl => 0x11,
        KeyModifiers.Alt => 0x12,
        _ => key,
    };
}
