# Hyperion LRC Editor Design

## Intent

A Windows desktop tool that adds timestamps to song lyrics. The user plays a song, presses Add at the right moment,
and types the lyric text. The tool exports a standard `.lrc` file for use with Plexamp.

## Goals

- Play common Plexamp library formats: `.mp3`, `.flac`, `.m4a`, `.ogg`, `.wav`. With FFmpeg on the computer, also
  `.opus`, `.ape`, `.wv`, `.tta` and other formats that FFmpeg reads.
- Show a zoomable waveform with a played/unplayed split and a playhead. Click seeks. A drag moves
  the playhead with sound. Shift+drag selects a time range.
- Edit lines in a table with a time column and a text column.
- Save and load a `.lyricproj` file. The file embeds the lyrics.
- Import and export `.lrc` with line times.
- Set optional start times for the words of a line, and an optional end time for the line. The project, the enhanced
  .lrc export and the synced lyrics tags keep them.

## Non-goals

- Audio editing.
- Automatic lyric download. Lyrics come only from Tools > Find lyrics online, on request.

## Anti-goals

- The tool must not change the song file, except for its lyrics tags, and only through the two commands in the File
  menu. The audio data and all other tags must stay the same.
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

The user picked A, and later C for each computer that has FFmpeg. A is then the fallback. The app does not ship
FFmpeg.

## Window layout (decided by the user)

