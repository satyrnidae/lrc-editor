// Guesses lyric line times: extract the vocals, let a recognizer hear words with times in the vocals and in the mix,
// keep the better transcript per time slot, and match the words to the lyrics.
namespace LrcEditor.Core;

public static class LyricAligner
{
    public const string EXTRACT_STAGE = "Extracting vocals";
    public const string ALIGN_STAGE = "Aligning";
    public const string TRANSCRIBE_STAGE = "Transcribing";
    private const int MAX_PROMPT_WORDS = 150;

    /// <summary>The time slot for the choice between the vocal and the mix transcripts. Tuned on a hard song.</summary>
    private const long MERGE_SLOT_MS = 5000;

    /// <summary>The align stage share of the vocal pass. It reads twice as many windows as the mix pass.</summary>
    private const double VOCAL_PASS_SHARE = 2.0 / 3;

    /// <summary>
    /// The lyric lines joined by spaces, cut to the first 150 words, which stays under Whisper's 224-token limit.
    /// Each CJK character counts as one word.
    /// </summary>
    public static string Prompt(IReadOnlyList<string> lines)
    {
        var kept = new List<string>();
        var budget = MAX_PROMPT_WORDS;
        foreach (var word in lines.SelectMany(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
        {
            if (budget == 0) break;
            if (!word.Any(WordAligner.IsCjk))
            {
                kept.Add(word);
                budget--;
                continue;
            }
            // CJK text has no spaces, so each CJK character counts as one word. A run of other characters counts as
            // one word too.
            var part = new System.Text.StringBuilder();
            var inRun = false;
            foreach (var c in word)
            {
                var cjk = WordAligner.IsCjk(c);
                if (cjk || !inRun)
                {
                    if (budget == 0) break;
                    budget--;
                }
                inRun = !cjk;
                part.Append(c);
            }
            kept.Add(part.ToString());
        }
        return string.Join(' ', kept);
    }

    /// <summary>
    /// Guesses the times of the lines. findFfmpeg gives the FFmpeg programs of the open song. Without it, the normal
    /// search applies.
    /// </summary>
    public static async Task<IReadOnlyList<LineTiming>> AlignAsync(string songPath, IReadOnlyList<string> lines,
        IWordRecognizer recognizer, IProgress<(string Stage, double Fraction)>? progress, CancellationToken ct,
        Func<FfmpegTools?>? findFfmpeg = null)
    {
        var (split, durationMs) = await ExtractAsync(songPath, progress, ct, findFfmpeg);

        progress?.Report((ALIGN_STAGE, 0));
        var prompt = Prompt(lines);
        var language = LyricLanguage.Guess(lines);
        var vocalShare = split.Mix is null ? 1 : VOCAL_PASS_SHARE;
        // The recognizer loads a large model; a thread-pool start keeps the caller's thread free. The vocal pass
        // overlaps its windows, because the vocals carry most of the words. The mix pass fills slots where the
        // extraction hurt the voice.
        var vocalProgress = progress is null ? null : new Relay(f => progress.Report((ALIGN_STAGE, f * vocalShare)));
        var sources = new List<IReadOnlyList<TimedWord>>
        {
            await Task.Run(() => recognizer.RecognizeAsync(split.Vocals, prompt, language, true, vocalProgress, ct),
                ct),
        };
        if (split.Mix is { } mix)
        {
            var mixProgress = progress is null ? null
                : new Relay(f => progress.Report((ALIGN_STAGE, vocalShare + f * (1 - vocalShare))));
            sources.Add(await Task.Run(() => recognizer.RecognizeAsync(mix, prompt, language, false, mixProgress, ct),
                ct));
        }
        return WordAligner.Align(lines, TranscriptMerge.Merge(lines, sources, MERGE_SLOT_MS), durationMs);
    }

    /// <summary>
    /// Makes timed lyric lines from the song alone. Only the vocals are heard, with overlapping windows, no prompt and
    /// the language from the audio. The mix pass of <see cref="AlignAsync"/> is left out, because its merge needs the
    /// lyrics to choose between the passes.
    /// </summary>
    public static async Task<IReadOnlyList<LyricLine>> TranscribeAsync(string songPath, IWordRecognizer recognizer,
        IProgress<(string Stage, double Fraction)>? progress, CancellationToken ct,
        Func<FfmpegTools?>? findFfmpeg = null)
    {
        var (split, _) = await ExtractAsync(songPath, progress, ct, findFfmpeg);
        progress?.Report((TRANSCRIBE_STAGE, 0));
        var hearProgress = progress is null ? null : new Relay(f => progress.Report((TRANSCRIBE_STAGE, f)));
        var words = await Task.Run(
            () => recognizer.RecognizeAsync(split.Vocals, "", "auto", true, hearProgress, ct), ct);
        return LyricTranscript.ToLines(words);
    }

    /// <summary>Reads the song and splits it into vocals and mix on a thread-pool thread.</summary>
    private static async Task<(VocalSplit Split, long DurationMs)> ExtractAsync(string songPath,
        IProgress<(string Stage, double Fraction)>? progress, CancellationToken ct, Func<FfmpegTools?>? findFfmpeg)
    {
        ct.ThrowIfCancellationRequested();
        progress?.Report((EXTRACT_STAGE, 0));
        var result = await BackgroundWork.Run(() =>
        {
            using var reader = AudioReader.Open(songPath, findFfmpeg ?? FfmpegTools.Find);
            var extractProgress = progress is null ? null : new Relay(f => progress.Report((EXTRACT_STAGE, f)));
            var s = VocalExtractor.Split(reader.Samples, extractProgress, ct, reader.TotalFrames);
            return (s, (long)reader.TotalTime.TotalMilliseconds);
        }, ct);
        ct.ThrowIfCancellationRequested();
        return result;
    }

    private sealed class Relay(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
