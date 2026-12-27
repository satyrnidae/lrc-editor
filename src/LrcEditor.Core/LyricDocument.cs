// Time-ordered list of lyric lines plus LRC header tags. Equal times keep insertion order.
namespace LrcEditor.Core;

public sealed class LyricDocument
{
    private readonly List<LyricLine> _lines = [];

    public IReadOnlyList<LyricLine> Lines => _lines;

    public Dictionary<string, string> Tags { get; } = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    /// <summary>A copy of the lines and the tags, for undo.</summary>
    public DocumentSnapshot Snapshot() => new(_lines, Tags);

    /// <summary>Replaces the lines and the tags with those of the snapshot. Fires one Changed event.</summary>
    public void Restore(DocumentSnapshot snapshot)
    {
        _lines.Clear();
        _lines.AddRange(snapshot.Lines);
        Tags.Clear();
        foreach (var (key, value) in snapshot.Tags) Tags[key] = value;
        Changed?.Invoke();
    }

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
    /// Applies aligner results. Each timing names a line of <paramref name="lines"/> by index, in sung order. The first
    /// timing of a line sets the time of that line, found by reference. Each later timing adds a copy of the line.
    /// Lines are inserted in timing order, so lines that receive equal times keep that order. Returns the number of
    /// copies added.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A timing names no line, a line has no timing, or a line is no longer in the document. Nothing changes.
    /// </exception>
    public int ApplyAlignment(IReadOnlyList<LyricLine> lines, IReadOnlyList<LineTiming> timings)
    {
        if (timings.Any(t => t.Line < 0 || t.Line >= lines.Count))
            throw new ArgumentException("A timing names a line that does not exist.", nameof(timings));
        if (timings.Select(t => t.Line).Distinct().Count() != lines.Count)
            throw new ArgumentException("Each line needs at least one timing.", nameof(timings));
        if (lines.Any(line => !_lines.Any(l => ReferenceEquals(l, line))))
            throw new ArgumentException("A line is no longer in the document.", nameof(lines));

        var done = new bool[lines.Count];
        var added = 0;
        foreach (var timing in timings)
        {
            var line = lines[timing.Line];
            if (done[timing.Line])
            {
                InsertSorted(line with { TimeMs = timing.TimeMs });
                added++;
                continue;
            }
            done[timing.Line] = true;
            _lines.RemoveAt(_lines.FindIndex(l => ReferenceEquals(l, line)));
            InsertSorted(line with { TimeMs = timing.TimeMs });
        }
        Changed?.Invoke();
        return added;
    }

    /// <summary>
    /// Adds a copy of each line at <paramref name="indices"/>. The copy of the first given line goes to
    /// <paramref name="firstTimeMs"/>. The other copies keep their time offset from that line. Times are clamped to
    /// [0, durationMs]. Returns the indices of the copies, ascending.
    /// </summary>
    public IReadOnlyList<int> Duplicate(IReadOnlyList<int> indices, long firstTimeMs, long durationMs) =>
        InsertLines([.. indices.Select(i => _lines[i])], firstTimeMs, durationMs);

    /// <summary>
    /// Adds a new line for each given line. The first given line goes to <paramref name="firstTimeMs"/>, and the
    /// others keep their time offset from it. Times are clamped to [0, durationMs]. Returns the indices of the new
    /// lines, ascending. Fires one Changed event.
    /// </summary>
    public IReadOnlyList<int> InsertLines(IReadOnlyList<LyricLine> lines, long firstTimeMs, long durationMs)
    {
        if (lines.Count == 0) return [];
        var offset = firstTimeMs - lines[0].TimeMs;
        var copies = lines
            .Select(l => InsertCopy(l with { TimeMs = Math.Clamp(l.TimeMs + offset, 0, Math.Max(0, durationMs)) }))
            .ToArray();
        Changed?.Invoke();
        return [.. copies.Select(c => _lines.FindIndex(l => ReferenceEquals(l, c))).Order()];
    }

    /// <summary>
    /// Moves the lines at <paramref name="indices"/>. The first given line goes to <paramref name="firstTimeMs"/>. The
    /// other lines keep their time offset from that line. Times are clamped to [0, durationMs]. Moved lines with equal
    /// times keep their order. Returns the new indices of the moved lines, ascending. If the time does not change,
    /// nothing changes and no Changed event fires.
    /// </summary>
    public IReadOnlyList<int> MoveTo(IReadOnlyList<int> indices, long firstTimeMs, long durationMs)
    {
        if (indices.Count == 0) return [];
        var originals = indices.Order().Select(i => _lines[i]).ToArray();
        var offset = firstTimeMs - _lines[indices[0]].TimeMs;
        if (offset == 0) return [.. indices.Order()];
        foreach (var line in originals) _lines.RemoveAt(_lines.FindIndex(l => ReferenceEquals(l, line)));
        var moved = originals
            .Select(l => InsertCopy(l with { TimeMs = Math.Clamp(l.TimeMs + offset, 0, Math.Max(0, durationMs)) }))
            .ToArray();
        Changed?.Invoke();
        return [.. moved.Select(m => _lines.FindIndex(l => ReferenceEquals(l, m))).Order()];
    }

    /// <summary>
    /// Gives the lines at <paramref name="indices"/>, in line order, the times of the first line plus each offset.
    /// Times are clamped to [0, durationMs]. Returns the new indices of the lines, ascending. Fires one Changed event.
    /// </summary>
    public IReadOnlyList<int> ApplyOffsets(IReadOnlyList<int> indices, IReadOnlyList<long> offsets, long durationMs)
    {
        if (indices.Count != offsets.Count)
            throw new ArgumentException("Each line needs one offset.", nameof(offsets));
        if (indices.Count == 0) return [];
        var originals = indices.Order().Select(i => _lines[i]).ToArray();
        var first = originals[0].TimeMs;
        foreach (var line in originals) _lines.RemoveAt(_lines.FindIndex(l => ReferenceEquals(l, line)));
        var moved = originals
            .Select((l, i) => InsertCopy(l with { TimeMs = Math.Clamp(first + offsets[i], 0, Math.Max(0, durationMs)) }))
            .ToArray();
        Changed?.Invoke();
        return [.. moved.Select(m => _lines.FindIndex(l => ReferenceEquals(l, m))).Order()];
    }

    /// <summary>
    /// Sets the time of the lines at <paramref name="indices"/> to 0. The lines keep their order among themselves and
    /// follow the lines that are already at 0. Returns the new indices, ascending. If every given line is already at
    /// 0, nothing changes and no Changed event fires.
    /// </summary>
    public IReadOnlyList<int> ClearTimes(IReadOnlyList<int> indices)
    {
        if (indices.Count == 0) return [];
        var originals = indices.Order().Select(i => _lines[i]).ToArray();
        if (originals.All(l => l.TimeMs == 0)) return [.. indices.Order()];
        foreach (var line in originals) _lines.RemoveAt(_lines.FindIndex(l => ReferenceEquals(l, line)));
        var cleared = originals.Select(l => InsertCopy(l with { TimeMs = 0 })).ToArray();
        Changed?.Invoke();
        return [.. cleared.Select(c => _lines.FindIndex(l => ReferenceEquals(l, c))).Order()];
    }

    private LyricLine InsertCopy(LyricLine copy)
    {
        InsertSorted(copy);
        return copy;
    }

    /// <summary>Sets every line time to 0 and keeps the line order. Fires one Changed event.</summary>
    public void ResetTimes()
    {
        for (var i = 0; i < _lines.Count; i++) _lines[i] = _lines[i] with { TimeMs = 0 };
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
