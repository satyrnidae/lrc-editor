// Joins transcripts of the same song from different signals. Whisper hears some parts better in the extracted vocals
// and other parts better in the plain mix, so each time slot takes the transcript that hears more of the lyrics there.
namespace LrcEditor.Core;

public static class TranscriptMerge
{
    /// <summary>
    /// Two sources can hear one word on both sides of a slot edge. A word from another source with the same text that
    /// is closer than this to a kept word is the same word.
    /// </summary>
    private const long SAME_WORD_MS = 500;

    /// <summary>
    /// Cuts time into slots of slotMs. Each slot takes the words of the source with the most words that occur in the
    /// lyrics. A tie keeps the earlier source. At a slot edge, a word that another source already gave is not added
    /// again. The result is in time order.
    /// </summary>
    public static IReadOnlyList<TimedWord> Merge(IReadOnlyList<string> lines,
        IReadOnlyList<IReadOnlyList<TimedWord>> sources, long slotMs)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(slotMs, 1);
        if (sources.Count == 1) return sources[0];
        var lyricWords = lines.SelectMany(WordAligner.Words).ToHashSet();
        var slots = sources
            .Select(src => src.GroupBy(w => w.StartMs / slotMs).ToDictionary(g => g.Key, g => g.ToList()))
            .ToList();
        var merged = new List<TimedWord>();
        var mergedSource = new List<int>();
        foreach (var slot in slots.SelectMany(s => s.Keys).Distinct().Order())
        {
            List<TimedWord> best = [];
            var bestHits = -1;
            var bestSource = 0;
            for (var s = 0; s < slots.Count; s++)
            {
                var words = slots[s].GetValueOrDefault(slot, []);
                var hits = words.Sum(w => WordAligner.Words(w.Text).Count(lyricWords.Contains));
                if (hits <= bestHits) continue;
                best = words;
                bestHits = hits;
                bestSource = s;
            }
            foreach (var word in best.OrderBy(w => w.StartMs))
            {
                if (HeardByOther(merged, mergedSource, word, bestSource)) continue;
                merged.Add(word);
                mergedSource.Add(bestSource);
            }
        }
        return merged;
    }

    /// <summary>True if a kept word of another source has the same text and lies within SAME_WORD_MS.</summary>
    private static bool HeardByOther(List<TimedWord> merged, List<int> mergedSource, TimedWord word, int source)
    {
        var text = string.Join(' ', WordAligner.Words(word.Text));
        for (var k = merged.Count - 1; k >= 0 && word.StartMs - merged[k].StartMs < SAME_WORD_MS; k--)
        {
            if (mergedSource[k] != source && string.Join(' ', WordAligner.Words(merged[k].Text)) == text) return true;
        }
        return false;
    }
}
