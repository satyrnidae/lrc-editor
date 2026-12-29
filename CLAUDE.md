# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project

Hyperion LRC Editor is a C# WinForms tool for Windows. It adds timestamps to song lyrics and exports `.lrc` files for
Plexamp. The code and the data folder have the name `LrcEditor`.
The target is `net11.0-windows` (.NET 11 SDK, preview). The repository has no linter or `.editorconfig`.
`LrcEditor.slnx.DotSettings` holds the ReSharper naming rule for local constants.

## Commands

```bash
dotnet build LrcEditor.slnx
dotnet run --project src/LrcEditor            # optional argument after --: a song path
dotnet test LrcEditor.slnx
dotnet test LrcEditor.slnx --filter "FullyQualifiedName~QuantizerTests"               # one class
dotnet test LrcEditor.slnx --filter "FullyQualifiedName~QuantizerTests.<MethodName>"  # one test
```

A running app or debugger locks the DLLs in `bin/`, and the build fails with `MSB3027`. Do not stop the process.
Add `--artifacts-path <temp dir>` to build and test into a separate folder. After a failed build, `--no-build`
runs old binaries.

`PlaybackControllerTests` plays silent WAV files and needs an audio output device.

## Architecture

Three projects:

- `src/LrcEditor.Core`: logic without UI. It holds the lyric model, the file formats, the beat grid, the waveform
  math, and the speech pipeline.
- `src/LrcEditor`: the WinForms UI, plus `PlaybackController` for NAudio output.
- `tests/LrcEditor.Core.Tests`: xUnit tests. The project references both source projects, so it also tests
  `PlaybackController`.

Put new logic in Core as a pure type, and keep the UI code thin. `WaveformView`, `SliderGeometry`, `GridStepper` and
`TapTempo` are examples of this split.

### Document and UI

- `LyricDocument` is the only owner of the lines and the tags. It keeps the lines sorted by time.
- `TempoMap` is the beat grid of a song: an immutable list of tempo sections. `BeatGrid` is the grid of one tempo.
  Both implement `IBeatGrid`.
- `LyricLine` is an immutable record. An edit replaces the record. Background jobs find changes by reference equality
  on a snapshot of the lines (`MainForm.ApplyTimings`, `LyricDocument.ApplyAlignment`).
- `MainForm` holds the application state and connects all parts. `LyricDocument.Changed` marks the project dirty and
  queues one table rebuild through `BeginInvoke`. A 30 ms timer moves the playhead and the row highlight.
- Each background job (peaks, beat detection, vocal extraction, alignment, model download) has its own
  `CancellationTokenSource`. After an `await`, the job verifies that its token source is still current before it
  applies a result.

### Playback

`PlaybackController` builds this chain: stream, SoundTouch tempo stage (only if the speed is not 1),
metronome, `WaveOut`.

- The stream is first the decoder. It changes to an exact in-memory PCM copy when the waveform read ends, because
  decoder seeks in compressed files are not exact.
- A preview (vocals or karaoke, `PreviewJob`) replaces the stream.
- A speed or stream change builds a new output and keeps the position and the play state.

### Speech pipeline

`LyricAligner` is the entry point for both Whisper actions:

1. `VocalExtractor` splits the song into vocals and mix (16 kHz mono).
2. `WhisperRecognizer` (behind `IWordRecognizer`) returns words with times.
3. "Generate timings" uses `TranscriptMerge`, then `WordAligner`, to match the words to the known lyrics.
4. "Generate lyrics" uses `LyricTranscript` to build lines from the vocal words alone.

`ModelStore` downloads the model to the local application data folder. `AppSettings` can override the model.

### Files

`ProjectFile` reads and writes `.lyricproj`. Version 1 is gzip JSON and refers to the song by path. Version 2 is a
gzip tar archive with `project.json` as the first entry, then the song (PCM WAV if FFmpeg is present) and the
vocals and the karaoke audio as WAV. `LrcFormat`
handles `.lrc` import and export.

## Background jobs

Start synchronous background work with `BackgroundWork.Run`, not `Task.Run`. A canceled job then ends without an
exception that a debugger reports as unhandled.

## Design documents

`docs/design.md` defines the behavior, the goals and the anti-goals. Read the related section before a behavior
change, and update it with the change. The tool must not change the song file, except for its lyrics tags through the
two File commands (`LyricTagWriter`). Import must not silently drop or move lines.

`docs/superpowers/specs` and `docs/superpowers/plans` hold the feature designs. Git ignores both folders.

## Code conventions

- A source file starts with a comment that describes it, above the `using` lines.
- Constants use `UPPER_SNAKE_CASE`.
