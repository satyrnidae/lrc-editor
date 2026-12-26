# Lyric Align Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or
> superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn plain lyrics (from the song tags or a text dialog) into table lines and guess each line's time with
Whisper alignment on the extracted vocals.

**Architecture:** Core gets pure, tested parts: the text rules (`LyricText`), tag lyrics (`SongTags.ReadLyrics`),
vocal extraction (`VocalExtractor`), word matching (`WordAligner`), token-to-word joining (`WhisperWords`), the model
file store (`ModelStore`) and the orchestration (`LyricAligner`). The Whisper call sits behind `IWordRecognizer`; the
real `WhisperRecognizer` lives in Core but has no automated test. The app adds a status bar, the "Unsynced Lyrics..."
dialog, tag lyrics on song open and the background run.

**Tech Stack:** C#, WinForms, NAudio 3.4.0 (`FastFourierTransform`, `WdlResamplingSampleProvider`), Whisper.net 1.9.6,
xUnit.

**Spec:** `docs/superpowers/specs/2026-12-25-lyric-align-design.md`

## Global Constraints

- Target `net11.0-windows`. New packages, all in `LrcEditor.Core`: `Whisper.net` 1.9.6, `Whisper.net.Runtime` 1.9.6,
  `Whisper.net.Runtime.NoAvx` 1.9.6.
- Whisper only aligns. No text from Whisper reaches the document. Lyric text comes from the user or the tags.
- Model: multilingual small, q5_1, URL `https://huggingface.co/sandrohanea/whisper.net/resolve/v5/q5_1/ggml-small.bin`,
  stored as `%LOCALAPPDATA%\LrcEditor\models\ggml-small-q5_1.bin`. Size 190.1 MB.
- Whisper input: 16 kHz mono float in [-1, 1].
- Prompt: the lyric lines joined by spaces, cut to the first 150 words (a safe margin under the 224-token limit).
- Guessed times are not snapped to the beat grid.
- Comment lines stay within 120 characters. A file description comment goes before the `using` lines.
- The folder is not a git repository. The plan has no commit steps.
- Build and test with `--artifacts-path C:\Users\maskr\AppData\Local\Temp\claude\s\991002748572\scratchpad\artifacts`.
- Test command (TEST): `dotnet test C:\Users\maskr\sandbox\lrc-editor\LrcEditor.slnx --artifacts-path <path above>`
- Build command (BUILD): `dotnet build C:\Users\maskr\sandbox\lrc-editor\LrcEditor.slnx -warnaserror
  --artifacts-path <path above>`

## Plan rulings against the spec

- Vocal extraction resamples left and right to 16 kHz first, then runs the STFT at 16 kHz with frame 1024 and hop 256
  (64 ms and 16 ms). The spec's 2048/512 at the source rate gives about the same resolution at 44.1 kHz. Resampling
  first cuts memory and work by about 3x. The high-pass zeroes the bins below 120 Hz.

## Review Focus

- Lyrics where no word matches (wrong song, instrumental). Expected: lines spread over the song by word count, status
  says 0 of N matched. No exception.
- Lyrics in a script without spaces (Chinese, Japanese). Expected: each CJK character counts as one word on both sides,
  so matching still works.
- A repeated chorus. Expected: each repeat matches its own sung occurrence, in order (sequence alignment, not lookup).
- A canceled or failed download. Expected: no partial model file remains under the final name.
- Lines edited while a guess runs. Expected: times are not applied, status offers "Align again".

---

### Task 1: Text rules and tag lyrics

**Files:**
- Create: `src/LrcEditor.Core/LyricText.cs`
- Modify: `src/LrcEditor.Core/SongTags.cs`
- Test: `tests/LrcEditor.Core.Tests/LyricTextTests.cs`

**Interfaces:**
- Produces:
  - `public static class LyricText`
    - `bool HasTimestamps(string text)`: true if any line starts with `[mm:ss` or `[mm:ss.xx]` (regex
      `^\s*\[\d+:\d{2}(\.\d{1,3})?\]`, multiline).
    - `IReadOnlyList<string> Lines(string text)`: trimmed non-blank lines; lines that are only a bracketed label are
      skipped. A label matches `^\[[^\]]*\]$`. LRC header tags such as `[ar:x]` match too, so plain text never turns
      them into lines.
    - `string ToText(IEnumerable<string> lines)`: lines joined by `Environment.NewLine`.
  - `SongTags.ReadLyrics(string songPath)`: returns `string?`, TagLib `file.Tag.Lyrics`, null when empty or
    unreadable (same exceptions as `Read`).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Lines_TrimsAndSkipsBlank() =>
    Assert.Equal(["a b", "c"], LyricText.Lines("  a b \r\n\r\n c\n"));
