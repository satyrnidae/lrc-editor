// The key of each action, and keybinds.json, which holds only the keys that differ from the defaults.
using System.Text.Encodings.Web;
using System.Text.Json;

namespace LrcEditor.Core;

public sealed class Keybinds
{
    // The default encoder writes "+" as an escape sequence, which makes the file hard to read.
    private static readonly JsonSerializerOptions OPTIONS = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Dictionary<string, KeyChord?> _chords;

    /// <summary>Starts with the default keys.</summary>
    public Keybinds() => _chords = KeyAction.All.ToDictionary(a => a.Id, a => a.Default);

    private Keybinds(Keybinds other) => _chords = new Dictionary<string, KeyChord?>(other._chords);

    /// <summary>The keybinds file: keybinds.json next to settings.json.</summary>
    public static string DefaultPath =>
        Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "keybinds.json");

    /// <summary>The key of an action. Null means that the action has no key.</summary>
    public KeyChord? this[string id] => _chords[id];

    public Keybinds Clone() => new(this);

    /// <summary>Sets the key of an action. Another action of the same area loses the key. Null clears it.</summary>
    public void Set(string id, KeyChord? chord)
    {
        if (!_chords.ContainsKey(id)) throw new ArgumentException($"Unknown action: {id}", nameof(id));
        if (chord is not null && Owner(chord, id) is { } owner) _chords[owner.Id] = null;
        _chords[id] = chord;
    }

    /// <summary>
    /// The other action that has this key in the area of the given action, or null. An action in another area is no
    /// conflict.
    /// </summary>
    public KeyAction? Owner(KeyChord chord, string exceptId) =>
        KeyAction.All.FirstOrDefault(a => a.Id != exceptId && a.Area == Area(exceptId) && chord.Equals(_chords[a.Id]));

    private static KeyArea Area(string id) => KeyAction.All.First(a => a.Id == id).Area;

    public bool IsDefault(KeyAction action) => Equals(_chords[action.Id], action.Default);

    /// <summary>True if every action has its default key.</summary>
    public bool AllDefault => KeyAction.All.All(IsDefault);

    /// <summary>Gives every action its default key.</summary>
    public void ResetAll()
    {
        foreach (var action in KeyAction.All) _chords[action.Id] = action.Default;
    }

    /// <summary>
    /// The chord of a key press and its actions, at most one for each area, the highest area first. Each key of the
    /// chord is down, and the pressed key is one of them. The chord with the most keys wins, so that Q+W goes before
    /// W. Only the actions of one window count. For the word window, these are the word timings area and the actions
    /// that shared accepts. For the main window, these are all other areas.
    /// </summary>
    public (KeyChord Chord, IReadOnlyList<KeyAction> Actions)? Match(KeyModifiers modifiers, int pressed,
        Func<int, bool> isDown, bool wordWindow = false, Func<string, bool>? shared = null)
    {
        var actions = KeyAction.All.Where(a =>
            (a.Area == KeyArea.WordTimings) == wordWindow || (shared?.Invoke(a.Id) ?? false)).ToList();
        var match = actions.Select(a => _chords[a.Id])
            .Where(c => c is not null && c.Modifiers == modifiers && c.Keys.Contains(pressed) &&
                        c.Keys.All(k => k == pressed || isDown(k)))
            .MaxBy(c => c!.Keys.Count);
        if (match is null) return null;
        return (match, [.. actions.Where(a => match.Equals(_chords[a.Id])).OrderByDescending(a => a.Area)]);
    }

    /// <summary>
    /// Reads the file. A missing or unreadable file gives the defaults. An unknown action or a bad key is skipped. If
    /// a key from the file is the default of another action of the same area, that action has no key.
    /// </summary>
    public static Keybinds Load(string path)
    {
        var binds = new Keybinds();
        Dictionary<string, string?>? changes;
        try
        {
            if (!File.Exists(path)) return binds;
            changes = JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return binds;
        }
        foreach (var (id, text) in changes ?? [])
        {
            if (!binds._chords.ContainsKey(id)) continue;
            var chord = KeyChord.Parse(text);
            if (chord is not null || string.IsNullOrWhiteSpace(text)) binds.Set(id, chord);
        }
        return binds;
    }

    /// <summary>Writes the keys that differ from the defaults. An empty text means no key.</summary>
    public void Save(string path)
    {
        var changes = KeyAction.All.Where(a => !IsDefault(a))
            .ToDictionary(a => a.Id, a => _chords[a.Id]?.ToString() ?? "");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(changes, OPTIONS));
    }
}
