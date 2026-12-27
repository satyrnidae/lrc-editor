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

| Approach                                 | Trade-off                                                                          |
|------------------------------------------|------------------------------------------------------------------------------------|
| A. NAudio with Media Foundation          | One decoder for playback and waveform. Small build. Opus and some ALAC files fail. |
| B. LibVLCSharp playback, NAudio waveform | Plays more formats. Two decoders can disagree. About 100 MB larger.                |
| C. FFmpeg decode to PCM, NAudio output   | All formats and one decoder. Needs an FFmpeg binary and more memory.               |

The user picked A. If a format fails, move the decoder behind an interface and switch to C.

## Window layout (decided by the user)

```
File  Edit  Tools (standard menu bar under the title bar)
  File: Open song..., Open project..., Open recent >, Close song (Ctrl+W), ---, Save (Ctrl+S), Save as..., Embed song,
        Embed vocals, ---, Import .lrc..., Export .lrc... (Ctrl+E), Export as unsynced lyrics... (Ctrl+Shift+E), ---,
        Exit
  Edit: Undo (Ctrl+Z), Redo (Ctrl+Y), ---, Add line at playhead (Enter), Delete line (Del),
        Select all (Ctrl+A), Deselect (Esc), Duplicate selection (Ctrl+D), Copy selection (Ctrl+C),
        Paste at playhead (Ctrl+V), ---, Quantize, Unsynced lyrics..., ---,
        Reset lyrics from file, Clear lyrics, Whisper > (Generate lyrics, Generate timings), Reset line timing
  Playback: Play/Pause (Space), Stop, ---, Go to start (Home), Go to end (End), ---, < 1/64 (Alt+Shift+Left),
        < 1/32 (Ctrl+Shift+Left), < 1/16 (Shift+Left), < 1/8 (Left), < 1/4 (Ctrl+Left), < Bar (Alt+Left), ---,
        Bar > (Alt+Right), 1/4 > (Ctrl+Right), 1/8 > (Right), 1/16 > (Shift+Right), 1/32 > (Ctrl+Shift+Right),
        1/64 > (Alt+Shift+Right)
  Tools: Whisper > (Download model, Check for updates)
[Add line at playhead]  [Delete line] | Toggle snapping  Grid | BPM  Tap  Detect | Time [4]/[4]  [Beat 1 here]
| Metronome
+--------------------------------------------------------------+
| Time        | Lyric text                                     |
+--------------------------------------------------------------+
 waveform pane with playhead
 Vocals  |<  <Bar  <1/16  <1/8  <1/4  Play/Pause  Stop  1/4>  1/8>  1/16>  Bar>  >|   00:42.310 / 03:21.000
   Vol  Speed 1x
 status bar: alignment progress and results
```

## Behavior

- **Menus:** the window uses the standard Windows title bar and a standard `MenuStrip` with File, Edit and Tools
  menus. File actions (Open, Save, Import, Export) live only in the File menu. They have no toolbar buttons.
  - Edit > Quantize and Edit > Unsynced lyrics... replace the toolbar buttons of the same names. Quantize needs a
    beat grid. Unsynced lyrics needs an open song.
  - Edit > Reset lyrics from file replaces the lines with the song's lyrics tag, after a confirmation if the table
    has lines. Timed tag text keeps its times. Plain text gets 0:00.00. A song without a lyrics tag gives a status
    message.
  - Edit > Clear lyrics deletes every line after a confirmation. Tags stay. A running time guess or lyric
    generation stops.

- **Open:** choose a song file. The app decodes the peaks on a background thread. The pane shows progress first.
- **Playback:** a timer updates the playhead and time readout about every 30 ms. Space toggles play and pause.
  - Media Foundation seeks in compressed files are not exact. A measured FLAC seek back landed 2.4 s after its
    target. The waveform read keeps a 16-bit copy of the song in memory (about 10 MB per stereo minute at
    44.1 kHz). When that read ends, playback moves to the copy at the same position, and every later seek lands on
    the exact frame. Until then, playback reads the decoder.
