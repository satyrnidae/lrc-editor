# LRC Editor Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a WinForms tool that adds timestamps to lyrics against a playing song and imports and exports `.lrc`.

**Architecture:** A `LrcEditor.Core` library holds all logic that a test can reach: time format, lyric document, `.lrc`
format, project file, peak calculation, waveform geometry, audio reader. A `LrcEditor` WinForms app holds the playback
controller, the waveform control and the main form. xUnit tests cover Core. The app is verified by hand.

**Tech Stack:** C#, WinForms, NAudio, NAudio.Vorbis, xUnit, System.Text.Json.

**Spec:** `docs/design.md`

## Global Constraints

- Target framework `net11.0-windows` for all three projects. (Only the 11.0 preview SDK is installed. Use
  `net8.0-windows` if an 8.0 SDK exists.)
- NuGet packages: `NAudio` and `NAudio.Vorbis` (Core), xUnit (Tests).
- Formats to open: `.mp3`, `.flac`, `.m4a`, `.ogg`, `.wav`. `.ogg` goes through `NAudio.Vorbis`. The others go
  through `AudioFileReader` (Media Foundation).
- Line-level timing only. No waveform zoom. Waveform fits the pane width. Click seeks.
- `.lyricproj` is JSON, version 1. It embeds the lyrics. It stores the song path as a relative and an absolute path.
- `.lrc` time format is `[mm:ss.xx]` with centiseconds. Minutes may exceed 99. Export rounds to the nearest centisecond.
- Playback timer interval is about 30 ms. Skip buttons jump 5 seconds.
- The tool never writes to the song file.
- The window uses the standard Windows title bar and one standard `MenuStrip` File menu. Open, Save, Import and
  Export have no toolbar buttons.
- Layout from top to bottom: menu bar, Add and Delete buttons, lyric table, waveform pane, transport row.
- All code comment lines stay within 120 characters. A script description comment goes before the `using` lines.
- The folder `C:\Users\maskr\sandbox\lrc-editor` is not a git repository. The plan has no commit steps. If the user
  runs `git init`, commits must be signed and use a gitmoji subject.
- File layout:

```
lrc-editor/
  LrcEditor.sln
  src/LrcEditor.Core/   TimeFormat.cs LyricLine.cs LyricDocument.cs LrcFormat.cs ProjectFile.cs
                        PeakCalculator.cs WaveformGeometry.cs AudioReader.cs
  src/LrcEditor/        Program.cs MainForm.cs WaveformControl.cs PlaybackController.cs
  tests/LrcEditor.Core.Tests/
```

## Review Focus

- Two lines with the same timestamp. Expected: both stay, and order stays stable (new line goes after the old one).
- A `.lrc` line with a timestamp and no text, and lines that are neither tags nor timestamps. Expected: the empty line
  becomes a row with empty text. The other lines are ignored. No crash.
- A `.lrc` file with a BOM, CRLF line endings, or non-ASCII text. Expected: all parse. Export writes UTF-8 without BOM.
- Bad text typed in the time cell. Expected: the cell reverts to the old time and the app shows no exception.
- A corrupt or unsupported song file, and a click on the waveform before the peaks finish. Expected: an error
  message for the file, and no seek and no crash for the click.

---

### Task 1: Solution scaffold

**Files:**
- Create: `LrcEditor.sln`, `src/LrcEditor.Core/LrcEditor.Core.csproj`, `src/LrcEditor/LrcEditor.csproj`,
  `src/LrcEditor/Program.cs`, `tests/LrcEditor.Core.Tests/LrcEditor.Core.Tests.csproj`

**Interfaces:**
- Produces: three projects that build. `LrcEditor` and the tests project reference `LrcEditor.Core`. Root namespace of
  Core is `LrcEditor.Core`. `LrcEditor` has `UseWindowsForms` and `OutputType` `WinExe`.

- [ ] **Step 1: Create the solution and projects with `dotnet new` (`classlib`, `winforms`, `xunit`) in the folders above.**
  Set `TargetFramework` to `net11.0-windows` in each. Add NuGet `NAudio` and `NAudio.Vorbis` to Core.
- [ ] **Step 2: Add a smoke test `Smoke.Passes` in the tests project that asserts `true`.**
- [ ] **Step 3: Run `dotnet build LrcEditor.sln` and `dotnet test LrcEditor.sln`.**
  Expected: build succeeds, one test passes. If xUnit fails on the preview SDK, report the error to the user.
- [ ] **Step 4: Delete the smoke test.**

