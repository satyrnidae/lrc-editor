# Beat Detection and Quantize Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Detect a fixed-tempo beat grid for the open song and snap lyric timestamps and the playhead to it.

**Architecture:** Core gets a pure `BeatGrid` model, a `BeatDetector` that reads an `ISampleProvider`, a `Quantizer`
that moves document lines onto the grid, and optional grid settings in the project file. The app draws ticks in
`WaveformControl` and adds the controls, the context menu and the step buttons in `MainForm`.

**Tech Stack:** C#, WinForms, NAudio (`NAudio.Dsp.FastFourierTransform`), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-25-beat-quantize-design.md`

## Global Constraints

- Target `net11.0-windows`. No new NuGet packages.
- Grid divisions are beats as `double`: 1, 0.5, 0.25. A sixteenth note is 0.25.
- Grid point for division `d`: `OffsetMs + k * (60000 / Bpm) * d`, `k` any integer.
- Detection tempo range 60 to 200 BPM. The grid has one fixed tempo. Bar ticks assume 4/4.
- Snap mode is off by default. Default grid is 1/2 beat.
- `.lyricproj` stays version 1. `beatGrid` is optional.
- Comment lines stay within 120 characters. A file description comment goes before the `using` lines.
- The folder is not a git repository. The plan has no commit steps.
- Build and test with `--artifacts-path C:\Users\maskr\AppData\Local\Temp\claude\s\991002748572\scratchpad\artifacts`,
  because a running copy of the app locks `src/LrcEditor/bin`.
- Test command (abbreviated below as TEST):
  `dotnet test C:\Users\maskr\sandbox\lrc-editor\LrcEditor.slnx --artifacts-path <path above>`

## Review Focus

- A snap moves a line before 0 or after the song end. Expected: the time clamps to 0 or to the duration.
- Quantize moves two lines onto the same grid point. Expected: both lines stay, in their old order.
- A typed BPM of 0 or a blank BPM field. Expected: the field refuses it. No exception.
- A step button with no grid, or a step at the last grid point before the end. Expected: no move, no exception.
- Detection on a 2 s song or on silence. Expected: no grid. Snap controls do nothing. No exception.

---

### Task 1: BeatGrid model

**Files:**
- Create: `src/LrcEditor.Core/BeatGrid.cs`
- Test: `tests/LrcEditor.Core.Tests/BeatGridTests.cs`

**Interfaces:**
- Produces: `public sealed record BeatGrid(double Bpm, double OffsetMs)` with
  - `double BeatMs` (= 60000 / Bpm)
  - `long Nearest(long ms, double division)`
  - `long Next(long ms, double division)`: the first grid point more than 0.5 ms after `ms`, rounded to ms.
  - `long Previous(long ms, double division)`: the last grid point more than 0.5 ms before `ms`, rounded to ms.
  - `IEnumerable<(long Ms, bool IsBar)> Beats(long durationMs)`: every beat in `[0, durationMs]`. A beat is a bar
    start when its index from the offset is a multiple of 4 (negative indices included).
  - The constructor throws `ArgumentOutOfRangeException` if `Bpm` is not finite or not above 0.

- [ ] **Step 1: Write the failing tests** (grid 120 BPM, offset 250 → beat 500 ms)

```csharp
[Fact] public void Nearest_Beat() => Assert.Equal(750, new BeatGrid(120, 250).Nearest(700, 1));
[Fact] public void Nearest_HalfBeat() => Assert.Equal(1000, new BeatGrid(120, 250).Nearest(980, 0.5));
[Fact] public void Nearest_BeforeOffset_UsesNegativeK() => Assert.Equal(0, new BeatGrid(120, 250).Nearest(10, 0.5));
[Fact] public void Next_FromGridPoint_MovesOneStep() => Assert.Equal(875, new BeatGrid(120, 250).Next(750, 0.25));
[Fact] public void Previous_FromGridPoint_MovesOneStep() => Assert.Equal(625, new BeatGrid(120, 250).Previous(750, 0.25));
[Fact] public void Next_FractionalStep_DoesNotStick()
{   // 140 BPM sixteenth = 107.142... ms; ten steps must reach 1071 ms.
    var g = new BeatGrid(140, 0); long t = 0;
    for (var i = 0; i < 10; i++) t = g.Next(t, 0.25);
    Assert.Equal(1071, t);
}
[Fact] public void Beats_MarksBarsFromOffset()
{
    var beats = new BeatGrid(120, 250).Beats(2300).ToList();
    Assert.Equal([250, 750, 1250, 1750, 2250], beats.Select(b => b.Ms));
    Assert.Equal([true, false, false, false, true], beats.Select(b => b.IsBar));
}
[Theory, InlineData(0), InlineData(-1), InlineData(double.NaN)]
public void Ctor_RejectsBadBpm(double bpm) => Assert.Throws<ArgumentOutOfRangeException>(() => new BeatGrid(bpm, 0));
```

- [ ] **Step 2: Run TEST.** Expected: build fails, `BeatGrid` not found.
- [ ] **Step 3: Implement `BeatGrid`.** Work in `double` and round only the result (`Math.Round`, away from zero).
- [ ] **Step 4: Run TEST.** Expected: all pass.