[Fact] public void Lines_SkipsSectionLabels() =>
    Assert.Equal(["x", "y"], LyricText.Lines("[Chorus]\nx\n[Verse 2]\ny"));
[Fact] public void Lines_SkipsHeaderTags() => Assert.Equal(["x"], LyricText.Lines("[ar:Someone]\nx"));
[Fact] public void Lines_KeepsBracketsInsideText() =>
    Assert.Equal(["[oh] yeah"], LyricText.Lines("[oh] yeah"));
[Fact] public void HasTimestamps_Lrc() => Assert.True(LyricText.HasTimestamps("x\n[00:12.34]line"));
[Fact] public void HasTimestamps_Plain() => Assert.False(LyricText.HasTimestamps("[Chorus]\nline"));
[Fact] public void ReadLyrics_MissingFile_Null() => Assert.Null(SongTags.ReadLyrics("C:\\nope\\none.mp3"));
```

- [ ] **Step 2: Run TEST.** Expected: compile errors for `LyricText` and `ReadLyrics`.
- [ ] **Step 3: Implement** `LyricText` and `SongTags.ReadLyrics`. Missing file: TagLib throws `FileNotFoundException`,
  which is an `IOException`, so the existing catch list covers it.
- [ ] **Step 4: Run TEST.** Expected: all pass.

### Task 2: Word matching

**Files:**
- Create: `src/LrcEditor.Core/WordAligner.cs`
- Test: `tests/LrcEditor.Core.Tests/WordAlignerTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record TimedWord(string Text, long StartMs)`
  - `public sealed record LineTiming(long TimeMs, bool Matched)`
  - `public static class WordAligner`
    - `IReadOnlyList<string> Words(string text)`: normalized words. Lowercase (invariant), accents folded (FormD, drop
      `NonSpacingMark`), apostrophes removed, other punctuation as a separator. Each CJK Unified Ideograph, Hiragana or
      Katakana character is its own word.
    - `IReadOnlyList<LineTiming> Align(IReadOnlyList<string> lines, IReadOnlyList<TimedWord> heard, long durationMs)`

- Algorithm (spec "Word matching"):
  - Lyric words carry their line index. Heard words are normalized with `Words` (one heard token may give several
    words; all take its start).
  - Needleman-Wunsch: match +2, mismatch -1, gap -1. Two words match if equal, or both have 4 or more letters and
    Levenshtein distance 1. Only matched pairs (not mismatched pairs) count as anchors.
  - A line's time is the start of its first anchored word. Matched = true.
  - Unmatched lines between two matched lines: interpolate by cumulative word count.
  - Unmatched lines before the first or after the last matched line: mean milliseconds per word of the matched span
    (first to last anchor). With fewer than 2 anchors, or a span of 0 ms, the rate is `durationMs / total words`.
  - No anchors at all: line i starts at `durationMs * wordsBefore(i) / totalWords`.
  - Clamp to [0, durationMs], then make non-decreasing.

- [ ] **Step 1: Write the failing tests**

```csharp
static TimedWord W(string t, long ms) => new(t, ms);

[Fact] public void Words_Normalizes() =>
    Assert.Equal(["dont", "cafe", "stop"], WordAligner.Words("Don't café, STOP!"));
[Fact] public void Words_SplitsCjk() => Assert.Equal(["我", "爱", "你"], WordAligner.Words("我爱你"));

[Fact] public void Align_ExactWords_LineStarts()
{
    var r = WordAligner.Align(["hello there", "general kenobi"],
        [W("hello", 1000), W("there", 1400), W("general", 3000), W("kenobi", 3500)], 10000);
    Assert.Equal([new LineTiming(1000, true), new LineTiming(3000, true)], r);
}

[Fact] public void Align_OneLetterTypo_Matches() =>
    Assert.Equal(2000, WordAligner.Align(["running home"], [W("runnin", 2000), W("home", 2500)], 9000)[0].TimeMs);

[Fact] public void Align_ExtraHeardWords_Ignored() =>
    Assert.Equal(5000, WordAligner.Align(["the end"], [W("uh", 1000), W("yeah", 2000), W("the", 5000),
        W("end", 5300)], 9000)[0].TimeMs);

