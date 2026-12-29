// A beat grid with one or more tempo sections. Each section has its own BPM and beat 1, and ends where the next starts.
namespace LrcEditor.Core;

/// <summary>
/// One part of a song with a fixed tempo. OffsetMs is the time of one bar start (beat 1). RestartsBar marks a section
/// that only counts from beat 1 again, as after a bar with dropped beats. It shares the BPM of the section before it.
/// </summary>
public sealed record TempoSection(long StartMs, double Bpm, double OffsetMs, bool RestartsBar = false);

/// <summary>
/// An immutable list of tempo sections. The first section starts at 0 and also covers all earlier times. The last one
/// has no end. A grid point belongs to the section that holds its rounded time.
/// </summary>
public sealed class TempoMap : IBeatGrid
{
    private readonly BeatGrid[] _grids;

    /// <summary>
    /// The start of the first section counts as 0. The other starts must ascend. A bar restart becomes a plain section
    /// if it is the first one or if its BPM differs from the section before it.
    /// </summary>
    public TempoMap(IEnumerable<TempoSection> sections, int beatsPerBar = 4)
    {
        TempoSection[] list = [.. sections];
        if (list.Length == 0) throw new ArgumentException("A tempo map needs at least 1 section.", nameof(sections));
        list[0] = list[0] with { StartMs = 0, RestartsBar = false };
        for (var i = 1; i < list.Length; i++)
        {
            if (list[i].StartMs <= list[i - 1].StartMs)
                throw new ArgumentException("The section starts must ascend.", nameof(sections));
            if (!list[i].Bpm.Equals(list[i - 1].Bpm)) list[i] = list[i] with { RestartsBar = false };
        }
        Sections = list;
        BeatsPerBar = beatsPerBar;
        _grids = [.. list.Select(s => new BeatGrid(s.Bpm, s.OffsetMs) { BeatsPerBar = beatsPerBar })];
    }

    public TempoMap(double bpm, double offsetMs) : this([new TempoSection(0, bpm, offsetMs)])
    {
    }

    public IReadOnlyList<TempoSection> Sections { get; }

    /// <summary>Beats in one bar, the same in every section.</summary>
    public int BeatsPerBar { get; }

    /// <summary>Index of the section that holds the time.</summary>
    public int IndexAt(long ms)
    {
        var index = Sections.Count - 1;
        while (index > 0 && Sections[index].StartMs > ms) index--;
        return index;
    }

    /// <summary>
    /// Moves all sections by a number of ms. A section that would start at or before the one before it starts 1 ms
    /// after that one. Its beats still move by the full distance.
    /// </summary>
    public TempoMap Shift(long ms)
    {
        List<TempoSection> list = [];
        foreach (var s in Sections)
        {
            var start = list.Count == 0 ? 0 : Math.Max(list[^1].StartMs + 1, s.StartMs + ms);
            list.Add(s with { StartMs = start, OffsetMs = s.OffsetMs + ms });
        }
        return new TempoMap(list, BeatsPerBar);
    }

    public TempoMap WithBeatsPerBar(int beatsPerBar) => new(Sections, beatsPerBar);

    /// <summary>Sets the BPM of a section and of all sections that bar restarts join to it.</summary>
    public TempoMap WithBpm(int index, double bpm)
    {
        var first = index;
        while (Sections[first].RestartsBar) first--;
        var end = index + 1;
        while (end < Sections.Count && Sections[end].RestartsBar) end++;
        return new TempoMap(Sections.Select((s, i) => i >= first && i < end ? s with { Bpm = bpm } : s), BeatsPerBar);
    }

    public TempoMap WithOffset(int index, double offsetMs) =>
        With(index, Sections[index] with { OffsetMs = offsetMs });

    /// <summary>
    /// Starts a section at a time, with beat 1 there and the BPM of the section that held the time. A time at or before
    /// 0, or at the start of a section, changes nothing.
    /// </summary>
    public TempoMap Split(long ms)
    {
        var index = IndexAt(ms);
        if (ms <= Sections[index].StartMs) return this;
        List<TempoSection> list = [.. Sections];
        list.Insert(index + 1, new TempoSection(ms, Sections[index].Bpm, ms));
        return new TempoMap(list, BeatsPerBar);
    }

    /// <summary>
    /// Puts beat 1 on the beat closest to a time. The tempo and the pulse go on, and the bars before that beat stay. A
    /// beat that already is beat 1 changes nothing. The first beat of a section moves beat 1 of that section.
    /// </summary>
    public TempoMap RestartBar(long ms)
    {
        var start = Nearest(ms, 1);
        var index = IndexAt(start);
        var section = Sections[index];
        // The exact time of the beat. A rounded time would move all later beats. The end of the range counts, because a
        // beat before 0 that ends in .5 rounds down.
        var beats = BeatsBetween(start - 0.5, Math.BitIncrement(start + 0.5)).Take(1).ToList();
        if (beats is not [(var beat, false)]) return this;
        if (start <= section.StartMs || !BeatsBetween(section.StartMs - 0.5, start - 0.5).Any())
            return WithOffset(index, beat);
        List<TempoSection> list = [.. Sections];
        list.Insert(index + 1, new TempoSection(start, section.Bpm, beat, true));
        return new TempoMap(list, BeatsPerBar);
    }

