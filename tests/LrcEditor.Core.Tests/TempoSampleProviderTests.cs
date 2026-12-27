// Tests for TempoSampleProvider output length at each speed, and for Clear after a seek.

namespace LrcEditor.Core.Tests;

public class TempoSampleProviderTests
{
    private const int RATE = 44100;

    private static float[] Tone(int frames, int channels = 1)
    {
        var data = new float[frames * channels];
        for (var i = 0; i < data.Length; i++)
        {
            // All channels of one frame get the same value.
            var frame = i / channels;
            data[i] = 0.5f * MathF.Sin(2 * MathF.PI * 440 * frame / RATE);
        }
        return data;
    }

    private static int ReadAll(TempoSampleProvider provider)
    {
        var buffer = new float[4096];
        int read, total = 0;
        while ((read = provider.Read(buffer)) > 0) total += read;
        return total;
    }

    [Theory]
    [InlineData(0.25, 4.0)]
    [InlineData(0.5, 2.0)]
    [InlineData(2.0, 0.5)]
    public void Read_OutputLength_IsInputLengthOverSpeed(double speed, double ratio)
    {
        var provider = new TempoSampleProvider(new ArraySampleProvider(Tone(RATE)), speed);
        var total = ReadAll(provider);
        // SoundTouch works in overlapping blocks. The length is near the ideal value, not exact.
        Assert.InRange(total, RATE * ratio * 0.95, RATE * ratio * 1.05);
    }

    [Fact]
    public void Read_Stereo_KeepsWholeFrames()
    {
        var provider = new TempoSampleProvider(new ArraySampleProvider(Tone(RATE, 2), 2), 0.5);
        Assert.Equal(0, ReadAll(provider) % 2);
    }

    [Fact]
    public void WaveFormat_IsSourceFormat()
    {
        var source = new ArraySampleProvider(Tone(100, 2), 2);
        Assert.Equal(source.WaveFormat, new TempoSampleProvider(source, 0.5).WaveFormat);
    }

    [Fact]
    public void Clear_DropsHeldSamples()
    {
        // A tone, then silence. After Clear, no tone samples may come out.
        var data = Tone(RATE).Concat(new float[RATE]).ToArray();
        var source = new ArraySampleProvider(data);
        var provider = new TempoSampleProvider(source, 0.5);
        provider.Read(new float[RATE / 2]);
        source.Position = RATE;
        provider.Clear();
        var rest = new float[RATE * 4];
        var read = provider.Read(rest);
        Assert.All(rest.Take(read), v => Assert.InRange(v, -1e-3f, 1e-3f));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    public void Constructor_BadSpeed_Throws(double speed) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TempoSampleProvider(new ArraySampleProvider([]), speed));
}
