// Tests for the key model: chord text, recording from presses and releases, the binding rules and keybinds.json.
namespace LrcEditor.Core.Tests;

public sealed class KeybindTests : IDisposable
{
    private const int SHIFT = 0x10;
    private const int CTRL = 0x11;
    private const int ALT = 0x12;

    private readonly string _path = Path.Combine(Path.GetTempPath(), "lrc-keys-" + Guid.NewGuid().ToString("N"),
        "keybinds.json");

    public void Dispose()
    {
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    private static KeyChord Chord(string text) => KeyChord.Parse(text)!;

    [Theory]
    [InlineData("Ctrl+S", "Ctrl+S")]
    [InlineData("shift + ctrl + left", "Ctrl+Shift+Left")]
    [InlineData("W+Q", "Q+W")]
    [InlineData("Ctrl+,", "Ctrl+,")]
    [InlineData("NumPlus", "NumPlus")]
    [InlineData("Alt+Key173", "Alt+Key173")]
    [InlineData("F12", "F12")]
    [InlineData("5", "5")]
    public void Parse_GivesTheStandardText(string text, string expected) =>
        Assert.Equal(expected, KeyChord.Parse(text)?.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Nothing")]
    [InlineData("None+S")]
    [InlineData("Key17")]
    [InlineData("Key999")]
    public void Parse_BadText_IsNull(string? text) => Assert.Null(KeyChord.Parse(text));

    [Fact]
    public void EveryKey_RoundTripsThroughItsText()
    {
        foreach (var key in Enumerable.Range(0, 256).Where(KeyChord.IsKey))
        {
            var chord = new KeyChord(KeyModifiers.Ctrl | KeyModifiers.Alt, [key]);
            Assert.Equal(chord, KeyChord.Parse(chord.ToString()));
        }
    }

    [Theory]
    [InlineData("S", true)]
    [InlineData("Shift+Left", true)]
    [InlineData("Ctrl+C", true)]
    [InlineData("Ctrl+Shift+Left", true)]
    [InlineData("Ctrl+Alt+E", true)]
    [InlineData("Ctrl+S", false)]
    [InlineData("Alt+Left", false)]
    [InlineData("F5", false)]
    [InlineData("Shift+F5", false)]
    public void IsTextInput_MarksTheKeysOfATextField(string text, bool expected) =>
        Assert.Equal(expected, Chord(text).IsTextInput);

    [Fact]
    public void Recorder_CommitsWhenTheLastKeyIsUp()
    {
        var recorder = new KeyRecorder();
        recorder.Down(CTRL);
        recorder.Down(SHIFT);
        recorder.Down('K');
        recorder.Down('K');
        Assert.Equal("Ctrl+Shift+K", recorder.Text);
        Assert.Null(recorder.Up(CTRL));
        Assert.Null(recorder.Up('K'));
        Assert.Equal("Ctrl+Shift+K", recorder.Text);
        Assert.Equal(Chord("Ctrl+Shift+K"), recorder.Up(SHIFT));
    }

    [Fact]
    public void Recorder_TakesSeveralKeys()
    {
        var recorder = new KeyRecorder();
        recorder.Down('Q');
        recorder.Down('W');
        Assert.Null(recorder.Up('Q'));
        Assert.Equal(Chord("Q+W"), recorder.Up('W'));
    }

    [Fact]
    public void Recorder_AnotherKeyWhileCtrlStaysDown_ReplacesTheFirst()
    {
        var recorder = new KeyRecorder();
        recorder.Down(CTRL);
        recorder.Down('J');
        recorder.Up('J');
        recorder.Down('K');
        recorder.Up('K');
        Assert.Equal(Chord("Ctrl+K"), recorder.Up(CTRL));
    }

    [Fact]
    public void Recorder_ModifiersAlone_StartAgain()
    {
        var recorder = new KeyRecorder();
        recorder.Down(ALT);
        Assert.Null(recorder.Up(ALT));
        Assert.Equal("", recorder.Text);
        recorder.Down('A');
        Assert.Equal(Chord("A"), recorder.Up('A'));
    }

    [Fact]
    public void Recorder_IgnoresWindowsKeyAndUnknownReleases()
    {
        var recorder = new KeyRecorder();
        recorder.Down(0x5B);
        Assert.Null(recorder.Up('X'));
        Assert.Equal("", recorder.Text);
    }

    [Fact]
    public void Actions_HaveUniqueIdsNamesAndDefaults()
    {
        Assert.Equal(KeyAction.All.Count, KeyAction.All.Select(a => a.Id).Distinct().Count());
        Assert.Equal(KeyAction.All.Count, KeyAction.All.Select(a => a.Name).Distinct().Count());
        var defaults = KeyAction.All.Where(a => a.DefaultKey is not null).ToList();
        Assert.All(defaults, a => Assert.Equal(a.DefaultKey, a.Default?.ToString()));
        Assert.Equal(defaults.Count, defaults.Select(a => a.Default).Distinct().Count());
    }

    [Fact]
    public void Context_FollowsTheKey()
    {
        var save = KeyAction.All.Single(a => a.Id == "file.save");
        Assert.Equal("Any time", save.Context(Chord("Ctrl+S")));
        Assert.Equal("Outside text fields", save.Context(Chord("S")));
        Assert.Equal("Line selected, outside text fields",
            KeyAction.All.Single(a => a.Id == "edit.deleteLine").Context(null));
    }

    [Fact]
    public void Set_TakesTheKeyFromTheOtherAction()
    {
        var binds = new Keybinds();
        Assert.Equal("file.save", binds.Owner(Chord("Ctrl+S"), "edit.quantize")?.Id);
        binds.Set("edit.quantize", Chord("Ctrl+S"));
        Assert.Null(binds["file.save"]);
        Assert.Equal(Chord("Ctrl+S"), binds["edit.quantize"]);
    }

    [Fact]
    public void ResetAll_BringsBackEveryDefault()
    {
        var binds = new Keybinds();
        Assert.True(binds.AllDefault);
        binds.Set("edit.quantize", Chord("Ctrl+S"));
        binds.Set("edit.undo", null);
        Assert.False(binds.AllDefault);
        binds.ResetAll();
        Assert.True(binds.AllDefault);
        Assert.Equal(Chord("Ctrl+S"), binds["file.save"]);
        Assert.Null(binds["edit.quantize"]);
    }

    [Fact]
    public void DifferentAreas_ShareAKey_HighestAreaFirst()
    {
        var binds = new Keybinds();
        var key = Chord("B");
        binds.Set("tempo.restartBar", key);
        Assert.Null(binds.Owner(key, "waveform.restartBar"));
        binds.Set("waveform.restartBar", key);
        Assert.Null(binds.Owner(key, "lines.snapToGrid"));
        binds.Set("lines.snapToGrid", key);
        Assert.Equal(["waveform.restartBar", "lines.snapToGrid", "tempo.restartBar"],
            binds.Match(KeyModifiers.None, 'B', _ => false)?.Actions.Select(a => a.Id));

        Assert.Equal("waveform.restartBar", binds.Owner(key, "waveform.useTempo")?.Id);
        binds.Set("waveform.useTempo", key);
        Assert.Null(binds["waveform.restartBar"]);
        Assert.Equal(key, binds["tempo.restartBar"]);

        binds.Save(_path);
        var loaded = Keybinds.Load(_path);
        Assert.All(KeyAction.All, a => Assert.Equal(binds[a.Id], loaded[a.Id]));
    }

    [Fact]
    public void Areas_FollowTheContext()
    {
        Assert.All(KeyAction.All, a => Assert.Equal(a.Area == KeyArea.Waveform, a.Context(null).StartsWith("Pointer")));
        Assert.All(KeyAction.All.Where(a => a.Context(null).Contains("selected") && a.Area < KeyArea.Waveform),
            a => Assert.Equal(KeyArea.Lines, a.Area));
        Assert.All(KeyAction.All,
            a => Assert.Equal(a.Area == KeyArea.WordTimings, a.Context(null).StartsWith("Set word timings window")));
    }

    [Fact]
    public void Match_WordWindow_HasItsOwnActionsAndTheSharedOnes()
    {
        var binds = new Keybinds();
        const int F7 = 0x76;
        const int SPACE = 0x20;
        Assert.Null(binds.Match(KeyModifiers.None, F7, _ => false));
        Assert.Equal("words.setAtPlayhead", Word(F7)?.Actions.Single().Id);
        Assert.Equal("playback.playPause", Word(SPACE)?.Actions.Single().Id);
        Assert.Null(binds.Match(KeyModifiers.Ctrl, 'S', _ => false, true, id => id.StartsWith("playback.")));
        // The own action of the window comes first.
        binds.Set("words.clearAll", Chord("Space"));
        Assert.Equal(["words.clearAll", "playback.playPause"], Word(SPACE)?.Actions.Select(a => a.Id));
        Assert.Equal("playback.playPause", binds.Match(KeyModifiers.None, SPACE, _ => false)?.Actions.Single().Id);

        (KeyChord Chord, IReadOnlyList<KeyAction> Actions)? Word(int key) =>
            binds.Match(KeyModifiers.None, key, _ => false, true, id => id.StartsWith("playback."));
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var binds = new Keybinds();
        binds.Clone().Set("file.save", null);
        Assert.Equal(Chord("Ctrl+S"), binds["file.save"]);
    }

    [Fact]
    public void Match_NeedsAllKeysAndTheExactModifiers()
    {
        var binds = new Keybinds();
        binds.Set("edit.quantize", Chord("Q+W"));
        binds.Set("toolbar.tap", Chord("W"));
        Assert.Equal("edit.quantize", binds.Match(KeyModifiers.None, 'W', k => k == 'Q')?.Actions.Single().Id);
        Assert.Equal("toolbar.tap", binds.Match(KeyModifiers.None, 'W', _ => false)?.Actions.Single().Id);
        Assert.Null(binds.Match(KeyModifiers.Shift, 'W', _ => false));
        Assert.Null(binds.Match(KeyModifiers.None, 'Q', _ => false));
    }

    [Fact]
    public void Save_Load_KeepsChangesAndClearedKeys()
    {
        var binds = new Keybinds();
        binds.Set("edit.quantize", Chord("Ctrl+S"));
        binds.Set("playback.stop", Chord("Ctrl+'"));
        binds.Save(_path);
        var loaded = Keybinds.Load(_path);
        Assert.All(KeyAction.All, a => Assert.Equal(binds[a.Id], loaded[a.Id]));
        Assert.Contains("Ctrl+S", File.ReadAllText(_path));
        Assert.DoesNotContain("file.openSong", File.ReadAllText(_path));
    }

    [Fact]
    public void Load_KeyFromTheFileWinsOverADefault()
    {
        Write("""{ "edit.quantize": "Ctrl+S", "gone.action": "F1", "file.exit": "Bad+Key", "edit.undo": null }""");
        var binds = Keybinds.Load(_path);
        Assert.Equal(Chord("Ctrl+S"), binds["edit.quantize"]);
        Assert.Null(binds["file.save"]);
        Assert.Null(binds["edit.undo"]);
        Assert.Null(binds["file.exit"]);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    [InlineData("""{ "file.save": 5 }""")]
    public void Load_BadFile_GivesTheDefaults(string text)
    {
        Write(text);
        Assert.Equal(Chord("Ctrl+S"), Keybinds.Load(_path)["file.save"]);
    }

    private void Write(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, text);
    }
}
