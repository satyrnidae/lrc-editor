# LRC Editor Design

## Intent

A Windows desktop tool that adds timestamps to song lyrics. The user plays a song, presses Add at the right moment,
and types the lyric text. The tool exports a standard `.lrc` file for use with Plexamp.

## Goals

- Play common Plexamp library formats: `.mp3`, `.flac`, `.m4a`, `.ogg`, `.wav`.
- Show a zoomable waveform with a played/unplayed split and a playhead. Click seeks.
- Edit lines in a table with a time column and a text column.
- Save and load a `.lyricproj` file. The file embeds the lyrics.
- Import and export `.lrc` with line-level timing.

## Non-goals

- Word-level (enhanced LRC) timing.
- Audio editing.
- Lyric search or download.

## Anti-goals

- The tool must not change the song file.
- Import must not silently drop or move lines that do not fit the song.

## Constraints

- C# WinForms. Target `net11.0-windows` (SDK 11.0 is installed; the 11.0 SDK is a preview). Use `net8.0-windows`
  instead if the user installs an 8.0 SDK.
- NuGet packages: `NAudio` (Media Foundation playback and decode) and `NAudio.Vorbis` (`.ogg`).
- The project lives in `C:\Users\maskr\sandbox\lrc-editor`.

## Approaches

| Approach | Trade-off |
|----------|-----------|
| A. NAudio with Media Foundation | One decoder for playback and waveform. Small build. Opus and some ALAC files fail. |
| B. LibVLCSharp playback, NAudio waveform | Plays more formats. Two decoders can disagree. About 100 MB larger. |
| C. FFmpeg decode to PCM, NAudio output | All formats and one decoder. Needs an FFmpeg binary and more memory. |

The user picked A. If a format fails, move the decoder behind an interface and switch to C.

## Window layout (decided by the user)

```
File (standard menu bar under the title bar)
  Open Song..., Open Project..., Save (Ctrl+S), Save As..., Import .lrc..., Export .lrc..., Exit
[Add line at playhead]  [Delete line]  [Quantize]  [Unsynced Lyrics...]  Snap  Grid  BPM  [Beat 1 here]
+--------------------------------------------------------------+
| Time        | Lyric text                                     |
+--------------------------------------------------------------+
 waveform pane with playhead
 |<  <Bar  <1/16  <1/4  Play/Pause  Stop  1/4>  1/16>  Bar>  >|   00:42.310 / 03:21.000   Vol
 status bar: alignment progress and results
```

## Behavior

- **Menus:** the window uses the standard Windows title bar and a standard `MenuStrip` with one File menu.
  File actions (Open, Save, Import, Export) live only in that menu. They have no toolbar buttons.

- **Open:** choose a song file. The app decodes the peaks on a background thread. The pane shows progress first.
- **Playback:** a timer updates the playhead and time readout about every 30 ms. Space toggles play and pause.
- **Waveform:** the song is decoded once into 200 min/max peak pairs per second. Each pixel column takes the min and
  max of the pairs in its time range. Click seeks. See `docs/superpowers/specs/2026-12-25-waveform-zoom-design.md`.
  - The wheel zooms around the pointer, from the whole song down to 2 s. Shift+wheel or a sideways wheel scrolls.
  - A scroll bar under the waveform shows while zoomed. A double-click fits the whole song.
  - When the playhead moves out of a zoomed view, the view pages so that the playhead is 10 % from the left edge.
    If the user scrolled the view away from the playhead, the view stays where it is.
