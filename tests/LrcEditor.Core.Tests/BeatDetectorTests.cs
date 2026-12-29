// Tests for BeatDetector on synthetic click tracks, silence, short audio and cancellation.
using NAudio.Wave;

namespace LrcEditor.Core.Tests;

public sealed class BeatDetectorTests
{
    private const int RATE = 44100;

    /// <summary>Detects a steady song. More than one section fails the test.</summary>
    private static BeatGrid? DetectOne(ISampleProvider source, long frames, CancellationToken ct)
    {
        if (BeatDetector.Detect(source, frames, ct) is not { } map) return null;
        var section = Assert.Single(map.Sections);
        return new BeatGrid(section.Bpm, section.OffsetMs);
    }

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
        var g = DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None);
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
        const double BPM = 100, OFFSET = 300;
        var data = new float[30 * RATE];
        var rng = new Random(7);
        for (var i = 0; i < data.Length; i++)
            data[i] = 0.15f * (float)(Math.Sin(2 * Math.PI * 220 * i / RATE) + Math.Sin(2 * Math.PI * 330 * i / RATE));
        var eighth = 30000.0 / BPM;
        var n = 0;
        for (var t = OFFSET; t < 30000; t += eighth, n++)
        {
            var start = (int)(t * RATE / 1000);
            for (var i = 0; i < RATE / 5 && start + i < data.Length; i++)
            {
                var decay = Math.Exp(-i / (RATE * 0.04));
                if (n % 2 == 0) data[start + i] += 0.6f * (float)(decay * Math.Sin(2 * Math.PI * 60 * i / RATE));
                if (i < RATE / 50) data[start + i] += 0.2f * (float)((rng.NextDouble() * 2 - 1) * decay);
            }
        }
        var g = DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, BPM - 0.5, BPM + 0.5);
        var beat = 60000 / BPM;
        var err = ((g.OffsetMs - OFFSET) % beat + beat) % beat;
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
        var g = DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, kickBpm * 2 - 0.5, kickBpm * 2 + 0.5);
    }

    [Fact]
    public void Detect_SlowBeatWithFaintHalfBeatHits_KeepsSlowTempo()
    {
        var data = KickAndHalfBeatHat(70, 200, 0.05);
        var g = DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None);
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
        var g = DetectOne(new ArraySampleProvider(data, 1, rate), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, 119.5, 120.5);
        var err = ((g.OffsetMs - 250) % 500 + 500) % 500;
        Assert.True(Math.Min(err, 500 - err) < 15, $"phase error {err:F1} ms");
    }

    [Fact]
    public void Detect_Silence_ReturnsNull()
    {
        var data = new float[30 * RATE];
        Assert.Null(DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None));
    }

    [Fact]
    public void Detect_NaNSamples_ReturnsNull()
    {
        var data = Enumerable.Repeat(float.NaN, 30 * RATE).ToArray();
        Assert.Null(DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None));
    }

    [Fact]
    public void Detect_ClicksWithSomeNaN_StillFindsTempo()
    {
        var data = Clicks(120, 250, 30);
        for (var i = 1000; i < data.Length; i += 7919) data[i] = float.NaN;
        var g = DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None);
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
        Assert.Null(DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None));
    }

    [Theory]
    [InlineData(123.4, 170)]
    [InlineData(97.3, 55)]
    public void Detect_LongSong_GridStaysOnClicksAtEnd(double bpm, double offset)
    {
        // Over 4 minutes, a BPM error of 0.05 moves the grid by tens of ms at one end.
        const double SECONDS = 240;
        var data = Clicks(bpm, offset, SECONDS);
        var g = DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None)!;
        var beat = 60000 / bpm;
        foreach (var t in new[] { offset, offset + Math.Floor((SECONDS * 1000 - offset) / beat - 1) * beat })
        {
            var err = Math.Abs(g.Nearest((long)t, 1) - t);
            Assert.True(err < 15, $"grid error {err:F1} ms at {t:F0} ms (bpm {g.Bpm}, offset {g.OffsetMs:F1})");
        }
    }

    /// <summary>Clicks at one tempo up to the cut and at another tempo from the cut on.</summary>
    private static float[] TwoTempos(double bpm1, double bpm2, double cutMs, double secondStartMs, double seconds)
    {
        var data = Clicks(bpm1, 200, seconds);
        Array.Clear(data, (int)(cutMs * RATE / 1000), data.Length - (int)(cutMs * RATE / 1000));
        var second = Clicks(bpm2, secondStartMs, seconds);
        for (var i = (int)(cutMs * RATE / 1000); i < data.Length; i++) data[i] = second[i];
        return data;
    }

    [Theory]
    [InlineData(100, 140, 30100)]
    [InlineData(124, 128, 30100)]
    [InlineData(120, 120, 30430)]
    public void Detect_TempoOrPhaseChange_GivesTwoSections(double bpm1, double bpm2, double secondStart)
    {
        var data = TwoTempos(bpm1, bpm2, 30000, secondStart, 60);

        var map = BeatDetector.Detect(new ArraySampleProvider(data), data.Length, CancellationToken.None)!;

        Assert.Equal(2, map.Sections.Count);
        Assert.InRange(map.Sections[0].Bpm, bpm1 - 0.2, bpm1 + 0.2);
        Assert.InRange(map.Sections[1].Bpm, bpm2 - 0.2, bpm2 + 0.2);
        Assert.InRange(map.Sections[1].StartMs, 29000, 31100);
        for (var t = secondStart + 1200000 / bpm2; t < 59000; t += 60000 / bpm2)
            Assert.InRange(map.Nearest((long)t, 1) - t, -15, 15);
    }

    [Fact]
    public void Detect_StressMovesToTheOffBeat_StaysOneSection()
    {
        var data = TwoTempos(120, 120, 30000, 30450, 60);
        Assert.NotNull(DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None));
    }

    [Fact]
    public void Detect_BackbeatWithOffBeatHats_IsNotTwoThirds()
    {
        // A kick on each beat, a loud snare on beats 2 and 4 and hats on the half beats once read as 83.3 BPM.
        const double BPM = 125;
        var data = new float[40 * RATE];
        var rng = new Random(1);
        void Hit(double ms, double level, double hz, double decay)
        {
            var start = (int)(ms * RATE / 1000);
            for (var i = 0; i < RATE / 6 && start + i < data.Length; i++)
                data[start + i] += (float)(level * Math.Exp(-i / (RATE * decay))
                    * (hz > 0 ? Math.Sin(2 * Math.PI * hz * i / RATE) : rng.NextDouble() * 2 - 1));
        }
        for (var i = 0; i < data.Length; i++)
            data[i] = 0.08f * (float)(Math.Sin(2 * Math.PI * 220 * i / RATE) + Math.Sin(2 * Math.PI * 277 * i / RATE));
        for (var (t, beat) = (200.0, 0); t < 40000; t += 60000 / BPM, beat++)
        {
            Hit(t, 0.6, 60, 0.04);
            if (beat % 2 == 1) Hit(t, 0.25, 0, 0.03);
            Hit(t + 30000 / BPM, 0.1, 0, 0.01);
        }
        var g = DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, BPM - 0.2, BPM + 0.2);
    }

    [Fact]
    public void Detect_FractionalBpm_GridStaysOnClicksAtEnd()
    {
        var data = Clicks(124.03, 200, 300);
        var g = DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None)!;
        var last = 200 + 600 * 60000 / 124.03;
        Assert.InRange(g.Nearest((long)last, 1) - last, -15, 15);
    }

    [Fact]
    public void Detect_ShortSong_ReturnsNull()
    {
        var data = Clicks(120, 0, 3);
        Assert.Null(DetectOne(new ArraySampleProvider(data), data.Length, CancellationToken.None));
    }

    [Fact]
    public void Detect_Stereo_FindsTempo()
    {
        var mono = Clicks(120, 250, 20);
        var stereo = new float[mono.Length * 2];
        for (var i = 0; i < mono.Length; i++) stereo[2 * i] = stereo[2 * i + 1] = mono[i];
        var g = DetectOne(new ArraySampleProvider(stereo, 2), mono.Length, CancellationToken.None);
        Assert.NotNull(g);
        Assert.InRange(g.Bpm, 119.5, 120.5);
    }

    [Fact]
    public void Detect_Cancelled_Throws()
    {
        var data = Clicks(120, 0, 30);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            DetectOne(new ArraySampleProvider(data), data.Length, new CancellationToken(true)));
    }
}