```
File  Edit  Playback  View  Tools (standard menu bar under the title bar)
  File: Open song..., Open project..., Open recent >, Close song (Ctrl+W), ---, Save (Ctrl+S), Save as..., Embed song,
        Embed vocals, Embed karaoke, ---, Import .lrc..., Export .lrc... (Ctrl+E), Export enhanced .lrc...
        (Ctrl+Shift+E), Export unsynced lyrics... (Ctrl+Alt+E), ---, Export karaoke...,
        Export vocals..., ---, Save synced lyrics to song tags...,
        Save unsynced lyrics to song tags..., ---, Exit
  Edit: Undo (Ctrl+Z), Redo (Ctrl+Y), ---, Add line at playhead (Enter), Delete line (Del), Select all (Ctrl+A), Go to
        first line (Home), Go to last line (End), Deselect (Esc), Duplicate selection (Ctrl+D), Copy selection
        (Ctrl+C), Paste at playhead (Ctrl+V), ---, Quantize, Tempo > (Restart bar at playhead, Start section at
        playhead, Delete section at playhead, Use tempo at playhead for the whole song), Unsynced lyrics..., ---,
        Reset lyrics from file, Clear lyrics, Whisper > (Generate lyrics, Generate timings), Reset line timing
  Playback: Play/Pause (Space), Stop, ---, Go to start (Ctrl+Home), Go to end (Ctrl+End), Previous line (Ctrl+Page
        Up), Next line (Ctrl+Page Down), ---, < 1/64 (Alt+Shift+Left), < 1/32 (Ctrl+Shift+Left), < 1/16 (Shift+Left),
        < 1/8 (Left), < 1/4 (Ctrl+Left), < Bar (Alt+Left), ---, Bar > (Alt+Right), 1/4 > (Ctrl+Right), 1/8 > (Right),
        1/16 > (Shift+Right), 1/32 > (Ctrl+Shift+Right), 1/64 > (Alt+Shift+Right)
  View: Reset Layout, Toolbar position > (Top, Below the table, Below the transport, Left, Right),
        Table position > (Top, Between the waveform and the transport, Bottom),
        Waveform position > (Above the table, Below the table),
        Transport position > (Top, Between the table and the waveform, Bottom), Toggle vocals (Alt+V),
        Toggle karaoke (Alt+K)
  Tools: Whisper > (Download model, Check for updates), Find lyrics online..., ---, Options... (Ctrl+,)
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
- **Decoders:** the app looks for `ffmpeg.exe` and `ffprobe.exe` in the folder from Tools > Options, in the app folder
  and on the PATH. If it finds them, FFmpeg decodes every song. If they are missing, or if FFmpeg cannot open the file,
  NAudio decodes it.
  - Both decoders give the same times for most formats. They differ for MP3 and AAC. The encoder adds silence at the
    start, FFmpeg removes it, and Media Foundation keeps it. A measured MP3 file played 39 ms later in Media
    Foundation, and an M4A file 23 ms later. Times that the user set with one decoder are off by that amount with the
    other one.
  - A project stores the decoder that its times fit. If that is the Windows decoder, or if an older file names none,
    and FFmpeg now decodes the song, the app compares the first minute of both decodes (`DecoderOffset`). If they
    differ, it asks to move the times.
    - Move times moves the lines with their word times and the beat grid, as one undo step. Lines at 0 stay.
    - Keep times changes nothing. After either answer, a save stores the decoder and the question does not come back.
    - The embedded vocals and karaoke audio always move, because they must fit the sound.
    - If the comparison fails, for example for a silent song, there is no question, and the file keeps its decoder.
    - A project from FFmpeg that opens on a computer without FFmpeg gets no correction. An embedded song avoids this.
  - FFmpeg writes PCM into a pipe, without temporary files. The waveform, the beat detection and the speech functions
    use the decoder that opened the song, also if the FFmpeg folder changes later. More than 2 channels become stereo.
    Sample rates above 192 kHz become 48 kHz.
  - If the file has no duration for the audio, for example raw AAC or an MKV video in FFmpeg, one full decode counts it.
  - Time 0 is the first audio sample, also in a video whose audio starts later.
  - If FFmpeg fails before the song end, the read fails with an error. A damaged or cut file plays as far as it decodes.
  - FFmpeg can read local files only, so that a playlist file cannot start a download.
  - If no decoder opens the file, an error window opens. Without FFmpeg, it says how to add it. Else it shows both
    errors.
  - The app does not download FFmpeg.
- **Vocal preview:** the Vocals toggle at the left end of the transport, or View > Toggle vocals, plays the extracted
  vocals (16 kHz mono) in place of the song, at the same position and play state. Each song load starts the extraction
  in the background, with no status text. If the user turns on Vocals before the extraction ends, a modal window shows
  its progress. The window closes by itself when the extraction ends, and the vocals then play. Cancel closes the
  window and turns the toggle off, but the extraction goes on. If the extraction failed, Vocals starts it again, and a
  second failure shows an error window. The vocals stay in memory (about 2 MB per minute) until another
  song opens. While the vocals play, the waveform pane shows the waveform of the vocals, with the same detail as the
  song waveform. Off goes back to the song.
- **Karaoke preview:** View > Toggle karaoke (Alt+K) plays the song without the vocals, as 44.1 kHz stereo PCM. It has
  no toolbar button. Only one preview plays at a time, so karaoke turns the vocals off, and the vocals turn karaoke off.
  - The app makes the audio only when the user first needs it: with the toggle, with Export karaoke, or with a check of
    Embed karaoke. The toggle and the export show the same progress window as Vocals. A project with karaoke audio
    needs no extraction.
  - `KaraokeExtractor` subtracts the sound in the center of the stereo picture from both channels. Sound below 120 Hz
    stays. Instruments in the center, such as a snare drum, become quieter too, and stereo effects on a voice stay.
  - A mono song, or a song with the same sound in both channels, has no karaoke version. An error window says so.
  - The audio stays in memory (about 10 MB per minute) until another song opens. The waveform pane shows its waveform.
- **Export karaoke / Export vocals:** the two File items write the audio of a preview to a 16-bit PCM WAV file.
  Karaoke is 44.1 kHz stereo, and the vocals are 16 kHz mono. The dialog proposes the song name with "(karaoke)" or
  "(vocals)". It refuses the song file as a target.
- **Playback warning:** while a song plays, Open song, Open project, Close song and closing the window ask "Stop
  playback?" first. Open song and Open project ask before the file picker. The warning comes before the save prompt.
  "Stop playback" pauses playback at once. If the user then cancels the file picker or the save prompt, the song
  stays paused at the same position.
  A "do not warn again" box turns the question off until the app closes. Windows shutdown does not ask.
- **Close song:** File > Close song (Ctrl+W) closes the song and the project. If there are unsaved changes, the save
  prompt shows first, and Cancel keeps everything open. The window then goes back to its start state, with no lines,
  tags or beat grid. Background work for the song stops. The item is disabled while no song is open.
- **Hotkeys:** these are the default keys. Tools > Options > Keybinds changes them. Enter adds a line at the playhead.
  Delete deletes the selected lines. Left and Right move the playhead to the previous or next 1/8 grid point.
  Ctrl+Left and Ctrl+Right move it to the previous or next 1/4 grid point. Shift+Left and Shift+Right move it to the
  previous or next 1/16 grid point. Ctrl+Shift+Left and Ctrl+Shift+Right move it to the previous or next 1/32 grid
  point. Alt+Shift+Left and Alt+Shift+Right move it to the previous or next 1/64 grid point. Alt+Left and Alt+Right
  move it to the previous or next bar line. These keys do nothing while a cell is in edit mode or a text, number or
  list field has focus. Otherwise the arrow keys step the playhead and do not move the table selection.
  - Ctrl+C copies the selected lines to the system clipboard as LRC text, one `[mm:ss.fff]text` line per line.
  - Ctrl+V adds the lines on the clipboard. The first line goes to the playhead, and the others keep their time
    offsets. Plain text without timestamps adds one line per text line at the playhead. The new lines become
    selected. Paste needs a loaded song.
  - Ctrl+D runs "Duplicate to playhead".
  - Insert runs "Insert line before" on the selected lines.
  - Shift+Page Up sets the next higher speed, and Shift+Page Down sets the next lower speed.
  - Shift+Home raises the volume by 5 %, and Shift+End lowers it by 5 %. A held key repeats.
  - The release of Alt never moves the keys to the menu bar, also after a shortcut with Alt (`AltKeyRelease`). Alt with
    a menu letter and F10 open the menu.
  - An Alt press shows the underlines of the menu letters. They go away when Alt goes up, when the menu closes, or when
    another window becomes active. They always show if Windows has the setting to underline access keys.
  - Alt+V turns the vocal preview on and off. While no song is open, the status bar shows "No vocals to switch to."
    Alt+K does the same for karaoke, with "No karaoke to switch to."
  - Ctrl+Space runs "Move playhead here" for the first selected line.
  - Ctrl+Enter runs "Snap to playhead" on the selected lines.
  - Home selects the first line of the table, and End selects the last one. The table scrolls to the line. The Edit
    menu has both as "Go to first line" and "Go to last line".
  - Ctrl+Home moves the playhead to the start of the song, and Ctrl+End moves it to the end.
  - Ctrl+Page Up moves the playhead to the time of the previous line, and Ctrl+Page Down to that of the next line.
    Lines with equal times are one step. Without another line in that direction, the playhead stays. Playback goes on
    from there if it runs. Repeated back steps during playback follow the rule of the grid steps.
  - The Playback menu has an item for each transport action and shows its key. The step items need a beat grid.
  - Ctrl+A selects all lines.
  - Delete line, in the Edit menu and on the toolbar, is enabled only while one or more lines are selected.
  - The Edit menu has an item for each of these keys. The menu items always act on the lines.
  - Esc clears the table selection. In a cell edit, Esc cancels the edit instead. A left click on the table
    background (below the last row or right of the columns) also clears the selection.
  - In a text field or a cell edit, Ctrl+A, Ctrl+C, Ctrl+V and Esc keep their usual meaning in that field.
- **Waveform height:** a grip with a row of dots sits at the table side of the waveform. Dragging it toward the table
  makes the waveform taller and the table shorter. Dragging it back shrinks the waveform, but never below its
  starting height. The table keeps at least 80 pixels. The app keeps the height between runs as
  `waveformHeight` in `preferences.json`. If the window is too low for it at the start, the height is less, but the
  saved value stays.
  View > Reset Layout sets the starting height again, puts the panels in the default order, docks the toolbar at the
  top and resets the window size.
- **Panel order:** the table, the waveform and the transport stand one below the other, in any order. The default is
  table, waveform, transport.
  - Each panel has a move grip at the left end. The dots of the table grip and the waveform grip are level with the
    middle of the panel. They fill at most a third of the panel height, and there are three to nine.
    The dots of the toolbar grip and the transport grip are level with the middle of their items. There are nine at
    most, also while the toolbar is at a side. All grips draw their dots in the ControlDark system color.
  - A drag of a move grip shows three strips, which are above, between and below the other two panels. The drag
    works as for the toolbar.
  - View > Waveform position moves the waveform directly above or below the table. View > Table position and
    View > Transport position have the three places of their panel.
  - The waveform keeps its height in each order.
  - The app keeps the order between runs as `panels` in `preferences.json`. An order that does not hold each panel
    exactly once gives the default.
- **Toolbar position:** the toolbar docks at the top (default), below the table, below the transport, at the left side
  or at the right side. At a side, its items stand one below the other.
  - The mouse pointer is a four-arrow move pointer over the toolbar grip and during a drag.
  - A drag of the toolbar grip shows a strip at each place and marks the nearest one. The release docks the toolbar
    there. A release away from all strips, or Esc, leaves the toolbar where it is.
  - View > Toolbar position does the same without a drag. A check mark shows the current place.
  - The app keeps the place between runs as `toolbarDock` in `preferences.json`. It is not a project setting.
- **Window size:** the app saves the window size and the maximized state when it closes, as `windowWidth`,
  `windowHeight` and `windowMaximized` in `preferences.json`. The next start uses them. The first start uses 1100 x 650.
  - A window that is larger than the screen, or partly outside, gets a size and a place that fit. The app does not save
    the window position.
  - View > Reset Layout sets 1100 x 650 again. A maximized window stays maximized and gets this size after a restore.
- **Waveform:** the song is decoded once into 200 min/max peak pairs per second. Each pixel column takes the min and
  max of the pairs in its time range. Click seeks.
  - A drag jogs: the playhead follows the pointer, and the app plays a sample of 80 ms from each point that it reaches.
    Samples fade into each other. While the pointer rests, there is no sound. The samples play at normal speed, also if
    the speed is not 1, and without the metronome.
  - A jog does not snap to the grid, so that the user can find a time by ear. If the pointer
    is at a side of the waveform or past it, a zoomed view pans in that direction, and the playhead stays at the edge
    of the view. The pan is faster if the pointer is farther away, up to two views per second. The word timings window
    does the same. If the song played before the jog, it goes on from the new position.
  - Shift+drag selects a time range. The playhead goes to the point where the drag starts. While Toggle snapping is on,
    both ends snap to the grid, but the song start and the song end stay exact. A click, or a right-click
    outside the range, clears the selection.
  - A right-click opens a menu with the tempo section commands. See "Beat grid". It does not move the playhead.
  - The wheel zooms around the pointer, from the whole song down to 2 s. Shift+wheel or a sideways wheel scrolls.
  - A drag with the middle mouse button pans a zoomed view. The time under the pointer stays under it. The playhead and
    the selection stay where they are, and the view does not page during the pan.
  - A scroll bar is always under the waveform, so that the waveform keeps its height on a zoom. It has no function while
    the whole song shows.
  - When the playhead moves out of a zoomed view, the view pages so that the playhead is 10 % from the left edge.
    If the user scrolled the view away from the playhead, the view stays where it is. Every transport control (Play,
    Stop, `|<`, `>|` and the step buttons and keys) pages a zoomed view to the playhead if the playhead is outside it,
    also after the user scrolled away.
  - Play at the song end starts again from 0.
- **Add:** insert a row at the playhead time, in time order. Put the cursor in the text cell of the new row.
- **Delete:** remove the selected rows.
- **Edit:** the time cell shows `mm:ss.xx`, as the export does, and accepts one to three decimals. A cell edit that
  does not change the text keeps the exact time. A time edit re-sorts the table. The text cell is plain text.
  The start of an edit in a time or text cell deselects all other rows.
- **Current line:** the table highlights the last row whose time is not after the playhead.
- **Current word:** if the current line has word timings, the table also highlights the word at the playhead, in the
  highlight color. The words of a phrase with one time are highlighted together. The highlight goes on from word to
  word during playback, and it follows each move of the playhead. The last word keeps it until the end time of the
  line, or until the next line starts. In a selected row, the text color and the background color of the highlight
  change places.
- **Highlight colors:** the highlight color is the Windows color or a color from Tools > Options. The current line
  takes a light tint of it (25 % on the window color). The played part of the waveform takes a brighter variant (30 %
  white). The selected table rows and the volume fill take the color itself. The text on selected rows is white, or
  black if white has a contrast below 4:1. With a color from the options, the active menu and toolbar items also take
  tints of it. The Speed slider thumb then takes the color too. The text selection in the two text fields of the "Set
  word timings" window also takes the color (`HighlightTextBox`). The header of a
  selected row takes the 25 % tint, in the lyric table and in the Keybinds table. The column headers do not change with
  the selection. Windows draws the buttons and the text selection in the other fields, so they keep the Windows colors.
  All highlights follow a change of the Windows colors if no color is set. The waveform background and ticks are neutral
  grays.
- **Undo / Redo:** Edit > Undo (Ctrl+Z) and Edit > Redo (Ctrl+Y) step through the states of the lines,
  the tags and the beat grid.
  - All changes from one action form one step, for example a quantize, an import or a Whisper result.
  - The history keeps 200 steps. A new change after an undo removes the redo steps.
  - Opening a song or a project and closing the song start a new history. The history is not saved in the project.
  - In a text field or a cell edit, Ctrl+Z and Ctrl+Y act on that field. The menu items always act on the
    song. In the BPM field, the keys also act on the song if the field has no typed text to undo.
  - An undo in the main window of a step from the "Set word timings" window shows a warning first, because it takes back
    all changes of that window. Cancel keeps them. Redo has no warning.
  - Every grid change by the user is a step: the section commands, the BPM field, Tap, "Beat 1 here" and Detect. BPM
    changes of one section with pauses below 2 s form one step.
  - The automatic detection on song open is not a step. If the lines change before it ends, undo keeps the grid.
    A grid that the user made before it ends stays.
  - The time signature, the Grid list and the Embed items are settings, and undo does not change them.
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
- **Embed song / Embed vocals / Embed karaoke:** three check items under File. While one of them is checked, Save writes
  a version 2 project that also holds the song, the extracted vocals or the karaoke audio. With all cleared, Save
  writes version 1.
  - A new song starts with all cleared. A project opens with the items that its file holds checked.
  - If Embed vocals is checked before the extraction ends, Save leaves the vocals out, says so in the status bar,
    and keeps the project marked as changed. The same applies to Embed karaoke.
  - If the vocal extraction failed, Save shows the error, clears Embed vocals and saves the rest.
  - A check of Embed karaoke starts the karaoke extraction in the background. A status message says when it is ready.
    Audio above 512 MB, which is about 50 minutes, cannot be embedded.
  - If FFmpeg is present, the song goes into the project as a PCM WAV file (`SongEmbedder`). It has the samples that
    playback uses, so another computer plays it at the same times, also without FFmpeg. It has 24 bits if the song has
    more than 16, else 16 bits. The text tags and the lyrics of the song go into the WAV file.
  - The project holds the original song file if FFmpeg is missing or if the song is already a WAV file. It also does so
    if the PCM file would be larger than 512 MB, which is about 50 minutes at CD quality, or if the conversion fails.
    A status message names these last two cases.
  - If the song file of a version 2 project is missing, the song plays from the embedded copy without the locate
    question. The app writes the copy to `%LOCALAPPDATA%\LrcEditor\embedded`, with a name from a hash of the bytes.
    A save still records the path of the original file. The export dialogs then propose the folder of the project and
    the name of the original file. They never open the stored folder, because it could be on a foreign server.
  - Embedded vocals replace the extraction when the project opens, so the Vocals toggle and Whisper do not wait.
- **Export:** write `.lrc`. Default name is the song file name with `.lrc`. Default folder is the song folder.
  - ID tags come first. The song's metadata gives `ti`, `ar`, `al`, `au` (composer) and `length` (`mm:ss`). A song tag
    replaces a project tag with the same key. Other project tags (`by`, `offset`, ...) follow.
  - `re` is "Hyperion LRC Editor", and `ve` is the version of the app. They replace imported ones. The app makes no `by`
    or `offset` tag of its own.
  - An `.elrc` file also has these tags, if the app has a value:
    - `genre`, `year`, `bpm`, `key` and `mood` come from the song's metadata. The tempo of the beat grid replaces `bpm`,
      but not if the grid has several tempos.
    - `la` is the language (ISO 639-1), guessed from the text (`LyricLanguage`). No clear guess gives no tag. A project
      tag goes before the guess.
    - The app never makes a `rating` tag, because song files have no common field for it. An imported one stays.
  - Lines with the same trimmed text become one line with all their timestamps, for example
    `[00:21.10][00:45.10]chorus`. Merged lines are ordered by their first timestamp.
- **Save lyrics to song tags:** two File commands write the table lines into the tags of the song file. A question names
  the file first, and says if lyrics of the same kind get replaced. A normal save never changes the song file.
  - `.mp3`, `.wav` and `.aiff` get ID3v2 frames. Synced lyrics go to `SYLT` (content type 1, times in ms), with a
    newline in front of each line after the first, and of a blank first line. An end time at the end of the frame has
    a space as its text. Unsynced lyrics go to `USLT`. A new frame has the language `XXX`
    (unknown). A frame that exists keeps its language. Frames in other languages stay. The ID3v2 version stays.
  - `.flac`, `.ogg` and `.opus` get Vorbis comments. The specification defines no lyrics field, so the names are the
    usual ones. `LYRICS` holds synced lyrics as LRC text, with one time per line and marks for word times.
    `UNSYNCEDLYRICS` holds plain text. Plain text in `LYRICS` counts as unsynced lyrics, and a save of unsynced lyrics
    replaces it.
  - Synced lyrics need at least one line with a time. The times include the `offset` tag. LRC text has hundredths, and
    `SYLT` has milliseconds.
  - Other file types, and a song that plays from the copy in a project, give a warning.
  - The write goes to a copy next to the song. The copy replaces the song in one step, but only if the lyrics read
    back correctly and the audio data and the other tags are the same. A failure leaves the song file as it was.
  - The app must not hold the song file during the write. Playback frees it when the waveform read ends. While a
    background job reads the file, a warning asks the user to try again later. The window does not close during a write.
  - Opening a song and Edit > Reset lyrics from file read both kinds. Synced lyrics come first.
    - Synced lyrics of other programs also load: LRC text in any lyrics field (also `SYNCEDLYRICS` and the lyrics of
      `.m4a`), and `SYLT` frames with the content type "text transcription" or "other".
    - A `SYLT` frame can have an entry for each word. The words up to a newline become one line with the time of the
      first word, and the other entries become word times. An entry without text after the last word is the end time of
      the line. Without any newline, each entry is a line.
    - Times in MPEG frames become milliseconds, from the sample rate and the samples per frame of the song.
- **Import:** read `.lrc`. See the rules below.
- **Unsynced lyrics:** lyrics without times, and how the tool gives them times.
  - Open song closes the current project first: its lines, tags and path go away, after the save prompt. The save
    prompt comes before the file picker. If the song does not open, the project stays.
  - A song opened without a project fills the empty table from its lyrics tags. Synced lyrics keep
    their times, and the status bar shows the count of lines. Unsynced lyrics get 0:00.00.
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
    those lines.
  - Edit > Unsynced lyrics... opens a window with a "Source:" label and two tabs, Tags and Editor. Editor is shown
    first. Both are plain-text views with line numbers.
    - Tags shows the lyrics tag of the song file, read only. A song without the tag shows an empty view and says so.
    - Editor shows the table lines as unsynced text, without times. With an empty table it starts from the tag text.
      "Replace" replaces the lines at 0:00.00. "Keep times" changes only the text when the line count matches.
    - Replace, Keep times and Save unsynced lyrics act on the Editor tab and are disabled while Tags shows.
    - "Save unsynced lyrics..." at the lower left writes the text to a separate `.txt` file (UTF-8 without a byte
      order mark, CRLF). The save dialog proposes the song name with `.txt` in the song folder. The window stays
      open. This save does not change the song file, and it refuses the song file as a target.
    - The save always writes a `.txt` file. The dialog offers only the text file type, and a name with another
      extension gets `.txt` added. If a file with that longer name exists, a question comes before the write.
  - File > Export unsynced lyrics (Ctrl+Alt+E) writes the table lines without times to a `.txt` file. The text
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
  - The key `musixmatchApiKey` in the same file holds the Musixmatch API key for Find lyrics online. An empty value is
    an error. The tool never sends the key to any service other than Musixmatch.
- **Find lyrics online:** looks up the unsynced lyrics of the song on request.
  - Tools > Find lyrics online reads the `ar` and `ti` tags of the song file and the song length. Without an artist or a
    title tag, the lookup does not start.
  - MusicBrainz lists the recordings for the tag title and artist. A recording matches when its title equals the tag
    title and its artist contains the tag artist, ignoring case. Matches come first, then the length closest to the
    song length.
  - A modal "Find lyrics online" window lists the sources. The first row is the song tags. The other rows are the
    MusicBrainz recordings. The user picks one row with "Use source", or cancels. The row sets the artist, title and
    length for the lyric source. Cancel ends the lookup without a request to the lyric source.
  - If the MusicBrainz search fails, the window still opens. It shows the error above the list, and the list has only
    the song tags. The lookup then goes on with them.
  - The picker has a "Lyrics from" dropdown with LRCLIB and Musixmatch. It starts on the source set in Options.
    Musixmatch is listed only when a key is set.
  - LRCLIB (`https://lrclib.net/api/get`) takes the title, the artist and the length. It needs no key. It returns plain
    lyrics. If it has only synced lyrics, the times are removed. An instrumental song or a 404 gives no lyrics.
  - Musixmatch returns the lyrics for the chosen artist, title and length. The lookup reads unsynced lyrics only.
  - The free Musixmatch plan returns part of the lyrics. The notice that follows the text is removed.
  - The text opens in the Unsynced lyrics window. Replace, Keep times or Cancel decide what changes. Until then the
    table does not change.
  - Without `musixmatchApiKey`, Musixmatch is not offered. LRCLIB and MusicBrainz still run.
  - A new lookup, or a song change before the answer arrives, discards the answer.
  - Each lookup that ends without lyrics opens a warning window. Examples are a song without tags, no lyrics found, an
    invalid `settings.json`, and a lyric source that does not answer. A cancel shows a message in the status bar only.
  - Each lookup sends one MusicBrainz request and one request to the lyric source. The User-Agent is
    `LrcEditor/1.0`. MusicBrainz asks for a contact address, so only its requests add the URL of the GitHub repository.
  - MusicBrainz often answers 503. The lookup then waits and sends the request again, up to 5 attempts in total. The
    waits are 1, 2, 4 and 8 s. A longer `Retry-After` replaces a wait, up to 10 s. Cancel also stops a wait. Other
    errors are not tried again. A MusicBrainz request without an answer fails after 15 s.
