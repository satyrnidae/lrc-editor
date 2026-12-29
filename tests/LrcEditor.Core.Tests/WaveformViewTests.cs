// Tests for WaveformView (zoom, scroll, paging, pixel mapping) and PeakData.Range.

namespace LrcEditor.Core.Tests;

public sealed class WaveformViewTests
{
    private const long DURATION = 60000;

    [Fact]
    public void Fit_ShowsWholeSong() => Assert.Equal(new WaveformView(0, DURATION), WaveformView.Fit(DURATION));

    [Fact]
    public void Mapping_UsesStartAndSpan()
    {
        var v = new WaveformView(10000, 2000);
        Assert.Equal(11000, v.XToMs(100, 200));
        Assert.Equal(100, v.MsToX(11000, 200));
        Assert.True(v.MsToX(9000, 200) < 0);
        Assert.True(v.MsToX(13000, 200) > 200);
    }

    [Fact]
    public void ZoomAt_KeepsTimeUnderPointer()
    {
        var v = WaveformView.Fit(DURATION).ZoomAt(2, 150, 600, DURATION);
        Assert.Equal(new WaveformView(7500, 30000), v);
        Assert.Equal(15000, v.XToMs(150, 600));
    }

    [Fact]
    public void ZoomAt_ClampsToMinimumSpan()
    {
        var v = WaveformView.Fit(DURATION).ZoomAt(1000, 300, 600, DURATION);
        Assert.Equal(WaveformView.MIN_SPAN_MS, v.SpanMs);
        Assert.Equal(29000, v.StartMs);
    }

    [Fact]
    public void ZoomAt_OutPastWholeSong_Fits() =>
        Assert.Equal(WaveformView.Fit(DURATION), new WaveformView(20000, 10000).ZoomAt(0.01, 300, 600, DURATION));

    [Fact]
    public void ZoomAt_NearEnd_StaysInsideSong()
    {
        var v = new WaveformView(50000, 10000).ZoomAt(0.5, 600, 600, DURATION);
        Assert.Equal(new WaveformView(40000, 20000), v);
    }

    [Fact]
    public void ZoomAt_ShortSong_SpanIsDuration()
    {
        var v = WaveformView.Fit(1500).ZoomAt(4, 10, 100, 1500);
        Assert.Equal(new WaveformView(0, 1500), v);
    }

    [Fact]
    public void ScrollBy_Clamps()
    {
        var v = new WaveformView(10000, 20000);
        Assert.Equal(new WaveformView(15000, 20000), v.ScrollBy(5000, DURATION));
        Assert.Equal(new WaveformView(0, 20000), v.ScrollBy(-50000, DURATION));
        Assert.Equal(new WaveformView(40000, 20000), v.ScrollBy(90000, DURATION));
    }

    [Fact]
    public void ScrollTo_Clamps() => Assert.Equal(new WaveformView(40000, 20000),
        new WaveformView(0, 20000).ScrollTo(55000, DURATION));

    [Fact]
    public void EnsureVisible_Inside_NoChange()
    {
        var v = new WaveformView(10000, 20000);
        Assert.Equal(v, v.EnsureVisible(15000, DURATION));
    }

    [Fact]
    public void EnsureVisible_PastRightEdge_PagesWithPlayheadNearLeft() =>
        Assert.Equal(new WaveformView(28000, 20000), new WaveformView(10000, 20000).EnsureVisible(30000, DURATION));

    [Fact]
    public void EnsureVisible_BeforeLeftEdge_Pages() =>
        Assert.Equal(new WaveformView(3000, 20000), new WaveformView(10000, 20000).EnsureVisible(5000, DURATION));

    [Fact]
    public void EnsureVisible_NearEnd_Clamps() =>
        Assert.Equal(new WaveformView(40000, 20000), new WaveformView(10000, 20000).EnsureVisible(59000, DURATION));

    [Fact]
    public void Follow_PlayheadCrossesRightEdge_Pages() =>
        Assert.Equal(new WaveformView(28000, 20000), new WaveformView(10000, 20000).Follow(29990, 30000, DURATION));

    [Fact]
    public void Follow_PlayheadAlreadyOutside_KeepsView()
    {
        // The user scrolled away from the playhead; playback continues outside the view.
        var v = new WaveformView(40000, 20000);
        Assert.Equal(v, v.Follow(5000, 5030, DURATION));
    }

    [Fact]
    public void Follow_SeekFromInsideToOutside_Pages() =>
        Assert.Equal(new WaveformView(3000, 20000), new WaveformView(10000, 20000).Follow(15000, 5000, DURATION));

    [Fact]
    public void Follow_StaysInside_KeepsView()
    {
        var v = new WaveformView(10000, 20000);
        Assert.Equal(v, v.Follow(15000, 15030, DURATION));
    }

    [Fact]
    public void IsZoomed() =>
        Assert.True(new WaveformView(0, 20000).IsZoomed(DURATION) && !WaveformView.Fit(DURATION).IsZoomed(DURATION));

    [Theory]
    [InlineData(12500, 25, 10000)]
    [InlineData(12500, 75, 5000)]
    [InlineData(12500, -50, 17500)]
    [InlineData(1000, 90, 0)]
    public void PanTo_PutsTheTimeAtTheColumn(long ms, int x, long start)
    {
        Assert.Equal(new WaveformView(start, 10000), new WaveformView(10000, 10000).PanTo(ms, x, 100, DURATION));
    }

    [Theory]
    [InlineData(50, 10000)]
    [InlineData(99, 10250)]
    [InlineData(0, 9750)]
    [InlineData(174, 11000)]
    [InlineData(-75, 9000)]
    [InlineData(5000, 12000)]
    public void PanAtEdge_IsFasterFartherAway(int x, long start) =>
        Assert.Equal(new WaveformView(start, 10000), new WaveformView(10000, 10000).PanAtEdge(x, 100, 100, DURATION));

    [Fact]
    public void PanAtEdge_StopsAtTheSongEnds()
    {
        Assert.Equal(0, new WaveformView(10, 10000).PanAtEdge(-500, 100, 100, DURATION).StartMs);
        Assert.Equal(DURATION - 10000,
            new WaveformView(DURATION - 10010, 10000).PanAtEdge(900, 100, 100, DURATION).StartMs);
    }

    [Fact]
    public void TickColumns_ViewSkipsTicksOutside()
    {
        var v = new WaveformView(1000, 1000);
        var ticks = WaveformGeometry.TickColumns([(500L, true), (1000L, false), (1500L, true), (2500L, false)], 10, v);
        Assert.Equal([(0, false), (5, true)], ticks);
    }
}

public sealed class PeakRangeTests
{
    private static readonly PeakData P = new([-0.1f, -0.5f, -0.2f, -0.3f], [0.2f, 0.4f, 0.9f, 0.1f]);

    [Fact] public void Range_TakesMinAndMaxAcrossBuckets() => Assert.Equal((-0.5f, 0.9f), P.Range(1, 3));

    [Fact] public void Range_EmptyRange_UsesStartBucket() => Assert.Equal((-0.2f, 0.9f), P.Range(2, 2));

    [Fact] public void Range_ClampsToBounds() => Assert.Equal((-0.3f, 0.1f), P.Range(9, 12));

    [Fact] public void Range_NegativeStart_Clamps() => Assert.Equal((-0.1f, 0.2f), P.Range(-3, 1));
}
