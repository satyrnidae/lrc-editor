// Tests for PeakCalculator bucket min/max and WaveformGeometry pixel/time mapping.

using NAudio.Wave;

namespace LrcEditor.Core.Tests;

internal sealed class ArraySampleProvider(float[] data, int channels = 1, int rate = 44100) : ISampleProvider
{
    private int _pos;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);

    /// <summary>The next sample to read. Setting it stands in for a seek.</summary>
    public int Position { get => _pos; set => _pos = value; }

    public int Read(Span<float> buffer)
    {
        var n = Math.Min(buffer.Length, data.Length - _pos);
        data.AsSpan(_pos, n).CopyTo(buffer);
        _pos += n;
        return n;
    }
}

public class PeakCalculatorTests
{
    [Fact]
    public void FromMono_SplitsSamplesIntoBuckets()
    {
        var p = PeakCalculator.FromMono([0.1f, -0.2f, 0.3f, -0.4f], 2);
        Assert.Equal([-0.2f, -0.4f], p.Min);
        Assert.Equal([0.1f, 0.3f], p.Max);
    }

    [Fact]
    public void FromMono_Empty_GivesZeroBuckets() =>
        Assert.Equal([0f, 0f], PeakCalculator.FromMono([], 2).Max);

    [Fact]
    public void Constant_GivesConstantPeaks()
    {
        var p = PeakCalculator.Compute(new ArraySampleProvider([.. Enumerable.Repeat(0.5f, 1000)]), 1000, 10, null, CancellationToken.None);
        Assert.All(p.Min, v => Assert.Equal(0.5f, v));
        Assert.All(p.Max, v => Assert.Equal(0.5f, v));
    }

    [Fact]
    public void Spike_LandsInItsBucket()
    {
        var data = new float[1000];
        data[505] = 1f;
        var p = PeakCalculator.Compute(new ArraySampleProvider(data), 1000, 10, null, CancellationToken.None);
        Assert.Equal(1f, p.Max[5]);
        Assert.All(p.Max.Where((_, i) => i != 5), v => Assert.True(v < 1f));
    }

    [Fact]
    public void Stereo_UsesBothChannels()
    {
        var data = new float[200];
        data[101] = -0.8f; // frame 50, right channel
        var p = PeakCalculator.Compute(new ArraySampleProvider(data, 2), 100, 2, null, CancellationToken.None);
        Assert.Equal(-0.8f, p.Min[1]);
    }

    [Fact]
    public void FewerFramesThanBuckets_DoesNotThrow()
    {
        var p = PeakCalculator.Compute(new ArraySampleProvider(new float[5]), 5, 10, null, CancellationToken.None);
        Assert.Equal(10, p.Max.Length);
    }

    [Fact]
    public void Cancelled_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            PeakCalculator.Compute(new ArraySampleProvider(new float[10000]), 10000, 10, null, cts.Token));
    }

    [Fact]
    public void Progress_EndsAtOne()
    {
        double last = -1;
        var progress = new SyncProgress(v => last = v);
        PeakCalculator.Compute(new ArraySampleProvider(new float[10000]), 10000, 10, progress, CancellationToken.None);
        Assert.Equal(1.0, last);
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}

public class WaveformGeometryTests
{
    [Fact]
    public void TickColumns_BarWinsSharedPixel()
    {
        // Width 10 over 1000 ms: 100 ms per pixel. Beats at 0 and 40 share x 0; the bar at 40 must win.
        var ticks = WaveformGeometry.TickColumns([(0L, false), (40L, true), (500L, false)], 10, 1000);
        Assert.Equal([(0, true), (5, false)], ticks);
    }

    [Fact]
    public void TickColumns_FirstTickKeptWhenNoBar()
    {
        var ticks = WaveformGeometry.TickColumns([(0L, false), (40L, false)], 10, 1000);
        Assert.Equal([(0, false)], ticks);
    }

    [Theory]
    [InlineData(0, 100, 60000, 0)]
    [InlineData(50, 100, 60000, 30000)]
    [InlineData(-5, 100, 60000, 0)]
    [InlineData(500, 100, 60000, 60000)]
    [InlineData(10, 100, 0, 0)]
    [InlineData(10, 0, 60000, 0)]
    public void XToMs_MapsAndClamps(int x, int width, long duration, long expected) =>
        Assert.Equal(expected, WaveformGeometry.XToMs(x, width, duration));

    [Fact]
    public void MsToX_Maps() => Assert.Equal(50, WaveformGeometry.MsToX(30000, 100, 60000));
}
