// The state of the Set word timings window: the text of one line, the song time of each word or
// phrase and the end time of the line, with undo.
namespace LrcEditor.Core;

public sealed class WordTimingEditor
{
    /// <summary>
    /// The smallest distance between the starts of two neighbor words. One step of the .lrc time format.
    /// </summary>
    public const long MIN_GAP_MS = 10;

    private const int UNDO_STEPS = 200;

    private readonly long _durationMs;
    private readonly UndoHistory<State> _history;
    private long?[] _times;

    // The end time before the current group of word moves.
    private object? _moveGroup;
    private long? _endBeforeMove;

    public WordTimingEditor(LyricLine line, long durationMs)
    {
        _durationMs = durationMs;
        Text = line.Text;
        LineMs = line.TimeMs;
        Words = WordTimes.Spans(Text);
        _times = line.Words is { } words ? [.. words.Offsets.Select(o => o + LineMs)] : new long?[Words.Count];
        EndMs = LineMs + line.Words?.End;
        TimeFirstWord();
        _history = new UndoHistory<State>(CurrentState(), UNDO_STEPS, (a, b) => a.SameAs(b));
    }

    public string Text { get; private set; }

    /// <summary>The line start. It is the start of the first word.</summary>
    public long LineMs { get; private set; }

    /// <summary>The song time when the last word ends. Null if the line has no end time.</summary>
    public long? EndMs { get; private set; }

    public IReadOnlyList<WordSpan> Words { get; private set; }

    /// <summary>The song time of each word, or null for a word without its own time.</summary>
    public IReadOnlyList<long?> Times => _times;

    /// <summary>The line with the edits.</summary>
    public LyricLine ToLine() =>
        new(LineMs, Text, WordTimes.Create(Text, [.. _times.Select(t => t - LineMs)], EndMs - LineMs));

    public bool CanUndo => _history.CanUndo;

    public bool CanRedo => _history.CanRedo;

    /// <summary>
    /// Goes back one change of the text or the times. Returns the part of the text that the step changed, for the
    /// selection. After a text change, this is the caret behind the change. After a change of only the end time, it is
    /// the end of the text. Null if there is no step.
    /// </summary>
    public (int Start, int Length)? Undo() => CanUndo ? Restore(_history.Undo()) : null;

    /// <summary>Goes forward one change. See Undo for the result.</summary>
    public (int Start, int Length)? Redo() => CanRedo ? Restore(_history.Redo()) : null;

    /// <summary>
    /// Takes a new text. See WordTimes.Remap for the times and the caret. Changes in a row with an equal group form one
    /// undo step.
    /// </summary>
    public void SetText(string text, int caret, object? group = null)
    {
        if (text == Text) return;
        _times = WordTimes.Remap(Text, _times, text, caret);
        Text = text;
        Words = WordTimes.Spans(text);
        TimeFirstWord();
        _history.Record(CurrentState(), group);
    }

    /// <summary>
    /// The words that a text selection touches. Null if there are none, also for a caret without a selection.
    /// </summary>
    public (int First, int Last)? WordsAt(int start, int length)
    {
        var first = -1;
        var last = -1;
        for (var i = 0; i < Words.Count; i++)
        {
            if (length == 0 || Words[i].Start >= start + length || start >= Words[i].End) continue;
            if (first < 0) first = i;
            last = i;
        }
        return first < 0 ? null : (first, last);
    }

    /// <summary>The last word of the phrase that starts at a word: the words up to the next timed word.</summary>
    public int PhraseEnd(int first)
    {
        var last = first;
        while (last + 1 < _times.Length && _times[last + 1] is null) last++;
        return last;
    }

    /// <summary>
    /// The place of the word or phrase that is sung at a song time. Null before the line start and from the end time
    /// on. Also null if only the first word has a time and there is no end time.
    /// </summary>
    public WordSpan? PhraseAt(long ms)
    {
        if (ms >= EndMs || (EndMs is null && !_times.Skip(1).Any(t => t is not null))) return null;
        var first = Array.FindLastIndex(_times, t => t <= ms);
        return first < 0 ? null : new WordSpan(Words[first].Start, Words[PhraseEnd(first)].End);
    }

