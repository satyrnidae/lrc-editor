// Picks the grid size from the waveform zoom, for the Auto entry of the Grid list.
namespace LrcEditor.Core;

public static class AdaptiveGrid
{
    /// <summary>Grid lines closer than this many pixels are too dense. Auto picks a coarser size.</summary>
    public const double MIN_SPACING_PX = 12;

    /// <summary>
    /// The finest size in GridSettings.DIVISIONS whose lines are at least MIN_SPACING_PX apart, for a view of spanMs
    /// on widthPx pixels. If no finer size fits, it gives 1 beat.
    /// </summary>
    public static double Pick(double beatMs, long spanMs, int widthPx)
    {
        if (widthPx <= 0 || spanMs <= 0) return 1;
        var pixelsPerBeat = beatMs * widthPx / spanMs;
        var best = 1.0;
        foreach (var division in GridSettings.DIVISIONS)
            if (division < best && division * pixelsPerBeat >= MIN_SPACING_PX) best = division;
        return best;
    }

    /// <summary>The size to use: Pick for Auto, otherwise the fixed size.</summary>
    public static double Resolve(double division, double beatMs, long spanMs, int widthPx) =>
        GridSettings.IsAuto(division) ? Pick(beatMs, spanMs, widthPx) : division;
}