### Task 2: Quantizer

**Files:**
- Create: `src/LrcEditor.Core/Quantizer.cs`
- Test: `tests/LrcEditor.Core.Tests/QuantizerTests.cs`

**Interfaces:**
- Consumes: `BeatGrid.Nearest`, `LyricDocument.SetTime(int, long) -> int`.
- Produces: `public static long Quantizer.Snap(long ms, BeatGrid grid, double division, long durationMs)` (nearest
  point, clamped to `[0, durationMs]`) and
  `public static IReadOnlyList<int> Quantizer.Apply(LyricDocument doc, IEnumerable<int> rows, BeatGrid grid,
  double division, long durationMs)` that returns the new indices of the moved lines, ascending.

- [ ] **Step 1: Write the failing tests**

```csharp
// doc lines: 0:"a"@480, 1:"b"@1010, 2:"c"@1600; grid 120 BPM offset 0, division 1
[Fact] public void Apply_SnapsOnlyGivenRows()   // rows {0, 2} → a@500, b@1010, c@1500
[Fact] public void Apply_KeepsOrderOnCollision() // a@480, b@520 both snap to 500 → order a, b
[Fact] public void Apply_ReturnsNewIndices()     // returns [0, 2] for rows {2, 0}
[Fact] public void Snap_ClampsToDuration() => Assert.Equal(1900, Quantizer.Snap(1890, new BeatGrid(120, 0), 1, 1900));
[Fact] public void Snap_ClampsToZero() => Assert.Equal(0, Quantizer.Snap(5, new BeatGrid(120, 400), 1, 1900));
[Fact] public void Apply_IgnoresOutOfRangeRows() // rows {-1, 9} → no change, returns empty
```

- [ ] **Step 2: Run TEST.** Expected: build fails, `Quantizer` not found.
- [ ] **Step 3: Implement.** To keep collision order, process the rows in ascending order of their original index,
  and track index shifts through the return value of `SetTime`. An equal time inserts after existing lines, so
  ascending order keeps the old order.
- [ ] **Step 4: Run TEST.** Expected: all pass.

### Task 3: BeatDetector

**Files:**
- Create: `src/LrcEditor.Core/BeatDetector.cs`
- Test: `tests/LrcEditor.Core.Tests/BeatDetectorTests.cs`

**Interfaces:**
- Produces: `public static BeatGrid? BeatDetector.Detect(ISampleProvider source, long totalFrames,
  CancellationToken ct)`. Returns null for less than 5 s of audio or a near-silent onset envelope.

Algorithm (the tests do not fix it, so the plan does):

1. Mix to mono. Frame size 1024, hop 441 samples at 44.1 kHz (scale the hop to keep 10 ms at other rates).
   Hann window, `FastFourierTransform.FFT(true, 10, buffer)`.
2. Onset envelope: per frame, sum of `max(0, log(1 + |X_t|) - log(1 + |X_t-1|))` over the bins. Subtract a moving
   average (about 0.5 s window) and clamp negatives to 0.
3. If the envelope mean is below a small threshold (for example 1e-4), return null.
4. Tempo: autocorrelation of the envelope at the lags for 60 to 200 BPM. Score = autocorrelation multiplied by a
   log-Gaussian weight centered at 120 BPM (sigma about 1 octave). Refine the best lag with parabolic
   interpolation. Round BPM to 0.1.
5. Phase: for 100 candidate offsets in one beat, sum the envelope at `offset + k * beat` over the song. Take the best
   offset. `OffsetMs` is that offset plus the hop center correction (half a frame).

- [ ] **Step 1: Write the failing tests.** Build signals with a helper `Clicks(bpm, offsetMs, seconds, rate)`: 44.1 kHz
  mono, a 10 ms 1 kHz burst at each beat, silence between. Use the `ArraySampleProvider` helper from
  `PeakCalculatorTests.cs` (move it to its own file `TestAudio.cs` if it is private).

```csharp
[Theory, InlineData(120, 250), InlineData(95, 100), InlineData(170, 40)]
public void Detect_ClickTrack_FindsTempoAndPhase(double bpm, double offset)
{
    var g = BeatDetector.Detect(Clicks(bpm, offset, 30), 30 * 44100, default)!;
    Assert.InRange(g.Bpm, bpm - 0.5, bpm + 0.5);
    var beat = 60000 / bpm; var err = Math.Abs(((g.OffsetMs - offset) % beat + beat) % beat);
    Assert.True(Math.Min(err, beat - err) < 15, $"phase error {err}");
}
[Fact] public void Detect_Silence_ReturnsNull()
[Fact] public void Detect_ShortSong_ReturnsNull()      // 3 s click track
[Fact] public void Detect_Cancelled_Throws()           // pre-cancelled token → OperationCanceledException
```

- [ ] **Step 2: Run TEST.** Expected: build fails, `BeatDetector` not found.
- [ ] **Step 3: Implement `BeatDetector.Detect`.**
- [ ] **Step 4: Run TEST.** Expected: all pass. If 170 BPM halves to 85, adjust the weight sigma, not the test.
- [ ] **Step 5: Run the detector on the format probe files from the earlier session, if they still exist in the
  scratchpad.** Expected: a non-null grid for each file. Record the BPM values in the ledger.