[Fact] public void Align_RepeatedChorus_InOrder()
{
    var r = WordAligner.Align(["la la", "verse", "la la"],
        [W("la", 1000), W("la", 1200), W("verse", 2000), W("la", 3000), W("la", 3200)], 9000);
    Assert.Equal([1000L, 2000, 3000], r.Select(t => t.TimeMs));
}

[Fact] public void Align_UnmatchedMiddle_Interpolates()
{
    // Lines of 1 word each: 1000, ?, 3000 -> 2000.
    var r = WordAligner.Align(["a1", "zzz", "c3"], [W("a1", 1000), W("c3", 3000)], 9000);
    Assert.Equal(new LineTiming(2000, false), r[1]);
}

[Fact] public void Align_UnmatchedEdges_UseMatchedRate()
{
    // Anchors: "bb" at 2000, "cc" at 3000 -> 1000 ms per word. "aa" before -> 1000; "dd" after -> 4000.
    var r = WordAligner.Align(["aa", "bb", "cc", "dd"], [W("bb", 2000), W("cc", 3000)], 9000);
    Assert.Equal([1000L, 2000, 3000, 4000], r.Select(t => t.TimeMs));
}

[Fact] public void Align_NoAnchors_SpreadsByWords()
{
    var r = WordAligner.Align(["one two", "three", "four"], [], 8000);
    Assert.Equal([0L, 4000, 6000], r.Select(t => t.TimeMs));
    Assert.All(r, t => Assert.False(t.Matched));
}

[Fact] public void Align_ClampsAndOrders()
{
    var r = WordAligner.Align(["aa", "bb", "cc"], [W("bb", 100), W("cc", 50)], 9000);
    Assert.True(r[0].TimeMs >= 0 && r[0].TimeMs <= r[1].TimeMs && r[1].TimeMs <= r[2].TimeMs);
}
```

- [ ] **Step 2: Run TEST.** Expected: compile errors.
- [ ] **Step 3: Implement** `WordAligner`.
- [ ] **Step 4: Run TEST.** Expected: all pass.

### Task 3: Vocal extraction

**Files:**
- Create: `src/LrcEditor.Core/VocalExtractor.cs`
- Test: `tests/LrcEditor.Core.Tests/VocalExtractorTests.cs`

**Interfaces:**
- Consumes: `ArraySampleProvider(float[] data, int channels, int rate)` test helper (exists in
  `PeakCalculatorTests.cs`).
- Produces: `public static class VocalExtractor`
  - `const int OutputRate = 16000`
  - `float[] Extract(ISampleProvider source, IProgress<double>? progress, CancellationToken ct)`
- Steps:
  - Resample the source to 16 kHz with `WdlResamplingSampleProvider` (keep channels). Mono source: return the resampled
    signal, clamped to [-1, 1].
  - Stereo or more: channel 0 is L, channel 1 is R, others are ignored. Mid = (L + R) / 2, side = (L - R) / 2.
  - If RMS(side) < 0.01 * RMS(mid): return mid.
  - STFT frame 1024, hop 256, periodic Hann. Per bin: magnitude max(0, |M| - |S|), phase of M. Bins below 120 Hz
    (k < 8) are zero. Inverse FFT, overlap-add with the same window, divide by the summed squared window.
  - Report progress from 0 to 1 over the frames. Check `ct` once per frame.

- [ ] **Step 1: Write the failing tests**

```csharp
const int Rate = 44100;

static float[] Stereo(int seconds, Func<double, (double L, double R)> f)
{
    var data = new float[seconds * Rate * 2];
    for (var i = 0; i < seconds * Rate; i++)
    {
        var (l, r) = f((double)i / Rate);
        data[2 * i] = (float)l;
        data[2 * i + 1] = (float)r;
    }
    return data;
}

static double ToneLevel(float[] x, double hz, int rate = VocalExtractor.OutputRate)
{
    // Goertzel power over the middle half, normalized by length.
    int from = x.Length / 4, to = 3 * x.Length / 4;
    double w = 2 * Math.PI * hz / rate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
    for (var i = from; i < to; i++) { var s0 = x[i] + c * s1 - s2; s2 = s1; s1 = s0; }
    return Math.Sqrt(s1 * s1 + s2 * s2 - c * s1 * s2) / (to - from);
}