- **Vocal preview:** the Vocals toggle at the left end of the transport plays the extracted vocals (16 kHz mono) in
  place of the song, at the same position and play state. Each song load starts the extraction in the background,
  with no status text. If the user turns on Vocals before the extraction ends, a modal window shows its progress.
  The window closes by itself when the extraction ends, and the vocals then play. Cancel closes the window and turns
  the toggle off, but the extraction goes on. If the extraction failed, Vocals starts it again, and a second failure
  shows the error in the status bar. The vocals stay in memory (about 2 MB per minute) until another song opens.
  While the vocals play, the waveform pane shows the waveform of the vocals, with the same detail as the song waveform.
  Off goes back to the song.
- **Playback warning:** while a song plays, Open song, Open project, Close song and closing the window ask "Stop
  playback?" first. Open song and Open project ask before the file picker. The warning comes before the save prompt.
  "Stop playback" pauses playback at once. If the user then cancels the file picker or the save prompt, the song
  stays paused at the same position.
  A "do not warn again" box turns the question off until the app closes. Windows shutdown does not ask.
- **Close song:** File > Close song (Ctrl+W) closes the song and the project. If there are unsaved changes, the save
  prompt shows first, and Cancel keeps everything open. The window then goes back to its start state, with no lines,
  tags or beat grid. Background work for the song stops. The item is disabled while no song is open.
- **Hotkeys:** Enter adds a line at the playhead. Delete deletes the selected lines. Left and Right move the playhead
  to the previous or next 1/8 grid point. Ctrl+Left and Ctrl+Right move it to the previous or next 1/4 grid point.
  Shift+Left and Shift+Right move it to the previous or next 1/16 grid point. Ctrl+Shift+Left and Ctrl+Shift+Right
  move it to the previous or next 1/32 grid point. Alt+Shift+Left and Alt+Shift+Right move it to the previous or
  next 1/64 grid point. Alt+Left and Alt+Right move it to the previous or next bar line. These keys do nothing
  while a cell is in edit mode or a text, number or list field has focus. Otherwise the arrow keys step the
  playhead and do not move the table selection.
  - Ctrl+C copies the selected lines to the system clipboard as LRC text, one `[mm:ss.fff]text` line per line.
  - Ctrl+V adds the lines on the clipboard. The first line goes to the playhead, and the others keep their time
    offsets. Plain text without timestamps adds one line per text line at the playhead. The new lines become
    selected. Paste needs a loaded song.
  - Ctrl+D runs "Duplicate to playhead".
  - Home moves the playhead to the start of the song, and End moves it to the end.
  - The Playback menu has an item for each transport action and shows its key. The step items need a beat grid.
  - Ctrl+A selects all lines.
  - Delete line, in the Edit menu and on the toolbar, is enabled only while one or more lines are selected.
  - The Edit menu has an item for each of these keys. The menu items always act on the lines.
  - Esc clears the table selection. In a cell edit, Esc cancels the edit instead. A left click on the table
    background (below the last row or right of the columns) also clears the selection.
  - In a text field or a cell edit, Ctrl+A, Ctrl+C, Ctrl+V and Esc keep their usual meaning in that field.
- **Waveform height:** a grip with a row of dots sits between the table and the waveform. Dragging it up makes
  the waveform taller and the table shorter. Dragging it down shrinks the waveform back, but never below its
  starting height. The table keeps at least 80 pixels. The height is not saved.
