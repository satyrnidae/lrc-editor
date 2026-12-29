// Optional start times of the words in one line, its optional end time, and the rule that keeps them on the right
// words after a text edit. A time is an offset from the line start, so the words move with the line.
namespace LrcEditor.Core;

/// <summary>The place of one word in a text. End is the index after the last character.</summary>
public readonly record struct WordSpan(int Start, int End);

/// <summary>
/// One offset for each word. The first word starts with the line, so its offset is 0. A word without a time belongs
/// to the phrase of the timed word before it, and its offset is null. The timed offsets ascend.
/// </summary>
public sealed class WordTimes : IEquatable<WordTimes>
{
    private WordTimes(long?[] offsets, long? end) => (Offsets, End) = (offsets, end);

    public IReadOnlyList<long?> Offsets { get; }

    /// <summary>The end of the last word, as an offset from the line start. Null if the line has no end time.</summary>
    public long? End { get; }

    /// <summary>
    /// Null if the offsets do not fit the text or do not ascend. The end comes after the last offset. Also null if only
    /// the first word has a time and there is no end, because the line time already says that.
    /// </summary>
    public static WordTimes? Create(string text, IReadOnlyList<long?> offsets, long? end = null)
    {
        if (offsets.Count != Spans(text).Count || offsets.Count == 0 || offsets[0] is not 0) return null;
        long last = 0;
        var timed = 0;
        foreach (var offset in offsets.Skip(1).OfType<long>())
        {
            if (offset <= last) return null;
            last = offset;
            timed++;
        }
        if (end <= last) return null;
        return timed == 0 && end is null ? null : new WordTimes([.. offsets], end);
    }

