// The actions that can have a key: each menu item, context menu item and toolbar item. An item that is in several
// places is one action.
namespace LrcEditor.Core;

/// <summary>
/// Where the keys of an action act. Two actions in different areas can have the same key. The waveform area is active
/// while the pointer is on the waveform, and the lines area while lines are selected. The general area is always
/// active. The active area with the highest value gets the key. The word timings area belongs to the Set word timings
/// window, and its keys do nothing in the main window.
/// </summary>
public enum KeyArea
{
    General,
    Lines,
    Waveform,
    WordTimings,
}

/// <summary>
/// One action. Condition says what the action needs, or is null if it needs nothing. InTextFields marks an action whose
/// key also works while a text field is active. Repeats marks an action that runs again while its key stays down.
/// </summary>
public sealed record KeyAction(string Id, string Name, string? DefaultKey = null, string? Condition = null,
    bool InTextFields = false, bool Repeats = false, KeyArea Area = KeyArea.General)
{
    private const KeyArea LINES_AREA = KeyArea.Lines;
    private const KeyArea WAVEFORM_AREA = KeyArea.Waveform;
    private const string SONG = "Song open";
    private const string GRID = "Beat grid";
    private const string SONG_GRID = "Song open, beat grid";
    private const string LINES = "Lines in the table";
    private const string SELECTED = "Line selected";
    private const string SONG_SELECTED = "Song open, line selected";
    private const string GROUP = "2 or more lines selected";
    private const string SECTIONS = "2 or more tempo sections";
    private const string POINTER = "Pointer on the waveform, beat grid";
    private const string POINTER_SECTIONS = "Pointer on the waveform, 2 or more tempo sections";
    private const string WORD_WINDOW = "Set word timings window";
    private const string WORDS_SELECTED = "Set word timings window, words selected";
    private const string OUTSIDE_FIELDS = "outside text fields";

    public KeyChord? Default => KeyChord.Parse(DefaultKey);

    /// <summary>
    /// Says when a key of this action works. A key that types text never works in a text field, whatever the action.
    /// </summary>
    public string Context(KeyChord? chord)
    {
        var condition = Condition;
        if (!InTextFields || chord is { IsTextInput: true })
            condition = condition is null ? OUTSIDE_FIELDS : $"{condition}, {OUTSIDE_FIELDS}";
        return condition is null ? "Any time" : char.ToUpperInvariant(condition[0]) + condition[1..];
    }

    /// <summary>All actions, in the order of the menus and the toolbars.</summary>
    public static IReadOnlyList<KeyAction> All { get; } =
    [
        new("file.openSong", "File > Open song", "Ctrl+O", null, true),
        new("file.openProject", "File > Open project", "Ctrl+Shift+O", null, true),
        new("file.openRecent", "File > Open recent", null, "Recent files", true),
        new("file.closeSong", "File > Close song", "Ctrl+W", SONG, true),
        new("file.save", "File > Save", "Ctrl+S", null, true),
        new("file.saveAs", "File > Save as", "Ctrl+Shift+S", null, true),
        new("file.embedSong", "File > Embed song", null, SONG, true),
        new("file.embedVocals", "File > Embed vocals", null, SONG, true),
        new("file.embedKaraoke", "File > Embed karaoke", null, SONG, true),
        new("file.importLrc", "File > Import .lrc", null, null, true),
        new("file.exportLrc", "File > Export .lrc", "Ctrl+E", null, true),
        new("file.exportLrcWords", "File > Export enhanced .lrc", "Ctrl+Shift+E", "Lines with word timings", true),
        new("file.exportUnsynced", "File > Export unsynced lyrics", "Ctrl+Alt+E", LINES, true),
        new("file.exportKaraoke", "File > Export karaoke", null, SONG, true),
        new("file.exportVocals", "File > Export vocals", null, SONG, true),
        new("file.tagSynced", "File > Save synced lyrics to song tags", null, "Song open, lines with a time", true),
        new("file.tagUnsynced", "File > Save unsynced lyrics to song tags", null, "Song open, lines in the table", true),
        new("file.exit", "File > Exit", null, null, true),

        new("edit.undo", "Edit > Undo", "Ctrl+Z", "A change to undo", Repeats: true),
        new("edit.redo", "Edit > Redo", "Ctrl+Y", "A change to redo", Repeats: true),
        new("edit.addLine", "Edit > Add line at playhead", "Enter"),
        new("edit.deleteLine", "Edit > Delete line", "Del", SELECTED, Area: LINES_AREA),
        new("edit.selectAll", "Edit > Select all", "Ctrl+A", LINES),
        new("edit.firstLine", "Edit > Go to first line", "Home", LINES),
        new("edit.lastLine", "Edit > Go to last line", "End", LINES),
        new("edit.deselect", "Edit > Deselect", "Esc", SELECTED, Area: LINES_AREA),
        new("edit.duplicate", "Edit > Duplicate selection", "Ctrl+D", SONG_SELECTED, Area: LINES_AREA),
        new("edit.copy", "Edit > Copy selection", "Ctrl+C", SELECTED, Area: LINES_AREA),
        new("edit.paste", "Edit > Paste at playhead", "Ctrl+V", "Song open, lines on the clipboard"),
        new("edit.quantize", "Edit > Quantize", null, GRID),
        new("tempo.restartBar", "Edit > Tempo > Restart bar at playhead", null, SONG_GRID),
        new("tempo.startSection", "Edit > Tempo > Start section at playhead", null, SONG_GRID),
        new("tempo.deleteSection", "Edit > Tempo > Delete section at playhead", null, SECTIONS),
        new("tempo.useTempo", "Edit > Tempo > Use tempo at playhead for the whole song", null, SECTIONS),
        new("edit.unsyncedLyrics", "Edit > Unsynced lyrics", null, SONG),
        new("edit.resetLyrics", "Edit > Reset lyrics from file", null, SONG),
        new("edit.clearLyrics", "Edit > Clear lyrics", null, LINES),
        new("edit.generateLyrics", "Edit > Whisper > Generate lyrics", null, SONG),
        new("edit.generateTimings", "Edit > Whisper > Generate timings", null, "Song open, lines in the table"),
        new("edit.resetTiming", "Edit > Reset line timing", null, "Lines with a time"),

        new("lines.insertBefore", "Lines > Insert line before", "Ins", SELECTED, Area: LINES_AREA),
        new("lines.insertAfter", "Lines > Insert line after", null, SELECTED, Area: LINES_AREA),
        new("lines.movePlayhead", "Lines > Move playhead here", "Ctrl+Space", SONG_SELECTED, Area: LINES_AREA),
        new("lines.setWords", "Lines > Set word timings", null, SONG_SELECTED, Area: LINES_AREA),
        new("lines.clearWords", "Lines > Clear word timings", null, "Line with word timings selected",
            Area: LINES_AREA),
        new("lines.copyWords", "Lines > Copy word timings", null, "One line with word timings selected",
            Area: LINES_AREA),
        new("lines.pasteWords", "Lines > Paste word timings", null,
            "Line selected with as many words as the copied line", Area: LINES_AREA),
        new("lines.snapToGrid", "Lines > Snap to grid", null, "Beat grid, line selected", Area: LINES_AREA),
        new("lines.snapToPlayhead", "Lines > Snap to playhead", "Ctrl+Enter", SONG_SELECTED, Area: LINES_AREA),
        new("lines.clearTiming", "Lines > Clear timing", null, SELECTED, Area: LINES_AREA),
        new("lines.copyOffsets", "Lines > Copy offsets", null, GROUP, Area: LINES_AREA),
        new("lines.pasteOffsets", "Lines > Paste offsets", null, "As many lines selected as offsets copied",
            Area: LINES_AREA),

        new("waveform.makeSection", "Waveform > Make selection a section", null,
            "Pointer on the waveform, range selected", Area: WAVEFORM_AREA),
        new("waveform.restartBar", "Waveform > Restart bar here", null, POINTER, Area: WAVEFORM_AREA),
        new("waveform.startSection", "Waveform > Start section here", null, POINTER, Area: WAVEFORM_AREA),
        new("waveform.deleteSection", "Waveform > Delete section here", null, POINTER_SECTIONS, Area: WAVEFORM_AREA),
        new("waveform.useTempo", "Waveform > Use tempo here for the whole song", null, POINTER_SECTIONS,
            Area: WAVEFORM_AREA),

        new("words.playPause", "Word timings > Play/Pause", "F5", WORD_WINDOW, true, Area: KeyArea.WordTimings),
        new("words.playSelection", "Word timings > Play from selection", "F6", WORD_WINDOW, true,
            Area: KeyArea.WordTimings),
        new("words.setAtPlayhead", "Word timings > Set at playhead", "F7", WORDS_SELECTED, true,
            Area: KeyArea.WordTimings),
        new("words.clearTime", "Word timings > Clear time", "F8", WORDS_SELECTED, true, Area: KeyArea.WordTimings),
        new("words.setEndAtPlayhead", "Word timings > Set end at playhead", "F9", WORD_WINDOW, true,
            Area: KeyArea.WordTimings),
        new("words.clearEnd", "Word timings > Clear end", null, WORD_WINDOW, true, Area: KeyArea.WordTimings),
        new("words.clearAll", "Word timings > Clear all", null, WORD_WINDOW, true, Area: KeyArea.WordTimings),

        new("playback.playPause", "Playback > Play/Pause", "Space", SONG),
        new("playback.stop", "Playback > Stop", null, SONG),
        new("playback.goToStart", "Playback > Go to start", "Ctrl+Home", SONG),
        new("playback.goToEnd", "Playback > Go to end", "Ctrl+End", SONG),
        new("playback.previousLine", "Playback > Previous line", "Ctrl+PageUp", "Song open, lines in the table",
            Repeats: true),
        new("playback.nextLine", "Playback > Next line", "Ctrl+PageDown", "Song open, lines in the table",
            Repeats: true),
        new("playback.back64", "Playback > Back 1/64", "Alt+Shift+Left", SONG_GRID, Repeats: true),
        new("playback.back32", "Playback > Back 1/32", "Ctrl+Shift+Left", SONG_GRID, Repeats: true),
        new("playback.back16", "Playback > Back 1/16", "Shift+Left", SONG_GRID, Repeats: true),
        new("playback.back8", "Playback > Back 1/8", "Left", SONG_GRID, Repeats: true),
        new("playback.back4", "Playback > Back 1/4", "Ctrl+Left", SONG_GRID, Repeats: true),
        new("playback.backBar", "Playback > Back 1 bar", "Alt+Left", SONG_GRID, Repeats: true),
        new("playback.forwardBar", "Playback > Forward 1 bar", "Alt+Right", SONG_GRID, Repeats: true),
        new("playback.forward4", "Playback > Forward 1/4", "Ctrl+Right", SONG_GRID, Repeats: true),
        new("playback.forward8", "Playback > Forward 1/8", "Right", SONG_GRID, Repeats: true),
        new("playback.forward16", "Playback > Forward 1/16", "Shift+Right", SONG_GRID, Repeats: true),
        new("playback.forward32", "Playback > Forward 1/32", "Ctrl+Shift+Right", SONG_GRID, Repeats: true),
        new("playback.forward64", "Playback > Forward 1/64", "Alt+Shift+Right", SONG_GRID, Repeats: true),

        new("view.resetLayout", "View > Reset Layout"),
        new("view.toolbarTop", "View > Toolbar position > Top"),
        new("view.toolbarBelowTable", "View > Toolbar position > Below the table"),
        new("view.toolbarBelowTransport", "View > Toolbar position > Below the transport"),
        new("view.toolbarLeft", "View > Toolbar position > Left"),
        new("view.toolbarRight", "View > Toolbar position > Right"),
        new("view.tableTop", "View > Table position > Top"),
        new("view.tableMiddle", "View > Table position > Between the waveform and the transport"),
        new("view.tableBottom", "View > Table position > Bottom"),
        new("view.waveformAbove", "View > Waveform position > Above the table"),
        new("view.waveformBelow", "View > Waveform position > Below the table"),
        new("view.transportTop", "View > Transport position > Top"),
        new("view.transportMiddle", "View > Transport position > Between the table and the waveform"),
        new("view.transportBottom", "View > Transport position > Bottom"),
        new("view.vocals", "View > Toggle vocals", "Alt+V", SONG),
        new("view.karaoke", "View > Toggle karaoke", "Alt+K", SONG),

        new("tools.downloadModel", "Tools > Whisper > Download model", null, null, true),
        new("tools.checkUpdates", "Tools > Whisper > Check for updates", null, null, true),
        new("tools.findLyrics", "Tools > Find lyrics online", null, null, true),
        new("tools.options", "Tools > Options", "Ctrl+,", null, true),

        new("toolbar.snapping", "Toolbar > Toggle snapping"),
        new("toolbar.gridAuto", "Toolbar > Grid Auto"),
        new("toolbar.grid4", "Toolbar > Grid 1/4"),
        new("toolbar.grid8", "Toolbar > Grid 1/8"),
        new("toolbar.grid16", "Toolbar > Grid 1/16"),
        new("toolbar.grid32", "Toolbar > Grid 1/32"),
        new("toolbar.grid64", "Toolbar > Grid 1/64"),
        new("toolbar.grid128", "Toolbar > Grid 1/128"),
        new("toolbar.bpm", "Toolbar > Go to the BPM field", null, GRID),
        new("toolbar.tap", "Toolbar > Tap", null, SONG),
        new("toolbar.detect", "Toolbar > Detect", null, SONG),
        new("toolbar.beatsPerBar", "Toolbar > Go to the Time field for beats"),
        new("toolbar.beatUnit", "Toolbar > Go to the Time field for the note value"),
        new("toolbar.beatOneHere", "Toolbar > Beat 1 here", null, GRID),
        new("toolbar.metronome", "Toolbar > Metronome"),
        new("toolbar.metronomeUp", "Toolbar > Metronome volume up", Repeats: true),
        new("toolbar.metronomeDown", "Toolbar > Metronome volume down", Repeats: true),
        new("toolbar.volumeUp", "Toolbar > Volume up", "Shift+Home", Repeats: true),
        new("toolbar.volumeDown", "Toolbar > Volume down", "Shift+End", Repeats: true),
        new("toolbar.speedUp", "Toolbar > Speed up", "Shift+PageUp"),
        new("toolbar.speedDown", "Toolbar > Speed down", "Shift+PageDown"),
    ];
}