[Fact]
public void Extract_KeepsCenterRemovesHardPanned()
{
    // Center 440 Hz in both channels; 3000 Hz only in the left channel.
    var data = Stereo(3, t => (0.3 * Math.Sin(2 * Math.PI * 440 * t) + 0.3 * Math.Sin(2 * Math.PI * 3000 * t),
        0.3 * Math.Sin(2 * Math.PI * 440 * t)));
    var v = VocalExtractor.Extract(new ArraySampleProvider(data, 2, Rate), null, CancellationToken.None);
    Assert.InRange(v.Length, 3 * 16000 - 512, 3 * 16000 + 512);
    Assert.True(ToneLevel(v, 3000) < 0.1 * ToneLevel(v, 440));
}

[Fact]
public void Extract_RemovesBelow120Hz()
{
    var data = Stereo(3, t => (0.3 * Math.Sin(2 * Math.PI * 60 * t) + 0.3 * Math.Sin(2 * Math.PI * 1000 * t),
        0.3 * Math.Sin(2 * Math.PI * 1000 * t) + 0.3 * Math.Sin(2 * Math.PI * 60 * t) + 0.001 * Math.Sin(t * 7777)));
    var v = VocalExtractor.Extract(new ArraySampleProvider(data, 2, Rate), null, CancellationToken.None);
    Assert.True(ToneLevel(v, 60) < 0.1 * ToneLevel(v, 1000));
}

[Fact]
public void Extract_IdenticalChannels_PassesMid()
{
    var data = Stereo(2, t => (0.5 * Math.Sin(2 * Math.PI * 500 * t), 0.5 * Math.Sin(2 * Math.PI * 500 * t)));
    var v = VocalExtractor.Extract(new ArraySampleProvider(data, 2, Rate), null, CancellationToken.None);
    Assert.InRange(ToneLevel(v, 500), 0.2, 0.3);   // amplitude 0.5 sine -> Goertzel level about 0.25
}

[Fact]
public void Extract_Mono_Resamples()
{
    var mono = new float[Rate * 2];
    var v = VocalExtractor.Extract(new ArraySampleProvider(mono, 1, Rate), null, CancellationToken.None);
    Assert.InRange(v.Length, 32000 - 512, 32000 + 512);
}

[Fact]
public void Extract_Canceled_Throws() =>
    Assert.ThrowsAny<OperationCanceledException>(() => VocalExtractor.Extract(
        new ArraySampleProvider(new float[Rate * 4], 2, Rate), null, new CancellationToken(true)));
