// Fixed-tempo beat grid. Grid points for division d are OffsetMs + k * BeatMs * d for any integer k.
namespace LrcEditor.Core;

public sealed record BeatGrid : IBeatGrid
{
    public BeatGrid(double bpm, double offsetMs)
    {
        if (!double.IsFinite(bpm) || bpm <= 0) throw new ArgumentOutOfRangeException(nameof(bpm), bpm, "BPM must be above 0.");
        if (!double.IsFinite(offsetMs)) throw new ArgumentOutOfRangeException(nameof(offsetMs), offsetMs, "Offset must be finite.");
        Bpm = bpm;
        OffsetMs = offsetMs;
    }

    public double Bpm { get; }

    /// <summary>Beats in one bar, from the time signature. Default 4.</summary>
    public int BeatsPerBar
    {
        get;
        init => field = value >= 1 ? value
            : throw new ArgumentOutOfRangeException(nameof(BeatsPerBar), value, "A bar needs at least 1 beat.");
    } = 4;

    /// <summary>Time of one bar start (beat 1).</summary>
    public double OffsetMs { get; }

    public double BeatMs => 60000.0 / Bpm;

    public long Nearest(long ms, double division)
    {
        var step = Step(division);
        return Round(OffsetMs + Math.Round((ms - OffsetMs) / step) * step);
    }

    /// <summary>First grid point more than 0.5 ms after <paramref name="ms"/>, rounded to ms.</summary>
    public long Next(long ms, double division)
    {
        var step = Step(division);
        return Round(OffsetMs + (Math.Floor((ms + 0.5 - OffsetMs) / step) + 1) * step);
    }

    /// <summary>Last grid point more than 0.5 ms before <paramref name="ms"/>, rounded to ms.</summary>
    public long Previous(long ms, double division)
    {
        var step = Step(division);
        return Round(OffsetMs + (Math.Ceiling((ms - 0.5 - OffsetMs) / step) - 1) * step);
    }

    /// <summary>
    /// Every beat in [0, durationMs]. A beat is a bar start when its index from the offset is a multiple of
    /// <see cref="BeatsPerBar"/>.
    /// </summary>
    public IEnumerable<(long Ms, bool IsBar)> Beats(long durationMs)
    {
        var first = (long)Math.Ceiling(-OffsetMs / BeatMs);
        var last = (long)Math.Floor((durationMs - OffsetMs) / BeatMs);
        for (var k = first; k <= last; k++) yield return (Round(OffsetMs + k * BeatMs), IsBarIndex(k));
    }

    /// <summary>Every beat in [fromMs, toMs), not rounded.</summary>
    public IEnumerable<(double Ms, bool IsBar)> BeatsBetween(double fromMs, double toMs)
    {
        var first = (long)Math.Ceiling((fromMs - OffsetMs) / BeatMs);
        for (var k = first; OffsetMs + k * BeatMs < toMs; k++) yield return (OffsetMs + k * BeatMs, IsBarIndex(k));
    }

    /// <summary>
    /// Every grid point of <paramref name="division"/> in [0, durationMs] that is not a beat, rounded to ms. The
    /// waveform draws these as faint lines between the beat lines. A division of 1 or more gives none.
    /// </summary>
    public IEnumerable<long> Subdivisions(long durationMs, double division)
    {
        var step = Step(division);
        // The number of grid points in one beat. A division that does not split the beat evenly gives no points.
        var perBeat = (long)Math.Round(1 / division);
        if (perBeat <= 1) yield break;
        var first = (long)Math.Ceiling(-OffsetMs / step);
        var last = (long)Math.Floor((durationMs - OffsetMs) / step);
        for (var k = first; k <= last; k++)
            if ((k % perBeat + perBeat) % perBeat != 0) yield return Round(OffsetMs + k * step);
    }

    /// <summary>Like <see cref="Subdivisions"/>, for the points in [fromMs, toMs).</summary>
    public IEnumerable<long> SubdivisionsBetween(double fromMs, double toMs, double division)
    {
        var step = Step(division);
        var perBeat = (long)Math.Round(1 / division);
        if (perBeat <= 1) yield break;
        for (var k = (long)Math.Ceiling((fromMs - OffsetMs) / step); OffsetMs + k * step < toMs; k++)
            if (k % perBeat != 0) yield return Round(OffsetMs + k * step);
    }

    private bool IsBarIndex(long k) => (k % BeatsPerBar + BeatsPerBar) % BeatsPerBar == 0;

    private double Step(double division)
    {
        if (!double.IsFinite(division) || division <= 0)
            throw new ArgumentOutOfRangeException(nameof(division), division, "Division must be above 0.");
        return BeatMs * division;
    }

    internal static long Round(double ms) => (long)Math.Round(ms, MidpointRounding.AwayFromZero);
}