### Task 2: `TimeFormat`

**Files:**
- Create: `src/LrcEditor.Core/TimeFormat.cs`
- Test: `tests/LrcEditor.Core.Tests/TimeFormatTests.cs`

**Interfaces:**
- Produces: `static class TimeFormat` with `string Format(long ms)` and `bool TryParse(string text, out long ms)`.

- [ ] **Step 1: Write failing tests.**
  - `Format(12400) == "00:12.40"`, `Format(12405) == "00:12.41"` (round half up), `Format(0) == "00:00.00"`.
  - `Format(6_000_000) == "100:00.00"`.
  - `TryParse("00:12.40")` gives 12400. `TryParse("1:02")` gives 62000. `TryParse("00:12.4")` gives 12400.
  - `TryParse("00:12.345")` gives 12345.
  - These return false: `"abc"`, `""`, `"00:75.00"`, `"-1:00"`, `"00:12.4567"`.
- [ ] **Step 2: Run `dotnet test --filter TimeFormatTests`. Expected: FAIL (type missing).**
- [ ] **Step 3: Implement both methods. Use one compiled regex `^(\d+):(\d{1,2})(?:\.(\d{1,3}))?$`.
  Seconds must be below 60. Pad the fraction to three digits.**
- [ ] **Step 4: Run the tests. Expected: PASS.**

### Task 3: `LyricLine` and `LyricDocument`

**Files:**
- Create: `src/LrcEditor.Core/LyricLine.cs`, `src/LrcEditor.Core/LyricDocument.cs`
- Test: `tests/LrcEditor.Core.Tests/LyricDocumentTests.cs`

**Interfaces:**
- Produces: `record LyricLine(long TimeMs, string Text)`.
- Produces: `class LyricDocument` with `IReadOnlyList<LyricLine> Lines`, `Dictionary<string,string> Tags`,
  `int Add(long timeMs, string text = "")` (returns the new index), `void RemoveAt(int index)`,
  `int SetTime(int index, long timeMs)` (returns the new index after the re-sort), `void SetText(int index, string text)`,
  `int CurrentIndex(long positionMs)` (last line with `TimeMs <= positionMs`, or -1),
  `IReadOnlyList<int> IndicesAfter(long durationMs)` (lines with `TimeMs > durationMs`), `void Clear()`,
  `event Action Changed`.

- [ ] **Step 1: Write failing tests.**
  - `Add` keeps time order. Adding 20, 10, 30 gives order 10, 20, 30.
  - Adding a second line at time 10 returns an index after the first line at 10 (stable order). Both lines remain.
  - `SetTime(0, 50)` on three lines moves the line to index 2 and returns 2.
  - `CurrentIndex(5)` is -1 when the first line is at 10. `CurrentIndex(10)` is 0. `CurrentIndex(25)` is 1 for lines 10, 20, 30.
  - `IndicesAfter(25)` returns `[2]` for lines 10, 20, 30.
  - `Changed` fires once for each of `Add`, `RemoveAt`, `SetTime`, `SetText`, `Clear`.
- [ ] **Step 2: Run `dotnet test --filter LyricDocumentTests`. Expected: FAIL.**
- [ ] **Step 3: Implement with a `List<LyricLine>`. Insert at the first index whose time is greater than the new time.**
- [ ] **Step 4: Run the tests. Expected: PASS.**

### Task 4: `LrcFormat`

**Files:**
- Create: `src/LrcEditor.Core/LrcFormat.cs`
- Test: `tests/LrcEditor.Core.Tests/LrcFormatTests.cs`

**Interfaces:**
- Consumes: `LyricDocument`, `TimeFormat`.
- Produces: `static class LrcFormat` with `LyricDocument Parse(string text)` and `string Write(LyricDocument doc)`.
  Also `void WriteFile(string path, LyricDocument doc)` (UTF-8 without BOM) and
  `LyricDocument ReadFile(string path)` (detects a BOM).

- [ ] **Step 1: Write failing tests.**
  - `Parse("[ar:Artist]\n[00:10.00]a\n[00:20.5][00:30.00]b\r\n")` gives tag `ar=Artist` and lines
    `(10000,"a")`, `(20500,"b")`, `(30000,"b")`.
  - `Parse("[00:10.00]\n")` gives one line with empty text.
  - `Parse("hello\n[00:10.00]a\n")` gives one line. Text without a tag is ignored.
  - `Parse("[offset:+500]\n")` stores tag `offset=+500`. No line time changes.
  - `Parse("\uFEFF[00:10.00]é\n")` via `ReadFile` on a temp file gives text `é`.
  - `Write` on a document with tag `ar=Artist` and line `(12400,"x")` returns `"[ar:Artist]\n[00:12.40]x\n"`.
  - `Parse(Write(doc))` equals `doc` for a document with two lines at the same time (order stays).
  - `WriteFile` output has no BOM (first byte is not 0xEF).
