# Lyric Align Design

## Intent

Timing every line by hand starts with a slow first pass: play the song and press Add at each line. Many songs already
carry plain (unsynced) lyrics in their tags, and other lyrics are easy to paste. This feature turns plain lyrics into
table lines and guesses a time for each line, so that the user only corrects times. Accuracy is the point. The user
turned down a rough spread of lines over the song.

## Goals

- When a song opens without a project and the table is empty, read the unsynced lyrics from the song tags. Fill the
  table and guess the times.
- An "Unsynced Lyrics..." button opens a free-form text box. Its text becomes table lines, with guessed times.
- The guess follows the sung words. Most lines should land within about half a second of the true start.

## Non-goals

- Word-level (enhanced LRC) timing. The editor stays line-level.
- Sidecar `.txt` lyrics files next to the song. Only the tags of the song file are read.
- Writing lyrics back into the song tags.
- A GPU build of the speech recognizer.

## Anti-goals

- A guess that silently overwrites lines that the user edited while it ran.
- A model download that starts without the user's consent, or that blocks the window.
- Text that Whisper invents over instrumental parts showing up as lyric lines. The lyric text always comes from the
  user or the tags, never from the transcript.

## Approaches

- **A. Vocal detection on the extracted vocals.** A vocal-activity curve gives phrase starts. Lines are fitted to the
  starts by expected length. No new library and fast, but it does not know which words are sung. Snare, synths and
  reverb add false starts, and one wrong start shifts the following lines. Rejected.
- **B. Whisper alignment on the extracted vocals (chosen by the user).** Whisper.net (whisper.cpp) aligns the known
  lyrics with the vocals and gives word times. Whisper aligns. It does not transcribe. The lyric text always comes
  from the user or the tags (decided by the user). Accurate, at the cost of a NuGet dependency, a model download and
  15-60 s of CPU time per song.
- **C. Both, with vocal detection as an instant offline guess.** Two methods to build and test. Rejected.

## Vocal extraction (stereo invert, decided by the user)

- Vocals are usually mixed to the center. Mid is (L + R) / 2 and side is (L - R) / 2. The side holds roughly the mix
  without the center vocals.
- Left and right are resampled to 16 kHz first. Then a short-time Fourier transform (STFT) of mid and side runs with
  frame 1024 samples, hop 256 (64 ms and 16 ms), Hann window.
- For each bin, the vocal magnitude is max(0, |mid| - |side|). The phase of mid is kept.
- An inverse STFT with overlap-add gives the vocal signal. A high-pass at 120 Hz removes most kick and bass.
- If the side RMS is below 1 % of the mid RMS (mono or near-mono), the subtraction is skipped and mid is used.

## Text rules

- Each non-blank row of the text is one lyric line, trimmed.
- Blank rows are skipped. They mark verse breaks only for the reader.
- A row that is only a bracketed label, such as `[Chorus]` or `[Verse 2]`, is skipped. LRC header tags
  (`[ar:...]`, `[ti:...]`) are not labels.
- If any row starts with an LRC timestamp (`[mm:ss.xx]`), the whole text goes through the existing `.lrc` import
  rules. No guess runs.

## Alignment

Whisper only aligns the known lyrics with the audio. Its output gives times, never text.

Whisper.net 1.9.6 has no forced decoding (teacher forcing) of a given text. Its native interface binds only the full
recognition call, and whisper.cpp does not expose the cross-attention weights that forced alignment needs. A native
shim on whisper.cpp could add it, at the cost of a C++ build. This design uses prompted recognition instead:

- Whisper recognizes the vocals with the lyrics as its initial prompt, which biases it toward the known words.
- The recognized words serve only as time anchors. Each anchor is matched to a lyric word by the rules below.
  Recognized words that do not match are dropped.
- Word times come from DTW (dynamic time warping) token timestamps, which are more exact than the plain token times.

### Whisper.net facts (checked 2026-12-25)

- Packages: `Whisper.net` and `Whisper.net.Runtime` 1.9.6, which target `net11.0`. The runtime needs a CPU with AVX2.
  `Whisper.net.Runtime.NoAvx` adds a fallback for older CPUs. Windows needs the VC++ 2022 x64 redistributable.