    /// <summary>
    /// Makes one section from a time range, with beat 1 at its start and the BPM of the section that held the start.
    /// At the end of the range the old grid returns, with its BPM and its bars. Section starts inside the range go
    /// away. A range that reaches the song end needs no return. An empty range changes nothing.
    /// </summary>
    public TempoMap SplitRange(long fromMs, long toMs, long durationMs)
    {
        fromMs = Math.Max(0, fromMs);
        if (toMs <= fromMs) return this;
        List<TempoSection> list =
        [
            .. Sections.Where(s => s.StartMs < fromMs),
            new(fromMs, Sections[IndexAt(fromMs)].Bpm, fromMs)
        ];
        if (toMs < durationMs)
        {
            // Not a bar restart. A BPM change of the new section must not reach the part after it.
            list.Add(Sections[IndexAt(toMs)] with { StartMs = toMs, RestartsBar = false });
            list.AddRange(Sections.Where(s => s.StartMs > toMs));
        }
        return new TempoMap(list, BeatsPerBar);
    }

    /// <summary>
    /// Deletes a section. The section before it grows into the gap, or the next one if it was the first. If the next
    /// section has the same grid as the one before, the two become one. The only section stays.
    /// </summary>
    public TempoMap Remove(int index)
    {
        if (Sections.Count == 1) return this;
        List<TempoSection> list = [.. Sections];
        list.RemoveAt(index);
        if (index > 0 && index < list.Count && list[index].Bpm.Equals(list[index - 1].Bpm) &&
            list[index].OffsetMs.Equals(list[index - 1].OffsetMs))
            list.RemoveAt(index);
        return new TempoMap(list, BeatsPerBar);
    }

    /// <summary>One section for the whole song, with the BPM and beat 1 of the given section.</summary>
    public TempoMap Only(int index) => new([Sections[index]], BeatsPerBar);

    /// <summary>The shortest beat of the sections that overlap [fromMs, toMs].</summary>
    public double ShortestBeatMs(long fromMs, long toMs)
    {
        var last = IndexAt(toMs);
        var shortest = double.PositiveInfinity;
        for (var i = IndexAt(fromMs); i <= last; i++) shortest = Math.Min(shortest, _grids[i].BeatMs);
        return shortest;
    }

    /// <summary>
    /// The closest grid point of any section. Near a border it can lie in the neighbor section. Of two points at the
    /// same distance, the later one counts.
    /// </summary>
    public long Nearest(long ms, double division)
    {
        if (_grids.Length == 1) return _grids[0].Nearest(ms, division);
        var before = Previous(ms + 1, division);
        var after = Next(ms - 1, division);
        return ms - before < after - ms ? before : after;
    }

    public long Next(long ms, double division)
    {
        for (var i = IndexAt(ms); ; i++)
        {
            // The search in a later section starts just before its first ms, so that a point on the start counts.
            var point = _grids[i].Next(i == 0 ? ms : Math.Max(ms, Sections[i].StartMs - 1), division);
            if (i == _grids.Length - 1 || point < Sections[i + 1].StartMs) return point;
        }
    }

    public long Previous(long ms, double division)
    {
        for (var i = IndexAt(ms); ; i--)
        {
            var point = _grids[i].Previous(i == _grids.Length - 1 ? ms : Math.Min(ms, Sections[i + 1].StartMs),
                division);
            if (i == 0 || point >= Sections[i].StartMs) return point;
        }
    }

    public IEnumerable<(double Ms, bool IsBar)> BeatsBetween(double fromMs, double toMs)
    {
        for (var i = 0; i < _grids.Length; i++)
        {
            var (from, to) = Range(i, fromMs, toMs);
            if (from >= to) continue;
            foreach (var beat in _grids[i].BeatsBetween(from, to)) yield return beat;
        }
    }

    /// <summary>Every beat in [0, durationMs], rounded to ms.</summary>
    public IEnumerable<(long Ms, bool IsBar)> Beats(long durationMs) =>
        BeatsBetween(0, Math.BitIncrement(1.0 * durationMs)).Select(b => (BeatGrid.Round(b.Ms), b.IsBar));

    /// <summary>
    /// Every grid point of <paramref name="division"/> in [0, durationMs] that is not a beat, rounded to ms.
    /// </summary>
    public IEnumerable<long> Subdivisions(long durationMs, double division)
    {
        for (var i = 0; i < _grids.Length; i++)
        {
            var (from, to) = Range(i, 0, Math.BitIncrement(1.0 * durationMs));
            if (from >= to) continue;
            foreach (var ms in _grids[i].SubdivisionsBetween(from, to, division)) yield return ms;
        }
    }

    /// <summary>
    /// The part of [from, to) in a section. The borders sit 0.5 ms before the starts, because a point belongs to the
    /// section of its rounded time.
    /// </summary>
    private (double From, double To) Range(int index, double from, double to) =>
        (index == 0 ? from : Math.Max(from, Sections[index].StartMs - 0.5),
            index == Sections.Count - 1 ? to : Math.Min(to, Sections[index + 1].StartMs - 0.5));

    private TempoMap With(int index, TempoSection section) =>
        new(Sections.Select((s, i) => i == index ? section : s), BeatsPerBar);
}