- [ ] **Step 2: Run `dotnet test --filter LrcFormatTests`. Expected: FAIL.**
- [ ] **Step 3: Implement. Tag regex `^\[([A-Za-z]+):(.*)\]$`. Time regex matches one or more leading `[mm:ss(.f{1,3})]`
  groups, then the rest of the line is the text. Split lines on `\r\n` or `\n`. Tag lines are checked after time lines.**
- [ ] **Step 4: Run the tests. Expected: PASS.**

### Task 5: `ProjectFile`

**Files:**
- Create: `src/LrcEditor.Core/ProjectFile.cs`
- Test: `tests/LrcEditor.Core.Tests/ProjectFileTests.cs`

**Interfaces:**
- Consumes: `LyricDocument`.
- Produces: `record LoadedProject(string? SongPath, LyricDocument Document, string StoredSongPath)`.
- Produces: `static class ProjectFile` with `void Save(string projectPath, string songPath, LyricDocument doc)` and
  `LoadedProject Load(string projectPath)`. `SongPath` is null if neither stored path exists.
  `StoredSongPath` is the absolute path, for the "locate the song" prompt.

- [ ] **Step 1: Write failing tests (use a temp directory and a dummy song file).**
  - Save then Load returns the same lines, tags and an existing `SongPath`.
  - After moving the project folder and the song folder together to a new location, Load resolves the song through the
    relative path.
  - After deleting the song, Load returns `SongPath == null`.
  - The saved JSON contains `"version": 1`.
- [ ] **Step 2: Run `dotnet test --filter ProjectFileTests`. Expected: FAIL.**
- [ ] **Step 3: Implement with `System.Text.Json`. Compute the relative path with `Path.GetRelativePath`
  from the project folder. Resolve the relative path with `Path.GetFullPath` against the project folder.**
- [ ] **Step 4: Run the tests. Expected: PASS.**

### Task 6: `PeakCalculator` and `WaveformGeometry`

**Files:**
- Create: `src/LrcEditor.Core/PeakCalculator.cs`, `src/LrcEditor.Core/WaveformGeometry.cs`
- Test: `tests/LrcEditor.Core.Tests/PeakCalculatorTests.cs`, `tests/LrcEditor.Core.Tests/WaveformGeometryTests.cs`

**Interfaces:**
- Produces: `record PeakData(float[] Min, float[] Max)`.
- Produces: `static PeakData PeakCalculator.Compute(ISampleProvider source, long totalFrames, int bucketCount,
  IProgress<double>? progress, CancellationToken ct)`. A frame has one sample for each channel. A bucket takes the
  min and max across all channels of its frames. Bucket for frame `f` is `f * bucketCount / totalFrames`.
  Unreached buckets stay 0.
- Produces: `static class WaveformGeometry` with `long XToMs(int x, int width, long durationMs)` (clamps to
  `0..durationMs`, returns 0 if `durationMs` or `width` is 0) and `int MsToX(long ms, int width, long durationMs)`.

- [ ] **Step 1: Write failing tests.** Use a small `ISampleProvider` test double that serves a `float[]`.
  - Constant 0.5, 1000 frames, 10 buckets: every Min and Max is 0.5.
  - A single sample of 1.0 at frame 505: `Max[5] == 1.0` and other `Max` values are below 1.
  - 5 frames and 10 buckets: no exception, array length is 10.
  - A cancelled token throws `OperationCanceledException`.
  - Progress reports a final value of 1.0.
  - `XToMs(0, 100, 60000) == 0`, `XToMs(50, 100, 60000) == 30000`, `XToMs(-5, 100, 60000) == 0`,
    `XToMs(500, 100, 60000) == 60000`, `XToMs(10, 100, 0) == 0`.
  - `MsToX(30000, 100, 60000) == 50`.
- [ ] **Step 2: Run `dotnet test --filter "PeakCalculatorTests|WaveformGeometryTests"`. Expected: FAIL.**
- [ ] **Step 3: Implement both. Read the source in blocks of 4096 samples. Check the token each block.**
- [ ] **Step 4: Run the tests. Expected: PASS.**

### Task 7: `AudioReader`