- **Waveform:** the song is decoded once into 200 min/max peak pairs per second. Each pixel column takes the min and
  max of the pairs in its time range. Click seeks. See `docs/superpowers/specs/2026-12-25-waveform-zoom-design.md`.
  - The wheel zooms around the pointer, from the whole song down to 2 s. Shift+wheel or a sideways wheel scrolls.
  - A scroll bar under the waveform shows while zoomed. A double-click fits the whole song.
  - When the playhead moves out of a zoomed view, the view pages so that the playhead is 10 % from the left edge.
    If the user scrolled the view away from the playhead, the view stays where it is. Every transport control (Play,
    Stop, `|<`, `>|` and the step buttons and keys) pages a zoomed view to the playhead if the playhead is outside it,
    also after the user scrolled away.
  - Play at the song end starts again from 0.
- **Add:** insert a row at the playhead time, in time order. Put the cursor in the text cell of the new row.
- **Delete:** remove the selected rows.
- **Edit:** the time cell accepts `mm:ss.xx`. A time edit re-sorts the table. The text cell is plain text.
  The start of an edit in a time or text cell deselects all other rows.
- **Current line:** the table highlights the last row whose time is not after the playhead.
- **Highlight colors:** the current line takes a light tint of the Windows highlight color (25 % on the window
  color). The played part of the waveform takes a brighter variant (30 % white). Both follow a change of the Windows
  colors. The waveform background and ticks are neutral grays.
- **Undo / Redo:** Edit > Undo (Ctrl+Z) and Edit > Redo (Ctrl+Y) step through the states of the lines and the tags.
  - All changes from one action form one step, for example a quantize, an import or a Whisper result.
  - The history keeps 200 steps. A new change after an undo removes the redo steps.
  - Opening a song or a project and closing the song start a new history. The history is not saved in the project.
  - In a text field or a cell edit, Ctrl+Z and Ctrl+Y act on that field. The menu items always act on the lines.
  - The beat grid, the time signature and the Embed items are settings, not lines, and undo does not change them.
- **Save:** write the `.lyricproj`. Ask for a path on the first save.
- **Open recent:** a flyout under File with the recent projects, a separator, then the recent songs, newest first.
  - Each list keeps 10 entries. An item shows the file name, and its tooltip shows the full path.
  - Opening or saving a project adds it to the project list. Open song adds the song to the song list. A song that
    opens through a project does not.
  - A click asks about playback and unsaved changes, as the Open items do. A file that no longer exists leaves the
    list, and an error says so.
  - The lists live in `recent.json` next to `settings.json` in `%LOCALAPPDATA%\LrcEditor`. A bad file gives empty
    lists.
  - The same opens and saves add the file to the Windows Recent list (`SHAddToRecentDocs`).
- **Embed song / Embed vocals:** two check items under File. While one of them is checked, Save writes a version 2
  project that also holds the song file or the extracted vocals. With both cleared, Save writes version 1.
  - A new song starts with both cleared. A project opens with the items that its file holds checked.
  - If Embed vocals is checked before the extraction ends, Save leaves the vocals out, says so in the status bar,
    and keeps the project marked as changed.
  - If the song file of a version 2 project is missing, the song plays from the embedded copy without the locate
    question. The app writes the copy to `%LOCALAPPDATA%\LrcEditor\embedded`, with a name from a hash of the bytes.
    A save still records the path of the original file.
  - Embedded vocals replace the extraction when the project opens, so the Vocals toggle and Whisper do not wait.
- **Export:** write `.lrc`. Default name is the song file name with `.lrc`. Default folder is the song folder.
  - ID tags come first. The song's metadata gives `ti`, `ar`, `al`, `au` (composer) and `length` (`mm:ss`). A song tag
    replaces a project tag with the same key. Other project tags (`by`, `offset`, ...) follow.
  - Lines with the same trimmed text become one line with all their timestamps, for example
    `[00:21.10][00:45.10]chorus`. Merged lines are ordered by their first timestamp.
