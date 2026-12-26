// Tap tempo: the user taps a button on each beat, and the BPM comes from the time between taps.
namespace LrcEditor.Core;

public sealed class TapTempo
{
    /// <summary>A longer pause between taps starts a new count.</summary>
    private const long RESTART_MS = 2000;

    /// <summary>Only the last taps count, so that the BPM follows a change of the tapped tempo.</summary>
    private const int MAX_TAPS = 8;

    private readonly List<long> _taps = [];

    /// <summary>
    /// Adds a tap at a clock time in ms. Returns the BPM from the average interval of the counted taps, or null until
    /// there are two taps.
    /// </summary>
    public double? Tap(long ms)
    {
        if (_taps.Count > 0 && (ms - _taps[^1] > RESTART_MS || ms <= _taps[^1])) _taps.Clear();
        _taps.Add(ms);
        if (_taps.Count > MAX_TAPS) _taps.RemoveAt(0);
        if (_taps.Count < 2) return null;
        return 60000.0 * (_taps.Count - 1) / (_taps[^1] - _taps[0]);
    }
}