    /// <summary>
    /// Sets the start of a word or phrase. The other words of the phrase lose their own times. The time stays between
    /// the timed words before and after the phrase. Returns false if there is no room between them. Changes in a row
    /// with an equal group form one undo step. The end time does not limit a word. If the word passes it, the end time
    /// moves with the word. If the word comes back in the same group, the end time does too.
    /// </summary>
    public bool SetTime(int first, int last, long ms, object? group = null)
    {
        var min = 0L;
        for (var i = first - 1; i >= 0; i--)
        {
            if (_times[i] is not { } before) continue;
            min = before + MIN_GAP_MS;
            break;
        }
        var max = EndMs is null ? _durationMs : _durationMs - MIN_GAP_MS;
        for (var i = last + 1; i < _times.Length; i++)
        {
            if (_times[i] is not { } after) continue;
            max = Math.Min(max, after - MIN_GAP_MS);
            break;
        }
        if (min > max) return false;
        for (var i = first + 1; i <= last; i++) _times[i] = null;
        _times[first] = Math.Clamp(ms, min, max);
        TimeFirstWord();
        if (group is null || !ReferenceEquals(group, _moveGroup)) (_moveGroup, _endBeforeMove) = (group, EndMs);
        if (_endBeforeMove is { } end)
            EndMs = Math.Max(end, _times.Last(t => t is not null)!.Value + MIN_GAP_MS);
        _history.Record(CurrentState(), group);
        return true;
    }

    /// <summary>Removes the times of the words. The first word of the line always keeps its time.</summary>
    public void ClearTimes(int first, int last)
    {
        for (var i = Math.Max(1, first); i <= last; i++) _times[i] = null;
        _history.Record(CurrentState());
    }

    /// <summary>
    /// Sets the end time of the line. It stays after the last timed word and in the song. Returns false if the line has
    /// no words or if there is no room. Changes in a row with an equal group form one undo step.
    /// </summary>
    public bool SetEnd(long ms, object? group = null)
    {
        if (_times.LastOrDefault(t => t is not null) is not { } last || last + MIN_GAP_MS > _durationMs) return false;
        EndMs = Math.Clamp(ms, last + MIN_GAP_MS, _durationMs);
        _history.Record(CurrentState(), group);
        return true;
    }

    public void ClearEnd()
    {
        EndMs = null;
        _history.Record(CurrentState());
    }

    /// <summary>Removes the end time and all word times, except the time of the first word.</summary>
    public void ClearAll()
    {
        EndMs = null;
        ClearTimes(0, _times.Length - 1);
    }

    private State CurrentState() => new(Text, LineMs, [.. _times], EndMs);

    private (int Start, int Length) Restore(State state)
    {
        var (oldText, oldTimes, oldEnd) = (Text, _times, EndMs);
        Text = state.Text;
        LineMs = state.LineMs;
        EndMs = state.EndMs;
        Words = WordTimes.Spans(Text);
        _times = [.. state.Times];
        if (Text != oldText) return (ChangeEnd(oldText, Text), 0);
        var changed = Enumerable.Range(0, _times.Length).Where(i => _times[i] != oldTimes[i]).ToList();
        if (changed.Count == 0) return (EndMs == oldEnd ? 0 : Text.Length, 0);
        var start = Words[changed[0]].Start;
        return (start, Words[changed[^1]].End - start);
    }

    /// <summary>The place in the new text behind the part that differs from the old text.</summary>
    private static int ChangeEnd(string old, string text)
    {
        var shorter = Math.Min(old.Length, text.Length);
        var prefix = 0;
        while (prefix < shorter && old[prefix] == text[prefix]) prefix++;
        var suffix = 0;
        while (suffix < shorter - prefix && old[^(suffix + 1)] == text[^(suffix + 1)]) suffix++;
        var end = text.Length - suffix;
        // An inserted part can have more than one place, for example "two " or "wo t" in "one two three". The place
        // that ends at a word border is the better one.
        if (prefix + suffix == old.Length)
            while (prefix > 0 && end < text.Length && !char.IsWhiteSpace(text[end]) && !char.IsWhiteSpace(text[end - 1])
                   && text[prefix - 1] == text[end - 1])
                (prefix, end) = (prefix - 1, end - 1);
        return end;
    }

    private sealed record State(string Text, long LineMs, long?[] Times, long? EndMs)
    {
        public bool SameAs(State other) =>
            Text == other.Text && LineMs == other.LineMs && EndMs == other.EndMs && Times.SequenceEqual(other.Times);
    }

    /// <summary>
    /// The first word sets the line start. A first word without a time starts at the line start. If a later word has
    /// that time, it loses it, because the times must ascend.
    /// </summary>
    private void TimeFirstWord()
    {
        if (_times.Length == 0) return;
        LineMs = _times[0] ??= LineMs;
        for (var i = 1; i < _times.Length; i++)
            if (_times[i] == LineMs) _times[i] = null;
    }
}
