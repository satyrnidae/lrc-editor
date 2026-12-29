// The beat grid lines of a waveform, for the main window and the Set word timings window.
using LrcEditor.Core;

namespace LrcEditor;

public static class WaveformTicks
{
    private static readonly Color BEAT_TICK = Color.FromArgb(62, 62, 62);
    private static readonly Color BAR_TICK = Color.FromArgb(115, 115, 115);
    private static readonly Color SUB_TICK = Color.FromArgb(44, 44, 44);

    // Grid lines between beats closer than this many pixels are not drawn, so a zoomed-out view stays readable. A lower
    // limit for Auto also lowers this one, so that the lines show each place that snapping uses.
    private const double MIN_SUB_SPACING_PX = 4;

    /// <summary>
    /// The grid size in beats that a waveform shows. For Auto it follows the zoom: the finest size whose lines are at
    /// least minSpacingPx apart. A fixed size stays as it is.
    /// </summary>
    public static double EffectiveDivision(TempoMap? grid, double division, WaveformView view, int width,
        double minSpacingPx = AdaptiveGrid.MIN_SPACING_PX) =>
        grid is null
            ? GridSettings.IsAuto(division) ? 1 : division
            : AdaptiveGrid.Resolve(division, grid.ShortestBeatMs(view.StartMs, view.StartMs + view.SpanMs),
                view.SpanMs, width, minSpacingPx);

    /// <summary>
    /// Thin beat ticks and brighter bar ticks, over dim lines between the beats. A bar tick wins a pixel column that a
    /// beat tick shares.
    /// </summary>
    public static void Draw(Graphics g, TempoMap? grid, double division, WaveformView view, long durationMs, int width,
        int top, int bottom, double minSpacingPx = AdaptiveGrid.MIN_SPACING_PX)
    {
        if (grid is null || durationMs <= 0) return;
        var size = EffectiveDivision(grid, division, view, width, minSpacingPx);
        var beatMs = grid.ShortestBeatMs(view.StartMs, view.StartMs + view.SpanMs);
        if (size < 1 && beatMs * size * width / Math.Max(1, view.SpanMs) >= Math.Min(MIN_SUB_SPACING_PX, minSpacingPx))
        {
            using var subPen = new Pen(SUB_TICK);
            var points = grid.Subdivisions(durationMs, size).Select(ms => (ms, false));
            foreach (var (x, _) in WaveformGeometry.TickColumns(points, width, view))
                g.DrawLine(subPen, x, top, x, bottom);
        }
        using var beatPen = new Pen(BEAT_TICK);
        using var barPen = new Pen(BAR_TICK);
        foreach (var (x, isBar) in WaveformGeometry.TickColumns(grid.Beats(durationMs), width, view))
            g.DrawLine(isBar ? barPen : beatPen, x, top, x, bottom);
    }
}