- **Options (Tools > Options):** a modal window with two tabs. The help texts are tooltips of (?) icons. An icon stands
  after the label of its row, or at the lower left of the Keybinds tab.
  - The Options tab sets the Musixmatch API key and the "Lyric source" dropdown (LRCLIB or Musixmatch). The key box
    hides the text until "Show key" is ticked. OK writes the options to `settings.json` and keeps the other keys.
    An empty key box removes the key. The key controls are disabled while the source is LRCLIB, and OK
    then keeps the key. The default source is LRCLIB, stored as `lyricSource`.
  - The "FFmpeg folder" box, stored as `ffmpegFolder`, is for an FFmpeg that is not on the PATH. While it is empty, it
    shows where the search found FFmpeg. OK refuses a folder without `ffmpeg.exe` and `ffprobe.exe`.
  - The "Highlight color" row, stored as `highlightColor` (`#RRGGBB`), shows a sample of the color. Choose... opens the
    color window. "Use Windows color" removes the color. OK applies the color at once.
  - The Keybinds tab is a table with the columns Action, Keybind, Context and a Reset button.
    - Each menu item, context menu item and toolbar item is one action. An item in several places, for example Delete
      line, is one row. Submenus and the entries of Open recent have no row. The Grid list has a row for each entry.
      The number fields have a row that moves the focus to the field, and the sliders have an up and a down row.
    - Context says when the key works. It is not editable. "Outside text fields" means that the key does nothing
      during a cell edit and in a text, number, list or slider field. A key that types or edits text, such as S or
      Ctrl+C, never runs an action in such a field.
    - A double-click on a row records a key. The cell shows the held keys. When the user releases all of them, the
      largest set of keys that were down together becomes the key. This can be more than one key, for example Q+W.
      Modifiers alone do not count, and the recording goes on. All keys go to the recording, also Esc and Enter. A
      mouse click or a change to another window cancels it.
    - Reset gives a row its default key. The right-click menu has Set keybind, Reset keybind and Unbind.
    - "Reset all" below the table gives every row its default key, without a question. Cancel brings the old keys
      back. The button is disabled while all keys are the defaults.
    - Each action is in one of four areas. The word timings actions work only in the Set word timings window. The five
      waveform menu actions are active while the pointer is on the waveform. The actions that need a selected line are
      active while lines are selected. All other actions are in the general area, which is always active.
    - Actions in different areas can share a key without a warning. The waveform gets the key first, then the
      selected lines, then the general area. If the action of the active area cannot run, the key does nothing. An
      action that does not work in text fields leaves the key to the others there.
    - In one area, a key belongs to one action. If another action has it, a warning says that the rebind unbinds it.
      Yes sets the key and unbinds the other action. No changes nothing. Reset of one row can show the same warning.
    - OK saves the keys, and Cancel drops all changes. `keybinds.json` next to `settings.json` holds only the keys
      that differ from the defaults. An empty text means no key. A bad entry is ignored.
    - The menus show the current keys. The keys for the waveform menu act at the mouse pointer, and only while it is
      on the waveform. A held key repeats only undo, redo, the playhead steps and the two volumes.
