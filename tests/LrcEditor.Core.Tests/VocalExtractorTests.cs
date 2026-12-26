// Tests for VocalExtractor: the stereo invert keeps center sound, removes side sound and low bass, and resamples.

namespace LrcEditor.Core.Tests;

public sealed class VocalExtractorTests
{
    private const int Rate = 44100;

    private static float[] Stereo(int seconds, Func<double, (double L, double R)> f)
    {
        var data = new float[seconds * Rate * 2];
        for (var i = 0; i < seconds * Rate; i++)
        {
            var (l, r) = f((double)i / Rate);
            data[2 * i] = (float)l;
            data[2 * i + 1] = (float)r;
        }
        return data;
    }

    /// <summary>Goertzel amplitude estimate at one frequency over the middle half of the signal.</summary>
    private static double ToneLevel(float[] x, double hz, int rate = VocalExtractor.OutputRate)
    {
        int from = x.Length / 4, to = 3 * x.Length / 4;
        double w = 2 * Math.PI * hz / rate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (var i = from; i < to; i++)
        {
            var s0 = x[i] + c * s1 - s2;
            s2 = s1;
            s1 = s0;
        }
        return Math.Sqrt(s1 * s1 + s2 * s2 - c * s1 * s2) / (to - from);
    }

    private static float[] Run(float[] data, int channels) =>
        VocalExtractor.Extract(new ArraySampleProvider(data, channels, Rate), null, CancellationToken.None);

    [Fact]
    public void Extract_KeepsCenterRemovesHardPanned()
    {
        // Center 440 Hz in both channels; 3000 Hz only in the left channel.
        var v = Run(Stereo(3, t => (0.3 * Math.Sin(2 * Math.PI * 440 * t) + 0.3 * Math.Sin(2 * Math.PI * 3000 * t),
            0.3 * Math.Sin(2 * Math.PI * 440 * t))), 2);
        Assert.InRange(v.Length, 3 * 16000 - 512, 3 * 16000 + 512);
        Assert.True(ToneLevel(v, 3000) < 0.1 * ToneLevel(v, 440), $"{ToneLevel(v, 3000)} vs {ToneLevel(v, 440)}");
    }

    [Fact]
    public void Extract_RemovesBelow120Hz()
    {
        // Both tones in the center, with a little side noise so that the subtraction path runs.
        var v = Run(Stereo(3, t => (0.3 * Math.Sin(2 * Math.PI * 60 * t) + 0.3 * Math.Sin(2 * Math.PI * 1000 * t)
                + 0.01 * Math.Sin(2 * Math.PI * 5000 * t),
            0.3 * Math.Sin(2 * Math.PI * 60 * t) + 0.3 * Math.Sin(2 * Math.PI * 1000 * t))), 2);
        Assert.True(ToneLevel(v, 60) < 0.1 * ToneLevel(v, 1000), $"{ToneLevel(v, 60)} vs {ToneLevel(v, 1000)}");
    }

    [Fact]
    public void Extract_Subtraction_KeepsCenterLevel()
    {
        // Center 440 Hz at amplitude 0.3 (Goertzel level 0.15) plus a hard-panned 3000 Hz tone.
        var v = Run(Stereo(3, t => (0.3 * Math.Sin(2 * Math.PI * 440 * t) + 0.3 * Math.Sin(2 * Math.PI * 3000 * t),
            0.3 * Math.Sin(2 * Math.PI * 440 * t))), 2);
        Assert.InRange(ToneLevel(v, 440), 0.12, 0.18);
    }

    [Fact]
    public void Extract_IdenticalChannels_PassesMid()
    {
        var v = Run(Stereo(2, t => (0.5 * Math.Sin(2 * Math.PI * 500 * t), 0.5 * Math.Sin(2 * Math.PI * 500 * t))), 2);
        Assert.InRange(ToneLevel(v, 500), 0.2, 0.3);
    }

    [Fact]
    public void Extract_Mono_Resamples()
    {
        var v = Run(new float[Rate * 2], 1);
        Assert.InRange(v.Length, 32000 - 512, 32000 + 512);
    }

    [Fact]
    public void Extract_ReportsProgressToOne()
    {
        var last = 0.0;
        var progress = new SyncProgress(p => last = p);
        VocalExtractor.Extract(new ArraySampleProvider(Stereo(1, t => (Math.Sin(t * 3000), 0)), 2, Rate), progress,
            CancellationToken.None);
        Assert.Equal(1.0, last, 3);
    }

    [Fact]
    public void Extract_Canceled_Throws() =>
        Assert.ThrowsAny<OperationCanceledException>(() => VocalExtractor.Extract(
            new ArraySampleProvider(new float[Rate * 4], 2, Rate), null, new CancellationToken(true)));

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
