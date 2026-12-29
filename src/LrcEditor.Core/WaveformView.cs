// The part of the song shown in the waveform pane: a start time and a span, with zoom, scroll and paging rules.
namespace LrcEditor.Core;

public sealed record WaveformView(long StartMs, long SpanMs)
{
    public const long MIN_SPAN_MS = 2000;

    /// <summary>Paging puts the playhead this fraction of the span from the left edge.</summary>
    private const double PAGE_LEAD = 0.1;

    /// <summary>
    /// The speed of a pan at the edge, in spans per second: at the edge, for each pixel past it, and the highest one.
    /// </summary>
    private const double EDGE_SPEED = 0.25;
    private const double EDGE_SPEED_PER_PIXEL = 0.01;
    private const double MAX_EDGE_SPEED = 2;

    public static WaveformView Fit(long durationMs) => new(0, Math.Max(1, durationMs));

    public bool IsZoomed(long durationMs) => SpanMs < durationMs;

    public long XToMs(int x, int width) =>
        width <= 0 ? StartMs : StartMs + Math.Clamp((long)x, 0, width) * SpanMs / width;

    /// <summary>Pixel column of a time. A time outside the view gives a value below 0 or above the width.</summary>
    public int MsToX(long ms, int width) =>
        width <= 0 ? 0 : (int)Math.Clamp((ms - StartMs) * width / SpanMs, int.MinValue / 2, int.MaxValue / 2);

    /// <summary>
    /// Divides the span by <paramref name="factor"/> (above 1 zooms in) and keeps the time at pixel
    /// <paramref name="x"/> in place. The span stays between <paramref name="minSpanMs"/> and the song duration.
    /// </summary>
    public WaveformView ZoomAt(double factor, int x, int width, long durationMs, long minSpanMs = MIN_SPAN_MS)
    {
        var anchorMs = XToMs(x, width);
        var fraction = width <= 0 ? 0 : Math.Clamp((double)x / width, 0, 1);
        var span = (long)Math.Round(SpanMs / factor);
        span = Math.Min(Math.Max(span, minSpanMs), Math.Max(1, durationMs));
        return Clamped((long)Math.Round(anchorMs - fraction * span), span, durationMs);
    }

    public WaveformView ScrollBy(long deltaMs, long durationMs) => Clamped(StartMs + deltaMs, SpanMs, durationMs);

    public WaveformView ScrollTo(long startMs, long durationMs) => Clamped(startMs, SpanMs, durationMs);

    /// <summary>
    /// Scrolls so that a time is at a pixel column, as far as the song permits. A pan keeps the time under the pointer.
    /// The column can be outside the view, because a drag can leave it.
    /// </summary>
    public WaveformView PanTo(long ms, int x, int width, long durationMs) =>
        width <= 0 ? this : Clamped(ms - x * SpanMs / width, SpanMs, durationMs);

    /// <summary>
    /// True if a pointer column is outside the view or on its first or last column. The edge columns count, because the
    /// pointer cannot go past the side of the screen.
    /// </summary>
    public static bool IsAtEdge(int x, int width) => x <= 0 || x >= width - 1;

    /// <summary>
    /// Scrolls toward a pointer that is at an edge or past it. The scroll is faster if the pointer is farther away.
    /// </summary>
    public WaveformView PanAtEdge(int x, int width, long elapsedMs, long durationMs)
    {
        if (!IsAtEdge(x, width)) return this;
        var past = x <= 0 ? -x : x - (width - 1);
        var speed = Math.Min(MAX_EDGE_SPEED, EDGE_SPEED + past * EDGE_SPEED_PER_PIXEL);
        var distance = (long)Math.Ceiling(speed * SpanMs * elapsedMs / 1000);
        return ScrollBy(x <= 0 ? -distance : distance, durationMs);
    }

    /// <summary>
    /// Returns this view if the position is inside it. Otherwise pages so that the position is 10 % of the span from
    /// the left edge.
    /// </summary>
    public WaveformView EnsureVisible(long positionMs, long durationMs)
    {
        if (positionMs >= StartMs && positionMs < StartMs + SpanMs) return this;
        return Clamped(positionMs - (long)(SpanMs * PAGE_LEAD), SpanMs, durationMs);
    }

    /// <summary>
    /// Pages only when the playhead moves from inside the view to outside it, by playback or by a seek. A playhead
    /// that was already outside, for example after the user scrolled away, leaves the view where it is.
    /// </summary>
    public WaveformView Follow(long oldPositionMs, long newPositionMs, long durationMs) =>
        Contains(oldPositionMs) ? EnsureVisible(newPositionMs, durationMs) : this;

    private bool Contains(long positionMs) => positionMs >= StartMs && positionMs < StartMs + SpanMs;

    private static WaveformView Clamped(long start, long span, long durationMs)
    {
        span = Math.Clamp(span, 1, Math.Max(1, durationMs));
        return new WaveformView(Math.Clamp(start, 0, Math.Max(0, durationMs - span)), span);
    }
}
