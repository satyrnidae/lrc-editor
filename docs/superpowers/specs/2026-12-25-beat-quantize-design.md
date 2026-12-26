# Beat Detection and Quantize Design

## Intent

Lines added with Add during playback land late because of reaction delay. A beat grid lets the user move lyric
timestamps onto the beat, and lets the user step the playhead in sixteenth-note steps for exact placement.

## Goals

- Detect the tempo and the beat phase of the open song.
- Show the beat grid on the waveform pane.
- Snap timestamps to the grid in three ways (decided by the user):
  - An optional Snap mode. When it is on, Add snaps the new line to the grid.
  - A Quantize button.
  - A right-click context menu on a lyric line with a "Snap to grid" item.
- Transport buttons that move the playhead back or forward one sixteenth note (decided by the user).

## Non-goals

- Tempo changes inside a song. The grid has one fixed tempo.
- Time signatures other than 4/4 for the bar ticks.
- Undo.
- Any change to `.lrc` import or export.

## Anti-goals

- Snap must never apply when the user did not ask for it. Snap mode is off by default.
- A wrong detection must not lock the user in. The tempo and the beat phase can be corrected by hand.

## Approaches

- **A. Fixed-tempo grid from an onset envelope (chosen).** Compute a spectral-flux onset envelope, estimate one tempo
  by autocorrelation, then fit the phase. Simple, testable, correct for studio tracks. Drifts on live recordings.
- **B. Beat tracker with a changing tempo (dynamic programming over onsets).** Follows tempo drift. More code, harder
  to correct by hand, and the user did not ask for tempo changes.
- **C. External library or tool (aubio, a Python process).** Adds a native dependency or a second runtime. Rejected.

## Design

### Beat grid model

- `BeatGrid(double Bpm, double OffsetMs)`. `OffsetMs` is the time of one bar start (beat 1).
- Grid points for a division `d` (beats per step: 1, 1/2, 1/4) are `OffsetMs + k * (60000 / Bpm) * d` for any
  integer `k`, negative values included.
- Operations: nearest grid point, next grid point after a time, previous grid point before a time.
- A snapped time is clamped to 0 and to the song duration.

### Detection

- Runs once per song in a background task, separate from the peak task. The waveform resize does not repeat it.
- Mono mixdown, spectral flux with an FFT (NAudio `FastFourierTransform`), hop about 10 ms.
- Tempo search range 60 to 200 BPM. A weight that prefers values near 120 BPM reduces doubled and halved results.
- Phase: the offset that gives the largest sum of the onset envelope at the beat positions.
- A song that is too short or silent gives no grid. Snap, Quantize, "Snap to grid" and the sixteenth-note steps
  then do nothing.

### Window changes

- Edit row (left to right): Add line at playhead, Delete line, Quantize, Snap check box, Grid list (1 beat,
  1/2 beat, 1/4 beat; default 1/2 beat), BPM field, "Beat 1 here" button.
- Quantize snaps the selected rows. With no selection, it asks for confirmation and then snaps all rows.
- The lyric table gets a context menu. A right-click on a row selects that row if it is not already selected. The menu
  item "Snap to grid" snaps the selected rows.
- The BPM field shows the detected tempo with one decimal. An edit replaces the tempo and keeps the offset.
- "Beat 1 here" sets the offset to the playhead time.
- Transport row: "< Bar", "< 1/16", "< 1/4", Play, Stop, "1/4 >", "1/16 >", "Bar >". The Bar buttons (decided by the
  user) move to the previous or next bar start. The 1/16 buttons move the playhead to the
  previous or next sixteenth-note grid point (a quarter of a beat). The 1/4 buttons replace the 5 s skip buttons
  (decided by the user) and move to the previous or next quarter-note point (one beat). A move to a grid point, not a
  plain move of a fixed time, keeps the playhead on the grid.
- Waveform pane: a thin tick at each beat and a brighter tick at each bar start, drawn under the waveform.

### Project file

- `.lyricproj` gets an optional `beatGrid` object: `bpm`, `offsetMs`, `division`, `snap`. The version stays 1.
  A file without the object still loads.
- A project with a stored grid uses the stored grid. Detection does not replace it.

## Calls made by the designer

- "Optional snap" means a Snap check box that controls Add. Quantize and the context menu always snap.
- A "16th beat" step means a sixteenth note, a quarter of a beat.
- The step buttons move to grid points.
- Default grid is 1/2 beat.
- The BPM field and the "Beat 1 here" button correct a wrong detection.

## Left to the builder

- FFT size, window function, and the exact tempo weight curve.
- Tick colors in the waveform pane.