```

- [ ] **Step 2: Run TEST.** Expected: compile errors.
- [ ] **Step 3: Implement** `VocalExtractor`. The identical-channel test takes the mid path, so the 0.2-0.3 range
  checks the resampler gain. If the Goertzel scale differs, fix the expected range from a printed value once, and
  ledger it.
- [ ] **Step 4: Run TEST.** Expected: all pass.

### Task 4: Whisper words, model store, recognizer and orchestration

**Files:**
- Modify: `src/LrcEditor.Core/LrcEditor.Core.csproj` (three packages)
- Create: `src/LrcEditor.Core/WhisperWords.cs`, `src/LrcEditor.Core/ModelStore.cs`,
  `src/LrcEditor.Core/WhisperRecognizer.cs`, `src/LrcEditor.Core/LyricAligner.cs`
- Test: `tests/LrcEditor.Core.Tests/WhisperWordsTests.cs`, `ModelStoreTests.cs`, `LyricAlignerTests.cs`

**Interfaces:**
- Consumes: `VocalExtractor.Extract`, `WordAligner.Align`, `TimedWord`, `LineTiming`, `AudioReader.Open`.
- Produces:
  - `public static class WhisperWords`
    - `IReadOnlyList<TimedWord> Join(IEnumerable<(string Text, long Centiseconds)> tokens)`: drop tokens whose text
      starts with `[_`; a token whose text starts with a space starts a new word; other tokens append to the current
      word. Word time = first token time * 10. Trim word text; drop empty words.
  - `public sealed class ModelStore(string directory, HttpClient http)`
    - `static string DefaultDirectory` = `%LOCALAPPDATA%\LrcEditor\models`
    - `const string FileName = "ggml-small-q5_1.bin"`, `const string Url = <URL in Global Constraints>`,
      `const long ApproxBytes = 190_100_000`
    - `string ModelPath`, `bool Exists`
    - `Task DownloadAsync(IProgress<double>? progress, CancellationToken ct)`: GET with
      `HttpCompletionOption.ResponseHeadersRead`, copy to `FileName + ".part"` in 81920-byte chunks, report
      bytes / Content-Length (or / ApproxBytes if missing), then `File.Move(part, ModelPath, overwrite: true)`.
      On any exception or cancel, delete the `.part` file and rethrow.
  - `public interface IWordRecognizer`
    - `Task<IReadOnlyList<TimedWord>> RecognizeAsync(float[] samples16k, string prompt, IProgress<double>? progress,
      CancellationToken ct)`
  - `public sealed class WhisperRecognizer(string modelPath) : IWordRecognizer`
    - `WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions { UseDtwTimeStamps = true,
      HeadsPreset = WhisperAlignmentHeadsPreset.Small })`
    - Builder: `WithLanguage("auto")`, `WithTokenTimestamps()`, `WithPrompt(prompt)`, `WithCarryInitialPrompt(true)`,
      `WithNoContext()`, `WithTemperature(0f)`, `WithProgressHandler(p => progress?.Report(p / 100.0))`.
    - Collect every segment's tokens as `(token.Text ?? "", token.DtwTimestamp)` and pass them to `WhisperWords.Join`.
      If `DtwTimestamp` is negative, use `token.Start`.
  - `public static class LyricAligner`
    - `string Prompt(IReadOnlyList<string> lines)`: lines joined by spaces, cut to the first 150 whitespace words.
    - `Task<IReadOnlyList<LineTiming>> AlignAsync(string songPath, IReadOnlyList<string> lines,
      IWordRecognizer recognizer, IProgress<(string Stage, double Fraction)>? progress, CancellationToken ct)`:
      opens the song with `AudioReader`, reports stage "Extracting vocals" then "Aligning", runs `Extract` on a
      background thread (`Task.Run`), calls the recognizer, then `WordAligner.Align` with the song duration in ms.

- [ ] **Step 1: Add the packages** and run BUILD. Expected: succeeds. If `Whisper.net` 1.9.6 does not restore for
  `net11.0-windows`, stop and ledger the error before any other step.
- [ ] **Step 2: Write the failing tests**

```csharp
// WhisperWordsTests
[Fact] public void Join_SplitsOnLeadingSpace() =>
    Assert.Equal([new TimedWord("hello", 1000), new TimedWord("world", 1500)],
        WhisperWords.Join([("[_BEG_]", 0), (" hel", 100), ("lo", 120), (" world", 150), ("[_TT_50]", 150)]));
[Fact] public void Join_FirstTokenWithoutSpace_StartsWord() =>
    Assert.Equal("ab", WhisperWords.Join([("a", 10), ("b", 20)]).Single().Text);

// ModelStoreTests (fake HttpMessageHandler returning a byte array; temp directory per test)
[Fact] public async Task Download_WritesModelAndReportsProgress() { /* 1000 bytes, Content-Length set; Exists true,
    file length 1000, last progress 1.0, no .part file */ }
[Fact] public async Task Download_Canceled_LeavesNoFiles() { /* handler stream throws OperationCanceledException
    after 500 bytes; Exists false; no .part file */ }
[Fact] public async Task Download_HttpError_LeavesNoFiles() { /* 404; HttpRequestException; no files */ }

// LyricAlignerTests (fake recognizer; song = a temp WAV written with NAudio WaveFileWriter, 5 s stereo silence)
[Fact] public void Prompt_CutsTo150Words() =>
    Assert.Equal(150, LyricAligner.Prompt([string.Join(' ', Enumerable.Repeat("w", 200))]).Split(' ').Length);
[Fact] public async Task AlignAsync_PassesPromptAndMapsWords() { /* fake returns [("one",1000),("two",3000)] and
    records prompt and sample count; lines ["one","two"]; result 1000/3000 matched; prompt "one two";
    sample count about 80000 */ }
