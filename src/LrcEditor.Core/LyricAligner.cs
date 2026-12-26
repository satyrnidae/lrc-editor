// Guesses lyric line times: extract the vocals, let a recognizer hear words with times, match them to the lyrics.
namespace LrcEditor.Core;

public static class LyricAligner
{
    public const string ExtractStage = "Extracting vocals";
    public const string AlignStage = "Aligning";
    private const int MaxPromptWords = 150;

    /// <summary>
    /// The lyric lines joined by spaces, cut to the first 150 words, which stays under Whisper's 224-token limit.
    /// Each CJK character counts as one word.
    /// </summary>
    public static string Prompt(IReadOnlyList<string> lines)
    {
        var kept = new List<string>();
        var budget = MaxPromptWords;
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

    public static async Task<IReadOnlyList<LineTiming>> AlignAsync(string songPath, IReadOnlyList<string> lines,
        IWordRecognizer recognizer, IProgress<(string Stage, double Fraction)>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        progress?.Report((ExtractStage, 0));
        var (samples, durationMs) = await Task.Run(() =>
        {
            using var reader = AudioReader.Open(songPath);
            var extractProgress = progress is null ? null : new Relay(f => progress.Report((ExtractStage, f)));
            var vocals = VocalExtractor.Extract(reader.Samples, extractProgress, ct);
            return (vocals, (long)reader.TotalTime.TotalMilliseconds);
        }, ct);

        progress?.Report((AlignStage, 0));
        var alignProgress = progress is null ? null : new Relay(f => progress.Report((AlignStage, f)));
        // The recognizer loads a large model; a thread-pool start keeps the caller's thread free.
        var heard = await Task.Run(() => recognizer.RecognizeAsync(samples, Prompt(lines), alignProgress, ct), ct);
        return WordAligner.Align(lines, heard, durationMs);
    }

    private sealed class Relay(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
