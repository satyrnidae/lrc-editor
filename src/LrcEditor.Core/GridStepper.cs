// Grid steps and line steps for the transport. A back step soon after the previous step continues from that step's
// target, so repeated back presses during playback do not land on the same grid point again.
namespace LrcEditor.Core;

public sealed class GridStepper(Func<long> clockMs)
{
    /// <summary>A back step within this time after the previous step continues from the previous target.</summary>
    public const long RECENCY_WINDOW_MS = 1000;

    /// <summary>Allowed difference between the played time and the measured playhead movement.</summary>
    private const long TOLERANCE_MS = 150;

    private long? _lastTarget;
    private long _lastTimeMs;

    public GridStepper() : this(() => Environment.TickCount64)
    {
    }

    /// <summary>A step to the previous or next grid point.</summary>
    public long? Step(long position, IBeatGrid grid, double division, bool forward, long durationMs) =>
        Step(position, forward, start => Quantizer.StepTarget(start, grid, division, forward, durationMs));

    /// <summary>
    /// Returns the seek target, or null for no move. targetFrom gives the target from a start point. A back step uses
    /// the previous target as its start point if the previous step was less than <see cref="RECENCY_WINDOW_MS"/> ago
    /// and the playhead moved forward from that target by no more than the elapsed time. A seek to another place in
    /// between fails the second check.
    /// </summary>
    public long? Step(long position, bool forward, Func<long, long?> targetFrom)
    {
        var now = clockMs();
        var start = position;
        if (!forward && _lastTarget is { } last)
        {
            var elapsed = now - _lastTimeMs;
            var moved = position - last;
            if (elapsed <= RECENCY_WINDOW_MS && moved >= 0 && moved <= elapsed + TOLERANCE_MS) start = last;
        }
        var target = targetFrom(start);
        if (target is not null)
        {
            _lastTarget = target;
            _lastTimeMs = now;
        }
        return target;
    }
}
