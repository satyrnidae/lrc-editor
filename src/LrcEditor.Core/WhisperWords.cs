// Joins Whisper tokens into timed words, with the mean token probability and the segment starts.
using System.Text;

namespace LrcEditor.Core;

/// <summary>
/// One Whisper token. Centiseconds count from the window or song start. Probability is Whisper's token probability.
/// SegmentStart is true for the first token of a Whisper segment.
/// </summary>
public readonly record struct HeardToken(string Text, long Centiseconds, float Probability = 1,
    bool SegmentStart = false);

public static class WhisperWords
{
    /// <summary>The same as the token overload, with full probability and no segment starts.</summary>
    public static IReadOnlyList<TimedWord> Join(IEnumerable<(string Text, long Centiseconds)> tokens) =>
        Join(tokens.Select(t => new HeardToken(t.Text, t.Centiseconds)));

    /// <summary>
    /// Drops special tokens (text starting with "[_"). A token whose text starts with a space, or the first token of a
    /// segment, starts a new word; other tokens join the current word. A token with a CJK character is a word of its
    /// own. A word's time is its first token's time (centiseconds) times 10. A word's confidence is the mean
    /// probability of its tokens. A segment start, also one on a special or blank token, marks the next word.
    /// </summary>
    public static IReadOnlyList<TimedWord> Join(IEnumerable<HeardToken> tokens)
    {
        var words = new List<TimedWord>();
        var current = new StringBuilder();
        long start = 0;
        double probabilitySum = 0;
        var tokenCount = 0;
        var segmentPending = false;
        var segmentStart = false;
        foreach (var token in tokens)
        {
            if (token.SegmentStart) segmentPending = true;
            if (token.Text.StartsWith("[_", StringComparison.Ordinal)) continue;
            // A token can end inside a multi-byte character; its broken part decodes to U+FFFD and is dropped.
            var text = token.Text.Replace("\uFFFD", "", StringComparison.Ordinal);
            // CJK text has no spaces, so each token with a CJK character starts its own word.
            var cjk = text.Any(WordAligner.IsCjk);
            // A segment start also starts a word, so that a first token without a space does not join the last word
            // of the previous segment.
            if (current.Length == 0 || text.StartsWith(' ') || cjk || token.SegmentStart)
            {
                Flush();
                start = token.Centiseconds * 10;
            }
            current.Append(text);
            probabilitySum += token.Probability;
            tokenCount++;
            if (segmentPending && current.ToString().Trim().Length > 0)
            {
                segmentStart = true;
                segmentPending = false;
            }
            if (cjk) Flush();
        }
        Flush();
        return words;

        void Flush()
        {
            var word = current.ToString().Trim();
            if (word.Length > 0)
                words.Add(new TimedWord(word, start, tokenCount == 0 ? 1 : probabilitySum / tokenCount, segmentStart));
            current.Clear();
            probabilitySum = 0;
            tokenCount = 0;
            segmentStart = false;
        }
    }
}
