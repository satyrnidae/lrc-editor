// Maps between waveform pixel columns and song time for a fit-to-width view.
namespace LrcEditor.Core;

public static class WaveformGeometry
{
    public static long XToMs(int x, int width, long durationMs)
    {
        if (width <= 0 || durationMs <= 0) return 0;
        return Math.Clamp(x * durationMs / width, 0, durationMs);
    }

    /// <summary>
    /// Maps ticks to pixel columns with one tick per column. A bar tick replaces a beat tick in the same column.
    /// </summary>
    public static List<(int X, bool IsBar)> TickColumns(IEnumerable<(long Ms, bool IsBar)> ticks, int width,
        long durationMs) => TickColumns(ticks, width, WaveformView.Fit(durationMs));

    /// <summary>Same as the other overload for a zoomed view. Ticks outside the view are skipped.</summary>
    public static List<(int X, bool IsBar)> TickColumns(IEnumerable<(long Ms, bool IsBar)> ticks, int width,
        WaveformView view)
    {
        var result = new List<(int X, bool IsBar)>();
        foreach (var (ms, isBar) in ticks)
        {
            var x = view.MsToX(ms, width);
            if (x < 0 || x > width) continue;
            if (result.Count > 0 && result[^1].X == x)
            {
                if (isBar) result[^1] = (x, true);
                continue;
            }
            result.Add((x, isBar));
        }
        return result;
    }

    public static int MsToX(long ms, int width, long durationMs)
    {
        if (width <= 0 || durationMs <= 0) return 0;
        return (int)Math.Clamp(ms * width / durationMs, 0, width);
    }
}
