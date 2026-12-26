// Joins Whisper tokens into timed words. Only the times are used later; the word text serves for matching only.
using System.Text;

namespace LrcEditor.Core;

public static class WhisperWords
{
    /// <summary>
    /// Drops special tokens (text starting with "[_"). A token whose text starts with a space starts a new word; other
    /// tokens join the current word. A token with a CJK character is a word of its own. A word's time is its first
    /// token's time (centiseconds) times 10.
    /// </summary>
    public static IReadOnlyList<TimedWord> Join(IEnumerable<(string Text, long Centiseconds)> tokens)
    {
        var words = new List<TimedWord>();
        var current = new StringBuilder();
        long start = 0;
        foreach (var (raw, cs) in tokens)
        {
            if (raw.StartsWith("[_", StringComparison.Ordinal)) continue;
            // A token can end inside a multi-byte character; its broken part decodes to U+FFFD and is dropped.
            var text = raw.Replace("\uFFFD", "", StringComparison.Ordinal);
            // CJK text has no spaces, so each token with a CJK character starts its own word.
            var cjk = text.Any(WordAligner.IsCjk);
            if (current.Length == 0 || text.StartsWith(' ') || cjk)
            {
                Flush();
                start = cs * 10;
            }
            current.Append(text);
            if (cjk) Flush();
        }
        Flush();
        return words;

        void Flush()
        {
            var word = current.ToString().Trim();
            if (word.Length > 0) words.Add(new TimedWord(word, start));
            current.Clear();
        }
    }
}
