// The part of the song shown in the waveform pane: a start time and a span, with zoom, scroll and paging rules.
namespace LrcEditor.Core;

public sealed record WaveformView(long StartMs, long SpanMs)
{
    public const long MIN_SPAN_MS = 2000;

    /// <summary>Paging puts the playhead this fraction of the span from the left edge.</summary>
    private const double PAGE_LEAD = 0.1;

    public static WaveformView Fit(long durationMs) => new(0, Math.Max(1, durationMs));

    public bool IsZoomed(long durationMs) => SpanMs < durationMs;

    public long XToMs(int x, int width) =>
        width <= 0 ? StartMs : StartMs + Math.Clamp((long)x, 0, width) * SpanMs / width;

    /// <summary>Pixel column of a time. A time outside the view gives a value below 0 or above the width.</summary>
    public int MsToX(long ms, int width) =>
        width <= 0 ? 0 : (int)Math.Clamp((ms - StartMs) * width / SpanMs, int.MinValue / 2, int.MaxValue / 2);

    /// <summary>
    /// Divides the span by <paramref name="factor"/> (above 1 zooms in) and keeps the time at pixel
    /// <paramref name="x"/> in place. The span stays between <see cref="MIN_SPAN_MS"/> and the song duration.
    /// </summary>
    public WaveformView ZoomAt(double factor, int x, int width, long durationMs)
    {
        var anchorMs = XToMs(x, width);
        var fraction = width <= 0 ? 0 : Math.Clamp((double)x / width, 0, 1);
        var span = (long)Math.Round(SpanMs / factor);
        span = Math.Min(Math.Max(span, MIN_SPAN_MS), Math.Max(1, durationMs));
        return Clamped((long)Math.Round(anchorMs - fraction * span), span, durationMs);
    }

    public WaveformView ScrollBy(long deltaMs, long durationMs) => Clamped(StartMs + deltaMs, SpanMs, durationMs);

    public WaveformView ScrollTo(long startMs, long durationMs) => Clamped(startMs, SpanMs, durationMs);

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
