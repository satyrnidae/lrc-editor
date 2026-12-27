// Tests for BeatDetector on synthetic click tracks, silence, short audio and cancellation.

namespace LrcEditor.Core.Tests;

public sealed class BeatDetectorTests
{
    private const int RATE = 44100;

    /// <summary>Mono signal with a 10 ms 1 kHz burst at each beat and silence between.</summary>
    private static float[] Clicks(double bpm, double offsetMs, double seconds, int rate = RATE)
    {
        var data = new float[(int)(seconds * rate)];
        var beat = 60000.0 / bpm;
        var burst = rate / 100;
        for (var t = offsetMs; t < seconds * 1000; t += beat)
        {
            var start = (int)(t * rate / 1000);
            for (var i = 0; i < burst && start + i < data.Length; i++)
                data[start + i] = 0.8f * (float)Math.Sin(2 * Math.PI * 1000 * i / rate);
        }
        return data;
    }

    [Theory]
    [InlineData(120, 250)]
    [InlineData(95, 100)]
    [InlineData(170, 40)]
    [InlineData(72, 600)]
    public void Detect_ClickTrack_FindsTempoAndPhase(double bpm, double offset)
    {
        var data = Clicks(bpm, offset, 30);
        var g = BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, bpm - 0.5, bpm + 0.5);
        var beat = 60000 / bpm;
        var err = ((g.OffsetMs - offset) % beat + beat) % beat;
        Assert.True(Math.Min(err, beat - err) < 15, $"phase error {err:F1} ms");
    }

    /// <summary>
    /// 100 BPM: a decaying 60 Hz kick on each beat, quieter noise hats on each eighth note (200 BPM pulse),
    /// and a steady two-tone pad under all of it.
    /// </summary>
    [Fact]
    public void Detect_DrumPatternWithPad_FindsBeatNotEighths()
    {
        const double bpm = 100, offset = 300;
        var data = new float[30 * RATE];
        var rng = new Random(7);
        for (var i = 0; i < data.Length; i++)
            data[i] = 0.15f * (float)(Math.Sin(2 * Math.PI * 220 * i / RATE) + Math.Sin(2 * Math.PI * 330 * i / RATE));
        var eighth = 30000.0 / bpm;
        var n = 0;
        for (var t = offset; t < 30000; t += eighth, n++)
        {
            var start = (int)(t * RATE / 1000);
            for (var i = 0; i < RATE / 5 && start + i < data.Length; i++)
            {
                var decay = Math.Exp(-i / (RATE * 0.04));
                if (n % 2 == 0) data[start + i] += 0.6f * (float)(decay * Math.Sin(2 * Math.PI * 60 * i / RATE));
                if (i < RATE / 50) data[start + i] += 0.2f * (float)((rng.NextDouble() * 2 - 1) * decay);
            }
        }
        var g = BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, bpm - 0.5, bpm + 0.5);
        var beat = 60000 / bpm;
        var err = ((g.OffsetMs - offset) % beat + beat) % beat;
        Assert.True(Math.Min(err, beat - err) < 20, $"phase error {err:F1} ms");
    }

    /// <summary>
    /// A kick at <paramref name="kickBpm"/> and a quieter hat halfway between kicks, so the pulse is twice as fast.
    /// </summary>
    private static float[] KickAndHalfBeatHat(double kickBpm, double offsetMs, double hatLevel, double seconds = 30)
    {
        var data = new float[(int)(seconds * RATE)];
        var half = 30000.0 / kickBpm;
        var n = 0;
        for (var t = offsetMs; t < seconds * 1000; t += half, n++)
        {
            var start = (int)(t * RATE / 1000);
            var level = n % 2 == 0 ? 0.8 : 0.8 * hatLevel;
            for (var i = 0; i < RATE / 100 && start + i < data.Length; i++)
                data[start + i] += (float)(level * Math.Sin(2 * Math.PI * 1000 * i / RATE));
        }
        return data;
    }

    [Theory]
    [InlineData(70, 0.5)]
    [InlineData(80, 0.4)]
    [InlineData(88, 0.6)]
    public void Detect_SlowBeatWithHalfBeatHits_PrefersDoubleTempo(double kickBpm, double hatLevel)
    {
        var data = KickAndHalfBeatHat(kickBpm, 200, hatLevel);
        var g = BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, kickBpm * 2 - 0.5, kickBpm * 2 + 0.5);
    }

    [Fact]
    public void Detect_SlowBeatWithFaintHalfBeatHits_KeepsSlowTempo()
    {
        var data = KickAndHalfBeatHat(70, 200, 0.05);
        var g = BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, 69.5, 70.5);
    }

    [Theory]
    [InlineData(192000)]
    [InlineData(176400)]
    [InlineData(96000)]
    [InlineData(22050)]
    public void Detect_OtherSampleRates_FindsTempoAndPhase(int rate)
    {
        var data = Clicks(120, 250, 20, rate);
        var g = BeatDetector.Detect(new ArraySampleProvider(data, 1, rate), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, 119.5, 120.5);
        var err = ((g.OffsetMs - 250) % 500 + 500) % 500;
        Assert.True(Math.Min(err, 500 - err) < 15, $"phase error {err:F1} ms");
    }

    [Fact]
    public void Detect_Silence_ReturnsNull()
    {
        var data = new float[30 * RATE];
        Assert.Null(BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None));
    }

    [Fact]
    public void Detect_NaNSamples_ReturnsNull()
    {
        var data = Enumerable.Repeat(float.NaN, 30 * RATE).ToArray();
        Assert.Null(BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None));
    }

    [Fact]
    public void Detect_ClicksWithSomeNaN_StillFindsTempo()
    {
        var data = Clicks(120, 250, 30);
        for (var i = 1000; i < data.Length; i += 7919) data[i] = float.NaN;
        var g = BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, 119.5, 120.5);
    }

    [Fact]
    public void Detect_DitherNoise_ReturnsNull()
    {
        // About -86 dBFS white noise, the level of 16-bit dither.
        var rng = new Random(3);
        var data = new float[30 * RATE];
        for (var i = 0; i < data.Length; i++) data[i] = (float)((rng.NextDouble() * 2 - 1) * 5e-5);
        Assert.Null(BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None));
    }

    [Theory]
    [InlineData(123.4, 170)]
    [InlineData(97.3, 55)]
    public void Detect_LongSong_GridStaysOnClicksAtEnd(double bpm, double offset)
    {
        // Over 4 minutes, a BPM error of 0.05 moves the grid by tens of ms at one end.
        const double seconds = 240;
        var data = Clicks(bpm, offset, seconds);
        var g = BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None)!;
        var beat = 60000 / bpm;
        foreach (var t in new[] { offset, offset + Math.Floor((seconds * 1000 - offset) / beat - 1) * beat })
        {
            var err = Math.Abs(g.Nearest((long)t, 1) - t);
            Assert.True(err < 15, $"grid error {err:F1} ms at {t:F0} ms (bpm {g.Bpm}, offset {g.OffsetMs:F1})");
        }
    }

    [Fact]
    public void Detect_ShortSong_ReturnsNull()
    {
        var data = Clicks(120, 0, 3);
        Assert.Null(BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None));
    }

    [Fact]
    public void Detect_Stereo_FindsTempo()
    {
        var mono = Clicks(120, 250, 20);
        var stereo = new float[mono.Length * 2];
        for (var i = 0; i < mono.Length; i++) stereo[2 * i] = stereo[2 * i + 1] = mono[i];
        var g = BeatDetector.Detect(new ArraySampleProvider(stereo, 2), mono.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, 119.5, 120.5);
    }

    [Fact]
    public void Detect_Cancelled_Throws()
    {
        var data = Clicks(120, 0, 30);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            BeatDetector.Detect(new ArraySampleProvider(data), data.Length, new CancellationToken(true)));
    }
}
