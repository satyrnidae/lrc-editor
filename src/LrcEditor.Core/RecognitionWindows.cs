// Cuts audio into windows for Whisper. Whisper reads one window at a time, so that a window it cannot read (an
// instrumental part or a misheard part) does not stop the words that follow it.
namespace LrcEditor.Core;

/// <summary>
/// A window of samples [From, From + Length). Words with a time in [KeepFrom, KeepTo) come from this window.
/// </summary>
public sealed record RecognitionWindow(int From, int Length, int KeepFrom, int KeepTo);

public static class RecognitionWindows
{
    private const int SAMPLES_PER_CENTISECOND = VocalExtractor.OUTPUT_RATE / 100;

    /// <summary>
    /// Windows of windowSamples that start every hopSamples, until a window reaches the end. If windows overlap, the
    /// keep ranges meet in the middle of each overlap, away from the window edges where Whisper is least sure. The
    /// keep ranges cover [0, sampleCount) once.
    /// </summary>
    public static IReadOnlyList<RecognitionWindow> Plan(int sampleCount, int windowSamples, int hopSamples)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hopSamples, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hopSamples, windowSamples);
        var starts = new List<int>();
        for (var from = 0; from < sampleCount; from += hopSamples)
        {
            starts.Add(from);
            if (from + windowSamples >= sampleCount) break;
        }
        var windows = new List<RecognitionWindow>();
        for (var k = 0; k < starts.Count; k++)
        {
            var from = starts[k];
            var end = Math.Min(from + windowSamples, sampleCount);
            var keepFrom = k == 0 ? 0 : from + (starts[k - 1] + windowSamples - from) / 2;
            var keepTo = k == starts.Count - 1 ? sampleCount
                : starts[k + 1] + (end - starts[k + 1]) / 2;
            windows.Add(new RecognitionWindow(from, end - from, keepFrom, keepTo));
        }
        return windows;
    }

    /// <summary>
    /// The window with the largest sum of squared samples, or null if there are no windows. A loud vocal window is the
    /// best place for a language guess.
    /// </summary>
    public static RecognitionWindow? Loudest(float[] samples, IReadOnlyList<RecognitionWindow> windows)
    {
        RecognitionWindow? best = null;
        var bestEnergy = -1.0;
        foreach (var window in windows)
        {
            double energy = 0;
            foreach (var s in samples.AsSpan(window.From, window.Length)) energy += s * s;
            if (energy <= bestEnergy) continue;
            best = window;
            bestEnergy = energy;
        }
        return best;
    }

    /// <summary>
    /// Moves token times (centiseconds from the window start) to centiseconds from the song start, at 16 kHz. Drops
    /// tokens outside the keep range of the window.
    /// </summary>
    public static IReadOnlyList<(string Text, long Centiseconds)> Place(RecognitionWindow window,
        IEnumerable<(string Text, long Centiseconds)> tokens) =>
        [
            .. Place(window, tokens.Select(t => new HeardToken(t.Text, t.Centiseconds)))
                .Select(t => (t.Text, t.Centiseconds)),
        ];

    /// <summary>The same as the tuple overload. Confidence and segment start stay with each kept token.</summary>
    public static IReadOnlyList<HeardToken> Place(RecognitionWindow window, IEnumerable<HeardToken> tokens)
    {
        long offset = window.From / SAMPLES_PER_CENTISECOND;
        long keepFrom = window.KeepFrom / SAMPLES_PER_CENTISECOND, keepTo = window.KeepTo / SAMPLES_PER_CENTISECOND;
        return
        [
            .. tokens.Select(t => t with { Centiseconds = t.Centiseconds + offset })
                .Where(t => t.Centiseconds >= keepFrom && t.Centiseconds < keepTo),
        ];
    }
}