- Input: `ProcessAsync(float[] samples, CancellationToken)`, 16 kHz mono in [-1, 1]. It returns
  `IAsyncEnumerable<SegmentData>`.
- DTW: `WhisperFactory.FromPath(path, new WhisperFactoryOptions { UseDtwTimeStamps = true,
  HeadsPreset = WhisperAlignmentHeadsPreset.Small })` with `WithTokenTimestamps()` on the builder.
  `WhisperToken.DtwTimestamp` is in centiseconds.
- Words: a token whose text starts with a space starts a new word. Tokens whose text starts with `[_` are special and
  are dropped.
- Prompt: `WithPrompt(string)` with `WithCarryInitialPrompt(true)`. whisper.cpp keeps at most 224 prompt tokens.
  Longer lyrics are cut to the first 224 tokens.
- Settings against invented text: `WithNoContext()`, `WithTemperature(0f)`, `WithNoSpeechThreshold(...)`.
- Language: `WithLanguage("auto")`.
- Progress: `WithProgressHandler(int percent)`.
- Model download: `WhisperGgmlDownloader` returns a `Stream` with no progress. The app copies the stream itself and
  reports progress from the content length. The URL host is `huggingface.co`.

### Word matching

- Normalize words on both sides: lowercase, strip punctuation and apostrophes, fold accents.
- Align the lyric word list with the transcript word list by global sequence alignment (Needleman-Wunsch). Two words
  match if they are equal, or if both have 4 or more letters and an edit distance of 1.
- A line takes the start time of its first matched word.
- A line with no matched word takes a time between its neighbors, in proportion to their word counts.
- Lines before the first matched line or after the last one are placed at the mean seconds-per-word rate of the matched
  lines, clamped to [0, song length].
- Times are made non-decreasing in line order.
- Guessed times are not snapped to the beat grid. The user can run Quantize.

## Behavior

- **Open a song (no project):** if the table is empty and the tags hold unsynced lyrics, the table fills with the
  lines. Each line starts at 0:00.00 until the guess ends. Then the guess starts in the background, as for the button.
  If the tag text holds LRC timestamps, the text goes through the `.lrc` import rules instead.
- **Open a project:** never reads tag lyrics and never guesses.
- **Unsynced Lyrics... button:** in the edit row, after Quantize. It opens a resizable dialog with a multi-line text
  box.
  - The box starts with the text of the current lines, one per row. If the table is empty, it starts with the tag
    lyrics.
  - **Replace and align** replaces all lines with the text and starts the guess. If the table has lines, it asks first.
  - **Keep times** is enabled when the text has the same number of lines as the table. It changes only the text.
  - **Cancel** closes the dialog with no change.
- **Model download:** the first guess asks before it downloads the model. The question names the size and the source
  (Hugging Face). No starts nothing. The download shows progress and can be canceled.
- **Progress:** a status bar at the bottom of the window shows "Aligning lyrics..." with a progress bar and a Cancel
  link. The window stays usable while the guess runs.
- **Edits during a guess:** the guess applies its times only if the lines did not change since it started. Otherwise
  the status bar shows "Lyrics changed while aligning. Times not applied." with an "Align again" link.
- **Result:** the status bar shows "Times guessed for N of M lines. Check each line." Lines with no matched word are
  listed in the same message by count. The project counts as changed.
- **Failure:** if the model cannot load or Whisper fails, the status bar shows the error. The lines keep their times.

## Calls made by the designer

- Model: multilingual `small`, quantized `q5_1` (190.1 MB). Language is detected automatically.
- Models are stored in `%LOCALAPPDATA%\LrcEditor\models`.
- Placeholder time 0:00.00 for lines that wait for a guess.
- No beat snap of guessed times.
- A status bar holds progress and results, so that no dialog interrupts playback.

## Left to the builder

- Threshold values for the settings against invented text.
- Class names and the split between `LrcEditor.Core` and the app. Core holds the vocal extraction, the text rules and
  the word matching, with unit tests. The Whisper call sits behind an interface, so that tests use a fake transcript.
- Status bar wording beyond the messages above.