    /// <summary>The words of a text. White space separates them.</summary>
    public static IReadOnlyList<WordSpan> Spans(string text)
    {
        var spans = new List<WordSpan>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var isWord = i < text.Length && !char.IsWhiteSpace(text[i]);
            if (isWord && start < 0) start = i;
            if (isWord || start < 0) continue;
            spans.Add(new WordSpan(start, i));
            start = -1;
        }
        return spans;
    }

    /// <summary>
    /// The word times from marks in a text. A mark gives the song time of the word that it stands in front of. A mark
    /// inside a word has no word. A mark after the last word is the end of the line. A time that does not ascend is
    /// ignored, so that the text and the line stay.
    /// </summary>
    public static WordTimes? FromMarks(string text, long lineMs, IReadOnlyList<(int Position, long Ms)> marks)
    {
        var spans = Spans(text);
        var offsets = new long?[spans.Count];
        long last = 0;
        for (var i = 1; i < spans.Count; i++)
        {
            var own = marks.Where(m => m.Position >= spans[i - 1].End && m.Position <= spans[i].Start).ToList();
            if (own.Count == 0 || own[^1].Ms - lineMs <= last) continue;
            last = own[^1].Ms - lineMs;
            offsets[i] = last;
        }
        if (offsets.Length == 0) return null;
        offsets[0] = 0;
        var ends = marks.Where(m => m.Position >= spans[^1].End).ToList();
        long? end = ends.Count > 0 && ends[^1].Ms - lineMs > last ? ends[^1].Ms - lineMs : null;
        return Create(text, offsets, end);
    }

    /// <summary>
    /// The text in parts, each with the song time of its first word. The parts together give the text again. An end
    /// time is one more part without text.
    /// </summary>
    public static IReadOnlyList<(long Ms, string Text)> Parts(LyricLine line)
    {
        if (line.Words is not { } words) return [(line.TimeMs, line.Text)];
        var spans = Spans(line.Text);
        var timed = Enumerable.Range(0, spans.Count).Where(i => words.Offsets[i] is not null).ToList();
        var parts = timed
            .Select((word, i) => (line.TimeMs + words.Offsets[word]!.Value, line.Text[Start(i)..Start(i + 1)])).ToList();
        if (words.End is { } end) parts.Add((line.TimeMs + end, ""));
        return parts;

        // The first part takes the spaces in front of the first word, and the last part takes the rest.
        int Start(int part) => part == 0 ? 0 : part < timed.Count ? spans[timed[part]].Start : line.Text.Length;
    }

    /// <summary>
    /// The place of the word or phrase that is sung at a song time: from the last timed word that started to the last
    /// word before the next timed word. Null before the line start, from the end time on, and for a line without word
    /// times.
    /// </summary>
    public static WordSpan? PhraseAt(LyricLine line, long ms)
    {
        if (line.Words is not { } words || ms < line.TimeMs || ms >= line.TimeMs + words.End) return null;
        var spans = Spans(line.Text);
        var first = 0;
        var last = spans.Count - 1;
        for (var i = 1; i < spans.Count; i++)
        {
            if (words.Offsets[i] is not { } offset) continue;
            if (line.TimeMs + offset > ms)
            {
                last = i - 1;
                break;
            }
            first = i;
        }
        return new WordSpan(spans[first].Start, spans[last].End);
    }

    /// <summary>
    /// Moves one time per word from the old text to the new text. The edit is one replaced range. caret is the end of
    /// the inserted text in the new text, which tells equal words apart. A deleted word loses its time. A word that is
    /// replaced in one step, or changed, keeps it. If two words join, the first time stays. A negative caret means
    /// unknown. Then the change starts at a word, and an equal count of words keeps all times.
    /// </summary>
    public static long?[] Remap(string oldText, IReadOnlyList<long?> times, string newText, int caret = -1)
    {
        var oldWords = Spans(oldText);
        var newWords = Spans(newText);
        if (caret < 0 && oldWords.Count == newWords.Count) return [.. times];
        var (start, oldEnd, newEnd) = ChangedRange(oldText, newText, caret);
        var result = new long?[newWords.Count];
        var shift = newEnd - oldEnd;
        for (var i = 0; i < oldWords.Count; i++)
        {
            if (times[i] is not { } time) continue;
            var (from, to) = oldWords[i];
            // The first character of the word that is still there, at its new place.
            int anchor;
            if (from < start) anchor = from;
            else if (from >= oldEnd) anchor = from + shift;
            else if (to > oldEnd) anchor = newEnd;
            else anchor = FirstWordChar(newText, start, newEnd);
            if (anchor < 0) continue;
            for (var w = 0; w < newWords.Count; w++)
                if (newWords[w].Start <= anchor && anchor < newWords[w].End)
                    result[w] ??= time;
        }
        return result;
    }

    private static int FirstWordChar(string text, int from, int to)
    {
        for (var i = from; i < to; i++)
            if (!char.IsWhiteSpace(text[i])) return i;
        return -1;
    }

    private static (int Start, int OldEnd, int NewEnd) ChangedRange(string oldText, string newText, int caret)
    {
        var suffix = newText.Length - caret;
        if (caret < 0 || suffix < 0 || suffix > oldText.Length
            || !oldText.AsSpan(oldText.Length - suffix).SequenceEqual(newText.AsSpan(caret)))
            suffix = -1;
        var limit = Math.Min(oldText.Length, newText.Length) - Math.Max(0, suffix);
        var start = 0;
        while (start < limit && oldText[start] == newText[start]) start++;
        if (suffix < 0)
        {
            while (start > 0 && !char.IsWhiteSpace(oldText[start - 1])) start--;
            suffix = 0;
            var most = Math.Min(oldText.Length, newText.Length) - start;
            while (suffix < most && oldText[^(suffix + 1)] == newText[^(suffix + 1)]) suffix++;
        }
        return (start, oldText.Length - suffix, newText.Length - suffix);
    }

    public bool Equals(WordTimes? other) => other is not null && End == other.End
        && Offsets.SequenceEqual(other.Offsets);

    public override bool Equals(object? obj) => Equals(obj as WordTimes);

    public override int GetHashCode() => Offsets.Aggregate(End.GetHashCode(), HashCode.Combine);
}