- **Import:** read `.lrc`. See the rules below.
- **Unsynced lyrics:** see `docs/superpowers/specs/2026-12-25-lyric-align-design.md`.
  - Open song closes the current project first: its lines, tags and path go away, after the save prompt. The save
    prompt comes before the file picker. If the song does not open, the project stays.
  - A song opened without a project fills the empty table from its unsynced lyrics tag at 0:00.00.
  - Only the user starts a time guess, with Edit > Whisper > Generate timings. Whisper aligns the known lyrics with
    the extracted vocals and guesses each line's time. A time guess never changes the text. If some lines already
    have times, it asks first.
  - Edit > Whisper > Generate lyrics makes lines from the song alone, after a confirmation if the table has lines.
    Whisper hears the extracted vocals with overlapping windows, no prompt and the language from the audio. The mix
    pass is left out, because the slot choice needs known lyrics. Each line starts at its first heard word.
    - These end a line: a pause of 1.5 s or more between word starts, the start of a Whisper segment, a word that
      starts with a capital letter (other than "I" and its short forms), a word that ends with ".", "!" or "?",
      and 10 words.
    - Notes in brackets, parentheses or asterisks, such as "[Music]", "(upbeat music)" or "*laughs*", are removed,
      also when they span words. A segment start or a pause ends an open note.
    - A line whose words have a mean Whisper token probability under 0.5 is dropped, because Whisper invents text
      over instrumental parts. The value is not yet tuned on real songs.
    - Overlapping windows can both keep a phrase near a window edge. A line with the same words as the line before
      it is dropped if it starts sooner than 250 ms per word after it.
    - Generate timings can refine the times later.
  - Generate lyrics and Generate timings share one background job. A new start of either one stops the running one.
    The running job stops only after the new start passes its checks and questions. If the user declines a question,
    or a model download runs, the running job goes on.
  - Edit > Reset line timing sets every line time to 0:00.00 after a confirmation.
  - Whisper reads 10 s windows of the vocals and of the plain mix, in the language of the lyric text. Each 5 s slot
    keeps the transcript that hears more lyric words. Two passes take about twice the time of one.
  - If the singer repeats lines that the lyrics write once, such as a chorus, the aligner adds timed copies of
    those lines. See `docs/superpowers/specs/2026-12-25-lyric-repeats-design.md`.
  - Edit > Unsynced lyrics... opens a window with a "Source:" label and two tabs, Tags and Editor. Editor is shown
    first. Both are plain-text views with line numbers.
    - Tags shows the lyrics tag of the song file, read only. A song without the tag shows an empty view and says so.
    - Editor shows the table lines as unsynced text, without times. With an empty table it starts from the tag text.
      "Replace" replaces the lines at 0:00.00. "Keep times" changes only the text when the line count matches.
    - Replace, Keep times and Save unsynced lyrics act on the Editor tab and are disabled while Tags shows.
    - "Save unsynced lyrics..." at the lower left writes the text to a separate `.txt` file (UTF-8 without a byte
      order mark, CRLF). The save dialog proposes the song name with `.txt` in the song folder. The window stays
      open. The song file and its tags never change, and the save refuses the song file as a target.
    - The save always writes a `.txt` file. The dialog offers only the text file type, and a name with another
      extension gets `.txt` added.
  - File > Export as unsynced lyrics (Ctrl+Shift+E) writes the table lines without times to a `.txt` file. The text
    is the same as the Editor tab shows, and the save follows the same rules. The item is disabled with no lines.
  - The first guess asks before it downloads the speech model (190 MB). A status bar shows progress and results.
  - Tools > Whisper > Download model downloads the speech model, or downloads it again after a question. It stops a
    running guess, and Generate timings waits until it ends. Line edits and a new song do not stop it. A download start
    deletes temp files that killed downloads left.
  - Tools > Whisper > Check for updates asks the server for the model headers. It compares the ETag stored at
    download, or else the file length. If the server copy differs, it offers the download.
  - An optional `%LOCALAPPDATA%\LrcEditor\settings.json` can override the model download with the keys `modelUrl`
    (an absolute http or https URL) and `modelFileName` (a file name without a folder). The key `modelHeads` gives
    the model size for the word times, for example `Base`, `SmallEn`, `Medium` or `LargeV3`. It must match the model
    at `modelUrl`. The default is `Small`, which matches the default model. An unknown size is an error.