[Fact] public async Task AlignAsync_Canceled_Throws() { /* canceled token -> OperationCanceledException */ }
```

  Write the bodies the comments describe. The fake handler and fake recognizer are private classes in the test files.
- [ ] **Step 3: Run TEST.** Expected: compile errors.
- [ ] **Step 4: Implement** the four Core files.
- [ ] **Step 5: Run TEST and BUILD.** Expected: all pass, build clean.

### Task 5: App: status bar, dialog, tag lyrics and the background run

**Files:**
- Create: `src/LrcEditor/UnsyncedLyricsDialog.cs`, `src/LrcEditor/AlignStatusBar.cs`
- Modify: `src/LrcEditor/MainForm.cs`

**Interfaces:**
- Consumes: `LyricText`, `SongTags.ReadLyrics`, `ModelStore`, `WhisperRecognizer`, `LyricAligner`, `LineTiming`.
- Produces (app only):
  - `UnsyncedLyricsDialog(string initialText, int currentLineCount) : Form`. Resizable, multi-line `TextBox`
    (`AcceptsReturn`, `ScrollBars.Vertical`, `WordWrap = false`, monospace not required). Buttons "Replace and align"
    (`DialogResult.Yes`), "Keep times" (`DialogResult.No`), "Cancel". Properties `string LyricsText`.
    "Keep times" is enabled only if `LyricText.Lines(text).Count == currentLineCount` and the count is above 0, and the
    text has no timestamps. "Replace and align" is enabled when the text has one or more lines or timestamps.
  - `AlignStatusBar : StatusStrip` with a message label, a `ToolStripProgressBar` and a link label. Methods
    `ShowProgress(string stage, double fraction, Action cancel)`, `ShowMessage(string text, string? linkText = null,
    Action? link = null)`, `Clear()`.
- MainForm changes:
  - Layout: add the status bar docked at the bottom. Add "Unsynced Lyrics..." after Quantize in the edit row. It is
    enabled when a song is loaded.
  - Split `ImportLrc` into the file part and `ApplyImported(LyricDocument incoming)` (Replace/Append question, past-end
    question, apply). The dialog's LRC path and the tag path call `ApplyImported(LrcFormat.Parse(text))`.
  - Song open from the user (Open Song dialog and the startup argument, not `OpenProject`): after `OpenSong` succeeds,
    if the document has no lines, read `SongTags.ReadLyrics`. If it has timestamps, call `ApplyImported`. Else, if
    `LyricText.Lines` is not empty, add each line at 0 and call `StartAlign`.
  - Dialog: initial text = current line texts, or the tag lyrics when the table is empty. On Yes: if the text has
    timestamps, `ApplyImported`. Else, if the table has lines, ask "Replace all lines?" (TaskDialog, Replace/Cancel),
    then clear, add each line at 0, `StartAlign`. On No: `SetText` each row in order.
  - `StartAlign()`:
    - Cancel any running align. Snapshot `_document.Lines.ToArray()` and the line texts.
    - If `ModelStore.Exists` is false, ask: "Lyric alignment needs the Whisper speech model (190 MB) from Hugging Face.
      Download it now?" Download/Cancel. Cancel shows status "Alignment needs the speech model." with link
      "Download" that calls `StartAlign` again. Download runs `DownloadAsync` with status progress "Downloading
      model" and the cancel link.
    - Then run `LyricAligner.AlignAsync` with a `WhisperRecognizer` on the model path, status progress from the stage
      and fraction, cancel link.
    - On completion on the UI thread: if canceled, status "Alignment canceled." If faulted, status "Alignment failed:
      <message>". If `_document.Lines` no longer equals the snapshot (`SequenceEqual`), status "Lyrics changed while
      aligning. Times not applied." with link "Align again". Else set each line time in order by reference (re-find
      each snapshot line, then `SetTime`), and status "Times guessed for N of M lines. Check each line."
  - Opening another song or project, and closing the form, cancel the running align.
  - One static `HttpClient` for the model download.

- [ ] **Step 1: Implement** the dialog, the status bar and the MainForm changes.
- [ ] **Step 2: Run BUILD and TEST.** Expected: build clean, all tests pass.
- [ ] **Step 3: Check in the app with drums100.wav** (no vocals, no tags): the Unsynced Lyrics button opens the
  dialog; paste three lines; "Keep times" disabled with an empty table; Replace and align shows the download question;
  Cancel shows the status message with the Download link. Do not download the model in the check unless the user
  agrees in chat.

### Task 6: Docs

**Files:**
- Modify: `docs/design.md`, `docs/superpowers/specs/2026-12-25-lyric-align-design.md`

- [ ] **Step 1:** In `docs/design.md`, add "Unsynced Lyrics..." to the edit row of the layout sketch, add the status
  bar line under the transport row, and add an "Unsynced lyrics" bullet under Behavior that points to the spec.
- [ ] **Step 2:** In the spec, change the vocal extraction STFT line to the plan ruling (resample to 16 kHz first,
  frame 1024, hop 256).
- [ ] **Step 3:** Check that no comment or doc line exceeds 120 characters.

## Final checks

- TEST passes. BUILD is clean.
- Manual check by the user, on a real song with vocals: open a song that has tag lyrics, consent to the download,
  and judge the guessed times.