### Task 4: Grid settings in the project file

**Files:**
- Modify: `src/LrcEditor.Core/ProjectFile.cs`
- Test: `tests/LrcEditor.Core.Tests/ProjectFileTests.cs`

**Interfaces:**
- Produces: `public sealed record GridSettings(double Bpm, double OffsetMs, double Division, bool Snap)`.
  `ProjectFile.Save(string projectPath, string songPath, LyricDocument doc, GridSettings? grid = null)`.
  `LoadedProject` gets a fourth member `GridSettings? Grid`.
- JSON shape: `"beatGrid": { "bpm": 120.0, "offsetMs": 250.0, "division": 0.5, "snap": false }`, left out when null.

- [ ] **Step 1: Write the failing tests:** `Save_Load_RoundTripsGrid` (all four values equal),
  `Load_WithoutGrid_GridIsNull` (existing plain-JSON fixture), `Load_GridWithBadBpm_GridIsNull` (`"bpm": 0`).
- [ ] **Step 2: Run TEST.** Expected: build fails on `GridSettings`.
- [ ] **Step 3: Implement.** A stored grid with a BPM that is not finite or not above 0, or a division that is not
  1, 0.5 or 0.25, loads as null.
- [ ] **Step 4: Run TEST.** Expected: all pass.

### Task 5: Beat ticks in the waveform pane

**Files:**
- Modify: `src/LrcEditor/WaveformControl.cs`

**Interfaces:**
- Consumes: `BeatGrid.Beats(long)`.
- Produces: property `BeatGrid? Grid` with the same designer attributes as the other properties. Setting it
  invalidates the control.

- [ ] **Step 1: Draw ticks before the waveform lines.** Beat tick: full height, color (70, 64, 54). Bar tick: full
  height, color (120, 108, 86). Skip beats whose x equals the previous tick x.
- [ ] **Step 2: Build** with `dotnet build ... -warnaserror --artifacts-path <path>`. Expected: 0 errors, 0 warnings.

### Task 6: Main form controls

**Files:**
- Modify: `src/LrcEditor/MainForm.cs`, `docs/design.md`

**Interfaces:**
- Consumes: everything above.

- [ ] **Step 1: Detection task.** In `OpenSong`, start `BeatDetector.Detect` in its own background task with its own
  `CancellationTokenSource`, cancelled on the next song and in `Dispose`. On success, set `_grid` (field name
  `_beatGrid`, because `_grid` is the table) only if no project grid was loaded for this song. Update the BPM field
  and `_waveform.Grid`.
- [ ] **Step 2: Edit row.** After Delete, add: `Quantize` button, `Snap` check box (unchecked), Grid `ComboBox`
  (DropDownList, items "1 beat", "1/2 beat", "1/4 beat", selected "1/2 beat"), label "BPM", `NumericUpDown`
  (30 to 300, 1 decimal, increment 0.1, disabled while there is no grid), `Beat 1 here` button. A BPM change makes a
  new `BeatGrid` with the old offset. `Beat 1 here` sets the offset to the playhead. Each change marks the project
  dirty and updates `_waveform.Grid`.
- [ ] **Step 3: Snap on Add.** In `AddLine`, if Snap is checked and a grid exists, pass
  `Quantizer.Snap(position, grid, division, duration)` to `_document.Add`.
- [ ] **Step 4: Quantize button.** Selected rows (same row set as `DeleteLines`; move that set into a
  `SelectedRows()` helper). With no row selected, a TaskDialog asks "Snap all lines to the grid?" with Snap all and
  Cancel. Call `Quantizer.Apply`, then select the first returned index.
- [ ] **Step 5: Context menu.** A `ContextMenuStrip` on the table with one item "Snap to grid". On
  `CellMouseDown` with the right button on a row that is not selected, make that row the only selection. The item is
  disabled while there is no grid. It calls the same code as Quantize, without the dialog.
- [ ] **Step 6: Step buttons.** Insert `< 1/16` (width 50) before `<< 5s` and `1/16 >` (width 50) after `5s >>`.
  Each seeks to `grid.Previous(pos, 0.25)` or `grid.Next(pos, 0.25)`, clamped to `[0, duration]`. No grid: no action.
  Commit any open cell edit first.
- [ ] **Step 7: Project save and load.** `Save` passes `GridSettings` built from the controls (null if no grid).
  `OpenProjectDialog` applies `loaded.Grid` after `OpenSong`: grid, division and Snap check box. A loaded grid blocks
  the detection result for that song.
- [ ] **Step 8: Update `docs/design.md`** with a short Beat grid section that points to the spec.
- [ ] **Step 9: Build with `-warnaserror`, then run TEST.** Expected: 0 warnings, all tests pass.
- [ ] **Step 10: Hand check with the test tone and one real song:** ticks appear, BPM shows, step buttons move by a
  quarter beat, Snap on Add, Quantize with and without a selection, right-click "Snap to grid", save and reopen keeps
  the grid.
