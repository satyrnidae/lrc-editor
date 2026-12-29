// Tests for MetronomeClicks: clicks land on beats, bar starts are louder, and buffers join without a seam.
namespace LrcEditor.Core.Tests;

public sealed class MetronomeClicksTests
{
    private const int RATE = 48000;

    // 120 BPM from 0 ms: beats every 500 ms, bars every 4 beats.
    private static readonly BeatGrid GRID = new(120, 0);

    private static float Peak(float[] x, int from, int to)
    {
        var peak = 0f;
        for (var i = from; i < to; i++) peak = Math.Max(peak, Math.Abs(x[i]));
        return peak;
    }

    [Fact]
    public void Mix_AddsClickAtBeatAndSilenceBetween()
    {
        // Mono, 0 to 400 ms.
        var buffer = new float[RATE * 400 / 1000];
        MetronomeClicks.Mix(buffer, 1, RATE, 0, GRID);
        Assert.True(Peak(buffer, 0, RATE / 100) > 0.1f);
        Assert.Equal(0f, Peak(buffer, RATE * 100 / 1000, buffer.Length));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(25, 0.5)]
    [InlineData(MetronomeClicks.NORMAL_VOLUME, 1)]
    [InlineData(100, 2)]
    [InlineData(150, 2)]
    public void Gain_IsLinear(int percent, float gain) => Assert.Equal(gain, MetronomeClicks.Gain(percent));

    [Fact]
    public void Mix_Gain_ScalesTheClickOnly()
    {
        // The beat at 500 ms does not reach full scale at gain 2. The song samples are at 0.1.
        float[] Mix(float gain)
        {
            var buffer = new float[RATE * 100 / 1000];
            Array.Fill(buffer, 0.1f);
            MetronomeClicks.Mix(buffer, 1, RATE, 495, GRID, 1, gain);
            return buffer;
        }
        var normal = Mix(1);
        Assert.True(Peak(normal, 0, normal.Length) > 0.2f);
        Assert.All(Mix(0), s => Assert.Equal(0.1f, s));
        Assert.All(normal.Zip(Mix(2)), p => Assert.Equal(2 * (p.First - 0.1f), p.Second - 0.1f, 1e-6f));
    }

    [Fact]
    public void Mix_BarClickIsLouderThanBeatClick()
    {
        var buffer = new float[RATE * 1000 / 1000];
        MetronomeClicks.Mix(buffer, 1, RATE, 0, GRID);
        var bar = Peak(buffer, 0, RATE / 20);
        var beat = Peak(buffer, RATE / 2, RATE / 2 + RATE / 20);
        Assert.True(bar > beat * 1.2f, $"{bar} vs {beat}");
    }

    [Fact]
    public void Mix_ThreeFour_BarEveryThreeBeats()
    {
        var grid = GRID with { BeatsPerBar = 3 };
        var buffer = new float[RATE * 2000 / 1000];
        MetronomeClicks.Mix(buffer, 1, RATE, 0, grid);
        float At(int ms) => Peak(buffer, RATE * ms / 1000, RATE * ms / 1000 + RATE / 20);
        Assert.True(At(1500) > At(1000) * 1.2f);
    }

    [Fact]
    public void Mix_SplitBuffers_MatchOneBuffer()
    {
        var whole = new float[RATE / 10 * 2];
        MetronomeClicks.Mix(whole, 2, RATE, 495, GRID);
        var first = new float[RATE / 20 * 2];
        var second = new float[RATE / 20 * 2];
        MetronomeClicks.Mix(first, 2, RATE, 495, GRID);
        MetronomeClicks.Mix(second, 2, RATE, 545, GRID);
        float[] joined = [.. first, .. second];
        Assert.Equal(whole, joined);
    }

    [Fact]
    public void Mix_HalfSpeed_ClickAtOutputTimeOfBeat()
    {
        // At 0.5x, the beat at 500 ms of song time plays at 1000 ms of output time.
        var buffer = new float[RATE * 1500 / 1000];
        MetronomeClicks.Mix(buffer, 1, RATE, 0, GRID, 0.5);
        Assert.Equal(0f, Peak(buffer, RATE * 100 / 1000, RATE * 1000 / 1000));
        Assert.True(Peak(buffer, RATE * 1000 / 1000, RATE * 1010 / 1000) > 0.1f);
    }

    [Fact]
    public void Mix_HalfSpeed_ClickKeepsItsLength()
    {
        // The click lasts 30 ms of output time at any speed, so it is silent 40 ms after the beat.
        var buffer = new float[RATE * 1500 / 1000];
        MetronomeClicks.Mix(buffer, 1, RATE, 0, GRID, 0.5);
        Assert.Equal(0f, Peak(buffer, RATE * 1040 / 1000, RATE * 1500 / 1000));
    }

    [Fact]
    public void Mix_DoubleSpeed_SplitBuffersMatchOneBuffer()
    {
        // Each 50 ms output buffer holds 100 ms of song time at 2x.
        var whole = new float[RATE / 10 * 2];
        MetronomeClicks.Mix(whole, 2, RATE, 490, GRID, 2);
        var first = new float[RATE / 20 * 2];
        var second = new float[RATE / 20 * 2];
        MetronomeClicks.Mix(first, 2, RATE, 490, GRID, 2);
        MetronomeClicks.Mix(second, 2, RATE, 590, GRID, 2);
        float[] joined = [.. first, .. second];
        Assert.Equal(whole, joined);
    }

    [Fact]
    public void Mix_StereoWritesBothChannels()
    {
        var buffer = new float[RATE / 100 * 2];
        MetronomeClicks.Mix(buffer, 2, RATE, 0, GRID);
        Assert.Equal(buffer[20], buffer[21]);
        Assert.NotEqual(0f, buffer[20]);
    }
}