- **Beat grid:** see `docs/superpowers/specs/2026-12-25-beat-quantize-design.md`.
  - A background task detects one fixed tempo and the beat phase when a song opens. The waveform shows beat and bar
    ticks. A project with a stored grid uses the stored grid.
    - The detection searches 60 to 200 BPM and favors 100 to 180 BPM. A tempo below 100 BPM doubles if onsets also
      fall halfway between the beats, so that a slow kick with hits on the half beats reads at the faster pulse. The
      double must stay at or below 180 BPM.
  - A toolbar (ToolStrip) under the menu holds, in groups: Add line and Delete line; the Toggle snapping button and
    the Grid list (Auto, 1/4, 1/8, 1/16, 1/32, 1/64 note); the BPM field, Tap and Detect; the two Time fields and
    "Beat 1 here"; the Metronome toggle. Items that do not fit the window width go to the overflow menu at the right
    end.
  - If the user adds the first line to an empty project with no song, a warning says that no song is loaded and that
    the line starts at 0:00.000. OK adds the line. Cancel adds nothing, and the next first line warns again. After
    OK the warning does not show again for that project; Close song starts a new empty project and shows it again.
  - Toggle snapping is an app setting, not a project setting. The app keeps its state between runs in
    `preferences.json` next to `settings.json`. A change does not mark the project as changed.
  - While Toggle snapping is on and a grid exists, Add line and a click in the waveform go to the nearest grid point
    at the Grid size. The playhead keys and the transport buttons do not snap.
  - The Grid list sets the snapping step and the grid lines on the waveform. Below 1/4, the waveform draws faint lines
    between the beat lines at the chosen note value. If these lines are closer than 4 pixels, the waveform leaves
    them out until the user zooms in. Projects store the value in beats (1, 0.5, 0.25, 0.125 or
    0.0625).
  - Auto is the default. With Auto, the grid size follows the waveform zoom. The waveform uses the finest note value
    from 1/4 to 1/64 whose lines are at least 12 pixels apart, and snapping uses the same value. If even 1/4 lines are
    closer, the waveform shows beat lines only and snapping uses 1/4. A fixed entry ignores the zoom. Projects store
    Auto as a division of 0.
  - Tap: each click is one beat. From the second click the BPM follows the average interval of the last 8 clicks.
    A pause over 2 s starts a new count. Beat 1 stays where it was.
  - Detect runs the tempo detection again and replaces the grid, also a grid from a project.
  - Time: the time signature, default 4/4, in two number fields: the beats per bar, then the note value after a
    slash. Each field takes 1 to 24, and a typed value outside that range goes back to the old value. The beats set
    the bar ticks, the Bar step buttons and the metronome accent. A project stores the signature; a project without
    it, or with a value outside the range, opens as 4/4.
  - Metronome: while it is checked, playback adds a click on each beat, higher and louder on beat 1 of a bar. It is
    not stored in the project.
  - A right-click on a row opens a menu with these items:
    - "Snap to grid".
    - "Snap to playhead" moves the selected lines, without quantize. The first line goes to the playhead, and the
      other lines keep their time offsets from it. Times clamp to the song end. The moved lines stay selected.
    - "Duplicate to playhead" copies the selected lines. The first copy goes to the playhead, and the other copies
      keep their time offsets. The copies become selected.
    - "Clear timing" sets the selected lines to 0:00.000. The cleared lines keep their order among themselves and
      come after the lines that are already at 0:00.000. They stay selected. A selection that starts at the top keeps
      the whole table order.
    - A separator.
    - "Copy offsets" puts the time offsets of two or more selected lines from the first selected line on the system
      clipboard, as the text `lrc-editor-offsets:0,1200,2500` (milliseconds).
    - "Paste offsets" gives the selected lines those offsets. The first selected line keeps its time, and times
      clamp to the song end. Paste is disabled if the clipboard holds no offsets, or if the count of offsets differs
      from the count of selected lines. The changed lines stay selected, and undo reverts the paste.
    - A separator.
    - "Delete" deletes the selected lines.
  - A second toolbar under the waveform holds the transport, in groups: the Vocals toggle; `|<` and the back step
    buttons; Play/Pause and Stop; the forward step buttons and `>|`; the time display; the Vol slider; the Speed
    slider. The Vocals toggle sits at the left end. The seek, play and step buttons sit in the middle of the toolbar,
    under the middle of the waveform. The time display and the two sliders sit at the right end. If the window is too
    narrow for both, the buttons move left until they touch the time display. Items that do not fit go to the
    overflow menu at the right end.
  - The transport takes a click while another window is active. The first click activates the window and also runs
    the control, so a click on Play starts playback at once. The upper toolbar keeps the usual Windows behavior.
  - The Vol and Speed sliders are ToolSlider controls, not TrackBar. A TrackBar paints a solid background, and the
    toolbar gradient cannot show through it. ToolSlider draws the system trackbar track and the pentagonal thumb
    (pointing down) on a transparent background. The track is level with the middle of the toolbar text, and the
    thumb is in the vertical middle of the slider. The mouse, the arrow keys, Home, End and the mouse wheel change
    its value.
  - The Vol slider has a round thumb. The track to the left of the thumb has the system highlight color, so the
    filled part shows the volume level. The Speed slider keeps the pentagonal thumb and an unfilled track.
  - The Speed slider has four steps: 0.25x, 0.5x, 1x and 2x. The pitch stays the same at every speed. The managed
    SoundTouch.Net library (LGPL-2.1-or-later) stretches the audio. At 1x the stretch stage is not in the output
    chain. A speed change keeps the position and the play state. The speed also applies to the vocal preview and the
    metronome, and it stays when another song opens. The metronome clicks go in after the stretch stage, so that
    SoundTouch does not smear them. Each click plays at the output time of its beat, with the same sound at every
    speed.
  - The transport buttons `< 1/16` and `1/16 >` move the playhead to the previous or next sixteenth-note grid point.
    The buttons `< 1/8` and `1/8 >` move to the previous or next eighth-note grid point.
    The buttons `< 1/4` and `1/4 >` replace the 5 s skip buttons. They move to the previous or next beat.
    The buttons `< Bar` and `Bar >` move to the previous or next bar start. A bar has the beat count of the Time
    field, counted from "Beat 1".
    A step that would go before 0 or after the song end does nothing.
    A back step less than 1 s after the previous step continues from that step's target, so repeated back presses
    during playback keep going back.

## Data formats

`.lyricproj` version 1 is gzip-compressed JSON. Version 2 is a gzip-compressed tar archive. Load also accepts a file
without gzip compression (no `1F 8B` signature).
An optional `beatGrid` object stores `bpm`, `offsetMs`, `division`, `beatsPerBar` and `beatUnit`. A bad value drops
the whole object. A `snap` key from an older file is ignored.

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
- Version 2, written while Embed song or Embed vocals is checked, is a tar archive with these entries in order:
  - `project.json`: the project JSON, always the first entry, so that a reader learns the layout first.
  - `song/<file name>`: the bytes of the song file, unchanged.
  - `vocals.wav`: the extracted vocals as a 16-bit mono PCM WAV file at 16 kHz.
- The JSON of version 2 names the entries. A version 2 file with a missing entry, a first entry other than
  `project.json`, or a vocal file that is not 16-bit mono PCM does not open. A tar archive with version 1 JSON, or
  version 2 JSON outside a tar archive, does not open either.

```json
{
  "version": 2,
  "embeddedSong": { "fileName": "a.flac", "entry": "song/a.flac" },
  "embeddedVocals": { "entry": "vocals.wav" }
}
```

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