**Files:**
- Create: `src/LrcEditor.Core/AudioReader.cs`
- Test: `tests/LrcEditor.Core.Tests/AudioReaderTests.cs`

**Interfaces:**
- Produces: `class AudioOpenException : Exception`.
- Produces: `sealed class AudioReader : IDisposable` with `static AudioReader Open(string path)`,
  `TimeSpan TotalTime`, `TimeSpan CurrentTime { get; set; }`, `ISampleProvider Samples`, `long TotalFrames`.
  The extension `.ogg` (case-insensitive) uses `VorbisWaveReader`. Any other extension uses `AudioFileReader`.
  Every open failure becomes `AudioOpenException` with the file name in the message.

- [ ] **Step 1: Write failing tests.**
  - A 1-second 44.1 kHz mono WAV from `WaveFileWriter` opens. `TotalTime` is within 10 ms of 1 s.
    `TotalFrames` is 44100.
  - Setting `CurrentTime` to 0.5 s and reading 100 samples does not throw.
  - A text file named `x.mp3` throws `AudioOpenException`.
  - A missing path throws `AudioOpenException`.
- [ ] **Step 2: Run `dotnet test --filter AudioReaderTests`. Expected: FAIL.**
- [ ] **Step 3: Implement. Wrap both reader types behind the one `AudioReader` class. Dispose the reader in `Dispose`.**
- [ ] **Step 4: Run the tests. Expected: PASS.**
- [ ] **Step 5: Manual check. Open one real file of each format (`.mp3`, `.flac`, `.m4a`, `.ogg`, `.wav`) from the
  user's library with a throwaway console snippet or a temporary test, and record which fail. Report failures to the
  user.**

### Task 8: `PlaybackController` and `WaveformControl`

**Files:**
- Create: `src/LrcEditor/PlaybackController.cs`, `src/LrcEditor/WaveformControl.cs`

**Interfaces:**
- Consumes: `AudioReader`, `PeakData`, `PeakCalculator`, `WaveformGeometry`.
- Produces: `sealed class PlaybackController : IDisposable` with `void Open(string path)`, `void Play()`,
  `void Pause()`, `void Stop()`, `void Seek(long ms)`, `long PositionMs`, `long DurationMs`,
  `bool IsPlaying`, `bool IsLoaded`, `event Action PlaybackEnded`. It uses `WaveOutEvent` and its own `AudioReader`.
  `Stop` returns the position to 0.
- Produces: `sealed class WaveformControl : Control` with `PeakData? Peaks`, `long PositionMs`, `long DurationMs`,
  `double? Progress` (non-null shows a "Decoding..." bar instead of the wave), `event Action<long> SeekRequested`.
  A click raises `SeekRequested` only when `Peaks` is not null and `DurationMs > 0`.
  Played part uses a warm color. Unplayed part uses a dim color. A 1 px playhead line marks the position.
  The control is double-buffered and redraws on resize.

- [ ] **Step 1: Implement `PlaybackController`. `Open` throws `AudioOpenException` on failure and leaves the
  previous song loaded. `PositionMs` reads `reader.CurrentTime` and subtracts the output buffer latency, or uses the
  reader position directly (the builder picks one and notes it).**
- [ ] **Step 2: Implement `WaveformControl`. Draw one vertical line per pixel column from `Min` to `Max` around the
  vertical center. Peak arrays have one entry for each pixel column. The form re-requests peaks on resize
  (see Task 9).**
- [ ] **Step 3: Run `dotnet build`. Expected: succeeds with no warnings about nullable misuse.**

### Task 9: `MainForm` (layout, transport, table, add and delete)

**Files:**
- Create: `src/LrcEditor/MainForm.cs` (add `MainForm.Designer.cs` if the builder uses the designer)
- Modify: `src/LrcEditor/Program.cs`

**Interfaces:**
- Consumes: `PlaybackController`, `WaveformControl`, `LyricDocument`, `TimeFormat`, `PeakCalculator`, `AudioReader`.
- Produces: `MainForm` with a `LyricDocument Document` field, a `string? SongPath` field, a `string? ProjectPath`
  field and a `bool Dirty` field. Task 10 adds the menu handlers to this class.

- [ ] **Step 1: Build the layout in this order: `MenuStrip` (File menu, items empty for now), a panel with the Add and
  Delete buttons, a `DataGridView` for the table (columns `Time` and `Lyric text`, `Fill` dock), the
  `WaveformControl`, and the transport row. Transport row: `|<`, `<<5s`, Play/Pause, Stop, `5s>>`, `>|`, a time label
  `mm:ss.xxx / mm:ss.xxx`, a volume `TrackBar`.**