- **Beat grid:** the tempo and the beat positions of the song.
  - A background task detects the tempo and the beat phase when a song opens. The waveform shows beat and bar ticks. A
    project with a stored grid uses the stored grid.
    - The detection searches 60 to 200 BPM and favors 100 to 180 BPM. A tempo below 100 BPM doubles if onsets also
      fall halfway between the beats, so that a slow kick with hits on the half beats reads at the faster pulse. The
      double must stay at or below 180 BPM.
    - A steady song gets one BPM in steps of 0.1. A finer value counts only if it fits the onsets clearly better.
  - Tempo sections: a song with tempo changes, such as a DJ mix, gets one section per tempo. Each section has its own
    BPM and beat 1, and ends where the next one starts. The first section starts at 0. The time signature is the same
    for all sections.
    - The detection adds a section only if separate tempos fit the onsets at least 1.3 times better than one tempo. A
      section is at least 5 s long. A slow tempo change becomes a row of sections. Beat 1 of a section after the first
      is its first beat, because the detection does not find bars.
    - Snapping, the step keys and the metronome use the section that holds the time. Steps cross the section borders.
    - The BPM field shows the section at the playhead and follows playback. While the field has the focus, it keeps
      its section. The BPM field, Tap and "Beat 1 here" change one section.
    - Edit > Tempo > "Start section at playhead" starts a section there, with beat 1 at the playhead and the same BPM.
      "Delete section at playhead" gives its time to the section before it, or to the next one if it was the first.
      "Use tempo at playhead for the whole song" deletes all other sections.
    - Edit > Tempo > "Restart bar at playhead" is for a bar with dropped or added beats. The beat closest to the
      playhead becomes beat 1. The tempo and the pulse go on, and the bars before that beat stay. Dropped beats leave a
      short bar before the restart. Added beats show as a full bar and a short bar. The item is disabled if that beat
      is already beat 1. "Delete section at playhead" removes a restart.
    - The right-click menu of the waveform has the same four commands for the time under the pointer ("Restart bar
      here", "Start section here" and so on). "Start section here" snaps while Toggle snapping is on.
    - If a time range is selected, the menu also has "Make selection a section". The new section starts at the start
      of the range, with beat 1 there and the BPM of the section that held that time. At the end of the range the old
      grid returns, with its BPM and its bars. Section starts inside the range go away. If the range reaches the song
      end, there is no return.
    - "Start section here" and "Make selection a section" move the playhead to the new section if the song does not
      play, so that the BPM field shows it.
    - The return is a section of its own, so a BPM change before the range does not reach it. If the user deletes the
      section between two parts with the same BPM and beat 1, the two parts become one section again.
    - A bar restart is a section that shares its BPM with the section before it. A BPM change applies to both. The
      detection does not find bar restarts.
    - If a song has more than one section, the waveform shows a line at each section start, with the BPM. A bar restart
      has only the line.
  - A toolbar (ToolStrip), at first under the menu, holds, in groups: Add line and Delete line; the Toggle snapping
    button and the Grid list (Auto, 1/4, 1/8, 1/16, 1/32, 1/64, 1/128 note); the BPM field, Tap and Detect; the two Time
    fields and "Beat 1 here"; the Metronome toggle and its volume slider. Items that do not fit the window go to the
    overflow menu at the end of the toolbar.
  - If the user adds the first line to an empty project with no song, a warning says that no song is loaded and that
    the line starts at 0:00.000. OK adds the line. Cancel adds nothing, and the next first line warns again. After
    OK the warning does not show again for that project; Close song starts a new empty project and shows it again.
  - Toggle snapping is an app setting, not a project setting. The app keeps its state between runs in
    `preferences.json` next to `settings.json`. A change does not mark the project as changed.
  - While Toggle snapping is on and a grid exists, Add line, a click and a selection in the waveform go to the nearest
    grid point at the Grid size. The playhead keys and the transport buttons do not snap.
  - The Grid list sets the snapping step and the grid lines on the waveform. Below 1/4, the waveform draws faint lines
    between the beat lines at the chosen note value. If these lines are closer than 4 pixels, the waveform leaves
    them out until the user zooms in. Projects store the value in beats (1, 0.5, 0.25, 0.125,
    0.0625 or 0.03125). An app version without 1/128 drops the grid of a project that stores it.
  - Auto is the default. With Auto, the grid size follows the waveform zoom. The waveform uses the finest note value
    from 1/4 to 1/128 whose lines are at least 6 pixels apart, and snapping uses the same value. If even 1/4 lines are
    closer, the waveform shows beat lines only and snapping uses 1/4. A fixed entry ignores the zoom. Projects store
    Auto as a division of 0.
  - Tap: each click is one beat. From the second click the BPM follows the average interval of the last 8 clicks.
    A pause over 2 s starts a new count. Beat 1 stays where it was.
  - Detect runs the tempo detection again and replaces the grid with all its sections, also a grid from a project.
  - Time: the time signature, default 4/4, in two number fields: the beats per bar, then the note value after a
    slash. The beats go from 1 to 100, and the note value goes from 1 to 24. A typed value outside the range goes back
    to the old value. The beats set the bar ticks, the Bar step buttons and the metronome accent. A project stores the
    signature; a project without it, or with a value outside the range, opens as 4/4.
  - Metronome: while it is checked, playback adds a click on each beat, higher and louder on beat 1 of a bar. It is
    not stored in the project.
    - The slider next to the toggle sets the click level from 0 % to 100 %. It starts at 50 %, the normal level, and
      100 % is twice that level. The main volume also applies to the clicks.
    - The app saves the level when it closes, as `metronomeVolume` (percent) in `preferences.json`.
    - Two actions in the Keybinds tab change the level by 5 %. They have no default key.
  - A right-click on a row opens a menu with these items:
    - "Insert line before" adds an empty line 10 ms before the first selected line. "Insert line after" adds an
      empty line 10 ms after the last selected line. An `.lrc` file stores hundredths, so the new line keeps its own
      time on export. The text edit of the new line starts at once. The time does not snap to the grid.
    - The new line always sits directly next to the selected line. If a neighbor line has the same time as the selected
      line, the new line also gets that time. This applies to unsynced lines, which are all at 0:00.000. The time stays
      between 0 and the song end.
    - A separator.
    - "Move playhead here" moves the playhead to the time of the clicked line. The lines do not change. Playback goes
      on from there if it runs. With a keybind, or if the keyboard opens the menu, the first selected line counts.
      The item needs an open song.
    - A separator.
    - "Set word timings" opens the window of the clicked line. See "Word timings" below. With a keybind, the first
      selected line counts. The item needs an open song.
    - "Copy word timings" puts the word times of the selected line on the system clipboard, as the text
      `lrc-editor-words:0,-,900`. Each entry is the time in milliseconds from the line start, or `-` for a word
      without a time. An end time of the line comes last, after a semicolon (`;1500`). The item needs one selected
      line, and that line must have word times.
    - "Paste word timings" gives these times to each selected line with the same count of words. White space separates
      the words. The words themselves can differ. The line times and the texts stay, and old word times are replaced.
      The other selected lines do not change, and a status message gives the counts. Paste is disabled if no selected
      line fits. The selection stays, and undo reverts the paste.
    - "Clear word timings" removes the word times of the selected lines. The line times and the text stay.
    - A separator.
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
  - A second toolbar, at first under the waveform, holds the transport, in groups: the Vocals toggle; `|<` and the back
    step buttons; Play/Pause and Stop; the forward step buttons and `>|`; the time display; the Vol slider; the Speed
    slider. The Vocals toggle sits at the left end. The seek, play and step buttons sit in the middle of the toolbar,
    level with the middle of the waveform. The time display and the two sliders sit at the right end. If the window is
    too narrow for both, the buttons move left until they touch the time display. Items that do not fit go to the
    overflow menu at the right end.
  - The transport takes a click while another window is active. The first click activates the window and also runs
    the control, so a click on Play starts playback at once. The upper toolbar keeps the usual Windows behavior.
  - The Vol and Speed sliders are ToolSlider controls, not TrackBar. A TrackBar paints a solid background, and the
    toolbar gradient cannot show through it. ToolSlider draws the system trackbar track and the pentagonal thumb
    (pointing down) on a transparent background. The track is level with the middle of the toolbar text, and the
    thumb is in the vertical middle of the slider. The mouse, the arrow keys, Home, End and the mouse wheel change
    its value.
  - A click or a drag on a slider does not move the keyboard focus. The arrow keys, Home and End keep their action in
    the window. They change a slider only after the Tab key moved the focus to it.
  - The Vol slider has a round thumb. The track to the left of the thumb has the highlight color, so the filled part
    shows the volume level. During a mouse drag, a tooltip above the thumb shows the volume in percent. A step of the
    mouse wheel shows the same tooltip, which closes one second after the last step. All volume sliders do this. The
    app saves the volume when it closes, as `volume` (percent) in `preferences.json`, and the next start uses it. The
    Speed slider keeps the pentagonal thumb and an unfilled track.
  - The Speed slider has four steps: 0.25x, 0.5x, 1x and 2x. A small vertical mark under the track shows each step.
    The pitch stays the same at every speed. The managed SoundTouch.Net library (LGPL-2.1-or-later) stretches the
    audio. At 1x the stretch stage is not in the output chain. A speed change keeps the position and the play state.
    The speed also applies to the vocal preview and the metronome. The speed is a part of the project, so a change
    marks the project as changed, and a save keeps it. A song that opens without a project starts at 1x. The metronome
    clicks go in after the stretch stage, so that SoundTouch does not smear them. Each click plays at the output time
    of its beat, with the same sound at every speed.
  - The transport buttons `< 1/16` and `1/16 >` move the playhead to the previous or next sixteenth-note grid point.
    The buttons `< 1/8` and `1/8 >` move to the previous or next eighth-note grid point.
    The buttons `< 1/4` and `1/4 >` replace the 5 s skip buttons. They move to the previous or next beat.
    The buttons `< Bar` and `Bar >` move to the previous or next bar start. A bar has the beat count of the Time
    field, counted from "Beat 1".
    A step that would go before 0 or after the song end does nothing.
    A step plays a sample of 80 ms from the new position, as a jog does, if the song does not play. The same applies
    to the steps to the previous and next line, and to the steps in the word timings window.
    A back step less than 1 s after the previous step continues from that step's target, so repeated back presses
    during playback keep going back.

- **Word timings (optional):** start times for the words of one line and an end time for the line, set in their own
  modal window.
  - The window has an edit box with the line, a waveform that is zoomed to the line, its own toolbar and its own
    transport. It shows the vocals if the main window shows them.
  - The words that the selection in the edit box touches form one phrase. The caret alone selects nothing. A click or
    a Shift+drag in the waveform sets the start of the phrase. The Start field takes a typed time, and "Set at playhead"
    (F7) takes the playhead and then selects the next word.
  - A phrase has one time, the start of its first word. The other words of the phrase lose their own times. A word
    without a time belongs to the phrase before it.
  - The start of the first word is the start of the line. It always has a time, and a change moves the line.
  - A word start stays at least 10 ms after the timed word before it, and 10 ms before the timed word after it.
  - The line can have an end time, the time when its last word ends. It is optional, also without other word times.
    - "Set end at playhead" (F9) takes the playhead. The End field takes a typed time, and an empty field removes the
      end time. "Clear end" also removes it. "Clear all" removes the end time and the word times.
    - The end time stays at least 10 ms after the last timed word, and inside the song. It can be after the start of
      the next line.
    - The end time does not limit the words. If a word moves past it, the end time moves to 10 ms after that word. If
      the word comes back in the same drag, the end time comes back too.
    - A short mark behind the last word and a dashed line show the end time. Shift+drag of its marker in the waveform
      moves it.
    - The word highlights in the table and in the edit box stop at the end time.
  - During playback, the edit box highlights the word or phrase at the playhead with a tint of the highlight color (45
    %). If that word is also selected, it gets a dark variant of the highlight color. The highlight ends at the end
    time of the line, at the start of the next line, and when playback stops. A line with a time only on its first
    word and without an end time has no such highlight.
  - A bracket marks each phrase below the edit box. A line with right angles goes from the bracket to the time in the
    waveform. Lines do not cross or touch, unless the zoom puts two times on the same pixel. A time outside the view
    has a bracket but no line.
  - A click on a marker in the waveform selects its phrase. Shift+drag of a marker also moves its start. The wheel
    zooms, and Shift+wheel scrolls. A drag with the middle button pans, as in the main window.
  - A drag without Shift always jogs the playhead, as in the main window, also from a marker or with words selected.
  - If no word is selected, a click in the waveform moves the playhead. A right-click always moves it. A click between
    the text and the waveform deselects the words. The window opens with no word selected and with the focus on the
    waveform, so that keys such as Space run their action at once.
  - The transport has the buttons of the main transport, plus Vocals, volume and speed. Start and Stop go to
    the start of the line, and End goes to the start of the next line or to the end of the song. The volume, the speed
    and the vocals are the same as in the main window.
  - The toolbar at the top has a part of the main toolbar: "Toggle snapping", Grid, BPM, Tap, Detect, Time,
    "Beat 1 here", Metronome and the metronome volume. Each control changes the same setting as in the main window, at
    once. A tempo change is its own undo step in the main window. Cancel does not take these changes back.
  - The Detect messages also show in the hint line of the window for five seconds. Enter in a number field applies the
    number and moves the focus to the edit box. It does not close the window.
  - While snapping is on, clicks, Shift+drags and "Set at playhead" go to the nearest grid line. The waveform shows the
    grid, and the Auto grid size follows the zoom of this window. At the same zoom, Auto is one note value finer here
    than in the main window (lines at least 3 pixels apart), but never finer than 1/128. A typed
    time does not snap.
  - Keys act only on this window while it is open. The transport, volume, speed and vocals keys, and the keys of the
    repeated toolbar controls, run the controls of this window. The key of "Snap to playhead" runs "Set at playhead".
    The own actions of the window are in the Keybinds tab as "Word timings". No other key of the main window works.
  - While the edit box, the Start field or the End field has the focus, a key that types or edits text, such as Space,
    stays there. A click in the waveform takes the focus from the edit box.
  - A word that the user deletes in the edit box loses its time. A changed word keeps its time. If the first word goes
    away, the next word starts the line, at its own time if it has one. A new word in front of the first word takes the
    line start, and the old first word loses its time.
  - Undo and Redo (the keys of the main window) act on the words of this window: text changes, and new, moved and
    cleared word times and end times.
    - Text changes with pauses below 2 s form one step. One Shift+drag forms one step.
    - The context menu of the edit box has both commands.
    - A step selects the words whose times it changed, or puts the caret behind the changed text.
    - A number field of the toolbar, and a Start or End field with a typed value, keep the keys for their own text.
    - The history starts with the window and has 200 steps. It does not contain the changes from the toolbar.
  - OK applies the text, the line start and the word times as one undo step of the main window. Cancel applies nothing.
  - The table does not edit the text of a line with word times. F2 on the text cell opens the word timings window for
    that line, if a song is open. A double-click or a typed character shows a status message, which names F2 and the
    menu. The text of such a line is italic and has a dark highlight color on the usual background. The time of the
    line stays editable, and the words move with it.
  - Word times are offsets from the line start. A move, a copy or a time guess of the line keeps them. "Clear timing"
    and "Reset line timing" remove them.
  - Copy and paste keeps them.
  - "Export enhanced .lrc" and "Save synced lyrics to song tags" write the word times of each line that has
    them. Lines without word times look as before. The export is disabled if no line has word times. Its save dialog
    proposes the song name with `.elrc`, and `.lrc` is the second file type. An `.elrc` file has milliseconds in the
    line times and the word times (`[mm:ss.fff]`), and an `.lrc` file has centiseconds.
  - "Export .lrc" writes only the line times, so that players without support for word times show clean text.
    - LRC text, also in `LYRICS`, has a mark in front of each timed word (the enhanced LRC format), for example
      `[00:12.00]<00:12.00>Strangers in <00:12.90>the night<00:14.10>`. The mark behind the last word is the end time.
      Such a line never shares its row with an equal line.
    - A `SYLT` frame has one entry for each timed word or phrase. A newline is in front of the first word of a line. An
      end time is an entry without text.
    - Unsynced lyrics have no marks.
  - Import .lrc also opens `.elrc` files. The import, the lyrics tags and the clipboard read the same marks. A mark
    after the last word is the end time of the line. A mark inside a word is ignored, and so is a time that does not
    ascend. The line time stays, also if the first mark has another time.
  - "Keep times" in the Unsynced lyrics window follows the same rule as the edit box for a changed text.

## Data formats

`.lyricproj` version 1 is gzip-compressed JSON. Version 2 is a gzip-compressed tar archive. Load also accepts a file
without gzip compression (no `1F 8B` signature).
An optional `beatGrid` object stores `bpm`, `offsetMs`, `division`, `beatsPerBar` and `beatUnit`. An
optional `sections` list in it stores `startMs`, `bpm` and `offsetMs` of the second and later tempo sections, and
`restartsBar` for a bar restart. An app version without tempo sections reads only the first one.
A bad value drops the whole object. A `snap` key from an older file is ignored.
An optional `speed` number stores the playback speed. A file without it, or with a value that is not a step of the
Speed slider, opens at 1x.
An optional `decoder` text, `ffmpeg` or `windows`, names the decoder that the times fit. See "Decoders".
A line can have a `wordOffsets` list with one entry for each word. An entry is the start in ms from the line start, or
`null` for a word without its own time. The first entry is 0. A list that does not fit the text is ignored.
An optional `wordsEnd` number stores the end of the last word in ms from the line start. An app version without end
times ignores it.

```json
{
  "version": 1,
  "song": { "relativePath": "..\\music\\a.flac", "absolutePath": "D:\\music\\a.flac" },
  "tags": { "ti": "Title", "ar": "Artist" },
  "lines": [ { "timeMs": 12400, "text": "first line" } ]
}
```

- The app resolves the song by relative path first, then by absolute path. If both fail, it asks the user to locate
  the file. A network path (`\\host\share`) counts only if the project is on the same share, because a project from
  another person could name a foreign server.
- A save writes a temporary file next to the project and then replaces the project. A failed save leaves the old file
  as it was.
- Version 2, written while one of the Embed items is checked, is a tar archive with these entries in order:
  - `project.json`: the project JSON, always the first entry, so that a reader learns the layout first.
  - `<song name>.wav`: the song as PCM, or `<file name>` with the bytes of the song file. See "Embed song". A song
    with the name of another entry gets the prefix `song-`. Older files have the song in a `song/` folder, and the
    app still opens them.
  - `vocals.wav`: the extracted vocals as a 16-bit mono PCM WAV file at 16 kHz.
  - `karaoke.wav`: the song without vocals as a 16-bit stereo PCM WAV file at 44.1 kHz. An app version without karaoke
    ignores it.
- The JSON of version 2 names the entries. A version 2 file with a missing entry, a first entry other than
  `project.json`, a vocal file that is not 16-bit mono PCM, or a karaoke file that is not 16-bit stereo PCM does
  not open. A tar archive with version 1 JSON, or
  version 2 JSON outside a tar archive, does not open either.

```json
{
  "version": 2,
  "embeddedSong": { "fileName": "a.wav", "entry": "a.wav" },
  "embeddedVocals": { "entry": "vocals.wav" },
  "embeddedKaraoke": { "entry": "karaoke.wav" }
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
