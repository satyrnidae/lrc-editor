// The grid operations that snap, the playhead steps, the waveform and the metronome use.
namespace LrcEditor.Core;

public interface IBeatGrid
{
    /// <summary>The grid point closest to <paramref name="ms"/>, rounded to ms.</summary>
    long Nearest(long ms, double division);

    /// <summary>First grid point more than 0.5 ms after <paramref name="ms"/>, rounded to ms.</summary>
    long Next(long ms, double division);

    /// <summary>Last grid point more than 0.5 ms before <paramref name="ms"/>, rounded to ms.</summary>
    long Previous(long ms, double division);

    /// <summary>Every beat in [fromMs, toMs), not rounded.</summary>
    IEnumerable<(double Ms, bool IsBar)> BeatsBetween(double fromMs, double toMs);
}