- [ ] **Step 2: Wire the table to `Document`. Rebuild the grid on `Document.Changed`. Keep selection by index.**
- [ ] **Step 3: Add button calls `Document.Add(PositionMs, "")`, selects the new row, and puts its text cell into
  edit mode. Delete button calls `RemoveAt` for each selected row, highest index first.**
- [ ] **Step 4: Time cell edit calls `TimeFormat.TryParse`. On failure, restore the old text and show nothing.
  On success, call `SetTime` and select the new index.**
- [ ] **Step 5: A 30 ms `System.Windows.Forms.Timer` updates the waveform position, the time label and the highlighted
  row (`Document.CurrentIndex`). The highlighted row uses a `>` marker in a row header or a back color.**
- [ ] **Step 6: Transport. Skip buttons seek by plus or minus 5000 ms (clamped). `|<` seeks to 0. `>|` seeks to the
  duration. Space toggles Play and Pause when the grid is not in edit mode. Waveform click calls `Seek`.**
- [ ] **Step 7: Peak loading. After a song opens, run `PeakCalculator.Compute` on a background `Task` with its own
  `AudioReader`. Bucket count equals the waveform pixel width. Set `Progress` while it runs. On resize, run it again
  with the new width and cancel the older run. Marshal results to the UI thread.**
- [ ] **Step 8: Verify by hand with a real song file (opened temporarily through a debug-only code path or after
  Task 10). Check each item.**
  - The song plays, pauses, stops and seeks. The waveform fills, and the playhead moves.
  - Add inserts a row at the playhead. Delete removes it.
  - A bad time in a cell reverts the cell.
  - A click on the waveform during decoding does nothing.

### Task 10: File menu, project, import and export

**Files:**
- Modify: `src/LrcEditor/MainForm.cs`

**Interfaces:**
- Consumes: `ProjectFile`, `LrcFormat`, `LyricDocument.IndicesAfter`, `PlaybackController.Open`.

- [ ] **Step 1: Add File menu items in this order: Open Song..., Open Project..., Save (Ctrl+S), Save As...,
  separator, Import .lrc..., Export .lrc..., separator, Exit.**
- [ ] **Step 2: Open Song. Show a file dialog with a filter for the five formats. On `AudioOpenException`, show the
  message and keep the old state. Setting a new song keeps the lyrics.**
- [ ] **Step 3: Save and Save As. Save asks for a path when `ProjectPath` is null. The filter is `*.lyricproj`.
  Save requires a loaded song. Without one, show a message. Clear `Dirty` after a save.**
- [ ] **Step 4: Open Project. Load the project. If `SongPath` is null, show a dialog to locate the song, and show the
  stored path in the message. If the user cancels, abort the open.**
- [ ] **Step 5: Export. Default folder is the song folder. Default file name is the song file name with `.lrc`.
  Write with `LrcFormat.WriteFile`.**
- [ ] **Step 6: Import. Require a loaded song, else show a message. Read the file with `LrcFormat.ReadFile`.
  If the table has rows, ask Replace or Append (a three-button dialog with Cancel). Compute
  `IndicesAfter(DurationMs)` on the incoming document. If the list is not empty, show a dialog that lists those
  lines (time and text) and asks Keep or Drop for the whole list. Tags from the file replace the current tags on
  Replace and merge on Append.**
- [ ] **Step 7: Unsaved changes. Set `Dirty` on any change to `Document`. On close, Open Project and Exit, ask
  Save, Discard or Cancel when `Dirty` is true.**
- [ ] **Step 8: Verify by hand.**
  - Round trip: edit lines, Save, close, Open Project, and the lines return.
  - Export: the file lands next to the song with the right name. A text editor shows `[mm:ss.xx]` lines.
  - Import: a file with one timestamp past the song length shows the warning list. Both Keep and Drop work.
  - Move the song, then Open Project. The locate dialog appears.
  - Plexamp reads an exported `.lrc` placed next to a real library file.

### Task 11: Final verification

- [ ] **Step 1: Run `dotnet build LrcEditor.sln -warnaserror`. Expected: succeeds.**
- [ ] **Step 2: Run `dotnet test LrcEditor.sln`. Expected: all tests pass.**
- [ ] **Step 3: Walk the Review Focus list by hand against the running app. Record each result.**
- [ ] **Step 4: Report to the user: which formats opened, which failed, and any open issue.**
