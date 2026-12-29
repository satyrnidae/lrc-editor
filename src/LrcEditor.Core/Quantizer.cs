// Moves lyric line times onto the nearest beat grid point, clamped to the song.
namespace LrcEditor.Core;

public static class Quantizer
{
    public static long Snap(long ms, IBeatGrid grid, double division, long durationMs) =>
        Math.Clamp(grid.Nearest(ms, division), 0, Math.Max(0, durationMs));

    /// <summary>
    /// Previous or next grid point from <paramref name="position"/>. Null if that point is before 0 or after the
    /// song end, so a step at the edge of the song does not move the playhead.
    /// </summary>
    public static long? StepTarget(long position, IBeatGrid grid, double division, bool forward, long durationMs)
    {
        var target = forward ? grid.Next(position, division) : grid.Previous(position, division);
        return target < 0 || target > durationMs ? null : target;
    }

    /// <summary>
    /// Snaps the given rows. Rows are processed in ascending original order, so lines that land on the same
    /// time keep their old order. Returns the new indices of the given lines, ascending.
    /// </summary>
    public static IReadOnlyList<int> Apply(LyricDocument doc, IEnumerable<int> rows, IBeatGrid grid, double division,
        long durationMs)
    {
        // Lines are tracked by reference, because equal records can repeat and indices shift on each move.
        var targets = rows.Where(r => r >= 0 && r < doc.Lines.Count).Distinct().Order()
            .Select(r => doc.Lines[r]).ToList();
        var moved = new List<LyricLine>(targets.Count);
        foreach (var line in targets)
        {
            var index = IndexOf(doc, line);
            // Every target is reinserted, also when its time does not change. A line that is already on the grid
            // point then goes after the earlier targets that moved onto the same point.
            index = doc.SetTime(index, Snap(line.TimeMs, grid, division, durationMs));
            moved.Add(doc.Lines[index]);
        }
        return [..moved.Select(l => IndexOf(doc, l)).Order()];
    }

    private static int IndexOf(LyricDocument doc, LyricLine line)
    {
        for (var i = 0; i < doc.Lines.Count; i++)
            if (ReferenceEquals(doc.Lines[i], line)) return i;
        throw new InvalidOperationException("Line not found in document.");
    }
}
