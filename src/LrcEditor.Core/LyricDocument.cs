// Time-ordered list of lyric lines plus LRC header tags. Equal times keep insertion order.
namespace LrcEditor.Core;

public sealed class LyricDocument
{
    private readonly List<LyricLine> _lines = [];

    public IReadOnlyList<LyricLine> Lines => _lines;

    public Dictionary<string, string> Tags { get; } = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    /// <summary>Inserts after every line whose time is not greater than <paramref name="timeMs"/>.</summary>
    public int Add(long timeMs, string text = "")
    {
        var index = InsertSorted(new LyricLine(timeMs, text));
        Changed?.Invoke();
        return index;
    }

    public void RemoveAt(int index)
    {
        _lines.RemoveAt(index);
        Changed?.Invoke();
    }

    public int SetTime(int index, long timeMs)
    {
        var line = _lines[index];
        _lines.RemoveAt(index);
        var newIndex = InsertSorted(line with { TimeMs = timeMs });
        Changed?.Invoke();
        return newIndex;
    }

    /// <summary>
    /// Sets a new time for each given line, found by reference. Every line is reinserted in the given order, so lines
    /// that receive equal times keep that order. A line that is no longer in the document is skipped.
    /// </summary>
    public void ApplyTimes(IReadOnlyList<LyricLine> lines, IReadOnlyList<long> times)
    {
        if (lines.Count != times.Count) throw new ArgumentException("Each line needs exactly one time.", nameof(times));
        for (var i = 0; i < lines.Count; i++)
        {
            var index = _lines.FindIndex(l => ReferenceEquals(l, lines[i]));
            if (index < 0) continue;
            _lines.RemoveAt(index);
            InsertSorted(lines[i] with { TimeMs = times[i] });
        }
        Changed?.Invoke();
    }

    public void SetText(int index, string text)
    {
        _lines[index] = _lines[index] with { Text = text };
        Changed?.Invoke();
    }

    public void Clear()
    {
        _lines.Clear();
        Tags.Clear();
        Changed?.Invoke();
    }

    /// <summary>Index of the last line with TimeMs &lt;= position, or -1.</summary>
    public int CurrentIndex(long positionMs)
    {
        var result = -1;
        for (var i = 0; i < _lines.Count && _lines[i].TimeMs <= positionMs; i++) result = i;
        return result;
    }

    public IReadOnlyList<int> IndicesAfter(long durationMs) =>
        [.. Enumerable.Range(0, _lines.Count).Where(i => _lines[i].TimeMs > durationMs)];

    private int InsertSorted(LyricLine line)
    {
        var index = _lines.FindIndex(l => l.TimeMs > line.TimeMs);
        if (index < 0) index = _lines.Count;
        _lines.Insert(index, line);
        return index;
    }
}