- **Add:** insert a row at the playhead time, in time order. Put the cursor in the text cell of the new row.
- **Delete:** remove the selected rows.
- **Edit:** the time cell accepts `mm:ss.xx`. A time edit re-sorts the table. The text cell is plain text.
- **Current line:** the table highlights the last row whose time is not after the playhead.
- **Save:** write the `.lyricproj`. Ask for a path on the first save.
- **Export:** write `.lrc`. Default name is the song file name with `.lrc`. Default folder is the song folder.
  - ID tags come first. The song's metadata gives `ti`, `ar`, `al`, `au` (composer) and `length` (`mm:ss`). A song tag
    replaces a project tag with the same key. Other project tags (`by`, `offset`, ...) follow.
  - Lines with the same trimmed text become one line with all their timestamps, for example
    `[00:21.10][00:45.10]chorus`. Merged lines are ordered by their first timestamp.
- **Import:** read `.lrc`. See the rules below.
- **Unsynced lyrics:** see `docs/superpowers/specs/2026-12-25-lyric-align-design.md`.
  - A song opened without a project, with an empty table, fills the table from its unsynced lyrics tag. Whisper
    aligns the known lyrics with the extracted vocals and guesses each line's time. Whisper never supplies text.
  - The "Unsynced Lyrics..." button opens a text box. "Replace and align" replaces the lines and guesses times.
    "Keep times" changes only the text when the line count matches.
  - The first guess asks before it downloads the speech model (190 MB). A status bar shows progress and results.
- **Beat grid:** see `docs/superpowers/specs/2026-12-25-beat-quantize-design.md`.
  - A background task detects one fixed tempo and the beat phase when a song opens. The waveform shows beat and bar
    ticks. A project with a stored grid uses the stored grid.
  - The edit row holds Quantize, the Snap check box (Add snaps when checked), the Grid list (1, 1/2, 1/4 beat),
    the BPM field and "Beat 1 here".
  - A right-click on a row opens a menu with "Snap to grid".
  - The transport buttons `< 1/16` and `1/16 >` move the playhead to the previous or next sixteenth-note grid point.
    The buttons `< 1/4` and `1/4 >` replace the 5 s skip buttons. They move to the previous or next beat.
    The buttons `< Bar` and `Bar >` move to the previous or next bar start (4 beats from "Beat 1").
    A step that would go before 0 or after the song end does nothing.
    A back step less than 1 s after the previous step continues from that step's target, so repeated back presses
    during playback keep going back.

## Data formats

`.lyricproj` is gzip-compressed JSON. Load also accepts an uncompressed JSON file (no `1F 8B` signature).
An optional `beatGrid` object stores `bpm`, `offsetMs`, `division` and `snap`. A bad value drops the whole object.

```json
{
  "version": 1,
  "song": { "relativePath": "..\\music\\a.flac", "absolutePath": "D:\\music\\a.flac" },
  "tags": { "ti": "Title", "ar": "Artist" },
  "lines": [ { "timeMs": 12400, "text": "first line" } ]
}
```

- The app resolves the song by relative path first, then by absolute path. If both fail, it asks the user to locate
  the file.
- `.lrc` time format is `[mm:ss.xx]` with centiseconds. The app rounds milliseconds to the nearest centisecond on
  export. Minutes may exceed 99.

## Import rules

- A line with several timestamps becomes one row per timestamp.
- Header tags (`[ar:]`, `[ti:]`, `[al:]`, `[by:]`, `[offset:]`) go into `tags` and return on export. The app does not
  apply `[offset:]` to times.
- Import requires a loaded song. If a time is past the song length, show a list of those rows.
  The user chooses Keep or Drop for the whole list. Keep leaves the rows unchanged.
- If the table already has rows, ask the user to Replace or Append.

## Calls made by the designer (not decided by the user)

- JSON for `.lyricproj`, with both path forms.
- Import requires a loaded song.
- Import ignores `[offset:]` and preserves it.
- Prompt on close if there are unsaved changes.
- Skip buttons jump 5 seconds.
- No peak cache on disk. Peaks are decoded again on each open.

## Left to the builder

- Control and project names, folder layout, and the exact timer implementation.
- Color values for the waveform. Use the picture as a guide: a warm played color and a dim unplayed color.
- Error message text.
