// Time-ordered list of lyric lines plus LRC header tags. Equal times keep insertion order.
namespace LrcEditor.Core;

public sealed class LyricDocument
{
    /// <summary>
    /// Distance of an inserted line from its neighbor. One step of the .lrc time format, so that both lines keep
    /// different times on export.
    /// </summary>
    private const long INSERT_OFFSET_MS = 10;

    /// <summary>
    /// A line this close to the playhead counts as reached. After a seek, the playhead can read a little less than the
    /// time of the line.
    /// </summary>
    private const long STEP_TOLERANCE_MS = 5;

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
    public int Add(long timeMs, string text = "") => Add(new LyricLine(timeMs, text));

    /// <summary>Inserts a line, with its word times, after every line whose time is not greater.</summary>
    public int Add(LyricLine line)
    {
        var index = InsertSorted(line);
        Changed?.Invoke();
        return index;
    }

    /// <summary>
    /// Inserts an empty line directly before the line at <paramref name="index"/>, 10 ms earlier. The time is not
    /// earlier than the previous line or 0, so the new line stays next to the given line. Returns the index of the
    /// new line.
    /// </summary>
    public int InsertBefore(int index)
    {
        var earliest = index > 0 ? _lines[index - 1].TimeMs : 0;
        _lines.Insert(index, new LyricLine(Math.Max(earliest, _lines[index].TimeMs - INSERT_OFFSET_MS), ""));
        Changed?.Invoke();
        return index;
    }

    /// <summary>
    /// Inserts an empty line directly after the line at <paramref name="index"/>, 10 ms later. The time is not later
    /// than the next line or the song end, so the new line stays next to the given line. Returns the index of the new
    /// line.
    /// </summary>
    public int InsertAfter(int index, long durationMs)
    {
        var time = _lines[index].TimeMs;
        // A line can already be behind the song end. The new line then gets the same time.
        var latest = Math.Max(time, durationMs);
        if (index + 1 < _lines.Count) latest = Math.Min(latest, _lines[index + 1].TimeMs);
        _lines.Insert(index + 1, new LyricLine(Math.Min(latest, time + INSERT_OFFSET_MS), ""));
        Changed?.Invoke();
        return index + 1;
    }

    public void RemoveAt(int index)
    {
        _lines.RemoveAt(index);
        Changed?.Invoke();
    }

    public int SetTime(int index, long timeMs) => ReplaceLine(index, _lines[index] with { TimeMs = timeMs });

    /// <summary>Puts a line in place of another and sorts it by its time. Returns the new index.</summary>
    public int ReplaceLine(int index, LyricLine line)
    {
        _lines.RemoveAt(index);
        var newIndex = InsertSorted(line);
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
    /// Sets the time of the lines at <paramref name="indices"/> to 0 and removes their word times. The lines keep their
    /// order among themselves and follow the lines that are already at 0. Returns the new indices, ascending. If every
    /// given line is already at 0 without word times, nothing changes and no Changed event fires.
    /// </summary>
    public IReadOnlyList<int> ClearTimes(IReadOnlyList<int> indices)
    {
        if (indices.Count == 0) return [];
        var originals = indices.Order().Select(i => _lines[i]).ToArray();
        if (originals.All(l => l is { TimeMs: 0, Words: null })) return [.. indices.Order()];
        foreach (var line in originals) _lines.RemoveAt(_lines.FindIndex(l => ReferenceEquals(l, line)));
        var cleared = originals.Select(l => InsertCopy(l with { TimeMs = 0, Words = null })).ToArray();
        Changed?.Invoke();
        return [.. cleared.Select(c => _lines.FindIndex(l => ReferenceEquals(l, c))).Order()];
    }

    /// <summary>
    /// Moves all lines by a number of ms, with their word times. A line at 0 has no time yet and stays there. No line
    /// moves below 0. Fires one Changed event.
    /// </summary>
    public void Shift(long ms)
    {
        for (var i = 0; i < _lines.Count; i++)
            if (_lines[i] is { TimeMs: > 0 } line) _lines[i] = line with { TimeMs = Math.Max(0, line.TimeMs + ms) };
        // A move to a later time can pass no other line, because the lines at 0 stay first.
        Changed?.Invoke();
    }

    private LyricLine InsertCopy(LyricLine copy)
    {
        InsertSorted(copy);
        return copy;
    }

    /// <summary>Removes the word times of the lines. Without any word times, no Changed event fires.</summary>
    public void ClearWords(IReadOnlyList<int> indices)
    {
        var timed = indices.Where(i => _lines[i].Words is not null).ToList();
        if (timed.Count == 0) return;
        foreach (var i in timed) _lines[i] = _lines[i] with { Words = null };
        Changed?.Invoke();
    }

    /// <summary>
    /// Gives copied word times to each of the lines that has the same count of words. The other lines do not change.
    /// Returns the count of lines that took them. If it is 0, no Changed event fires.
    /// </summary>
    public int PasteWords(IReadOnlyList<int> indices, CopiedWords copied)
    {
        var count = 0;
        foreach (var i in indices)
        {
            if (copied.For(_lines[i].Text) is not { } words) continue;
            _lines[i] = _lines[i] with { Words = words };
            count++;
        }
        if (count > 0) Changed?.Invoke();
        return count;
    }

    /// <summary>
    /// Sets every line time to 0, removes the word times and keeps the line order. Fires one Changed event.
    /// </summary>
    public void ResetTimes()
    {
        for (var i = 0; i < _lines.Count; i++) _lines[i] = _lines[i] with { TimeMs = 0, Words = null };
        Changed?.Invoke();
    }

    /// <summary>
    /// Sets the text. The line time stays. Word times stay on the words that the edit keeps, and a new first word
    /// starts with the line. See WordTimes.Remap.
    /// </summary>
    public void SetText(int index, string text)
    {
        var line = _lines[index];
        WordTimes? words = null;
        if (line.Words is { } old)
        {
            var offsets = WordTimes.Remap(line.Text, old.Offsets, text);
            if (offsets.Length > 0) offsets[0] = 0;
            // The old first word can be behind a new one. It then has the same time, and the times must ascend.
            for (var i = 1; i < offsets.Length; i++)
                if (offsets[i] is 0) offsets[i] = null;
            words = WordTimes.Create(text, offsets, old.End);
        }
        _lines[index] = line with { Text = text, Words = words };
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

    /// <summary>The time of the next or previous line from a position. Null if there is none in the song.</summary>
    public long? StepTime(long positionMs, bool forward, long durationMs)
    {
        var line = forward
            ? _lines.Find(l => l.TimeMs > positionMs + STEP_TOLERANCE_MS)
            : _lines.FindLast(l => l.TimeMs < positionMs - STEP_TOLERANCE_MS);
        return line is null || line.TimeMs > durationMs ? null : line.TimeMs;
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
