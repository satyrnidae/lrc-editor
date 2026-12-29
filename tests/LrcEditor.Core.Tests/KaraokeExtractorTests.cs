// Tests for KaraokeExtractor: the center sound goes away, the side sound and the bass stay, and the length stays.
// Also tests the PCM helpers that move and store the result.
using System.Reflection;
using NAudio.Wave;

namespace LrcEditor.Core.Tests;

public sealed class KaraokeExtractorTests
{
    private const int RATE = KaraokeExtractor.OUTPUT_RATE;

    private static double Tone(double hz, double t) => 0.3 * Math.Sin(2 * Math.PI * hz * t);

    private static float[] Stereo(int frames, Func<double, (double L, double R)> f)
    {
        var data = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            var (l, r) = f((double)i / RATE);
            data[2 * i] = (float)l;
            data[2 * i + 1] = (float)r;
        }
        return data;
    }

    private static short[] Run(float[] data)
    {
        var audio = KaraokeExtractor.Extract(new ArraySampleProvider(data, 2), null, CancellationToken.None);
        Assert.Equal((RATE, 2), (audio.WaveFormat.SampleRate, audio.WaveFormat.Channels));
        return Samples(audio);
    }

    private static short[] Samples(PcmMemoryStream audio)
    {
        var pcm = new byte[audio.Length];
        audio.ReadExactly(pcm);
        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(pcm).ToArray();
    }

    /// <summary>Goertzel amplitude of one channel at a frequency, over the middle half of the audio.</summary>
    private static double Level(short[] x, int channel, double hz)
    {
        int frames = x.Length / 2, from = frames / 4, to = 3 * frames / 4;
        double w = 2 * Math.PI * hz / RATE, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (var i = from; i < to; i++)
        {
            var s0 = x[2 * i + channel] / 32768.0 + c * s1 - s2;
            s2 = s1;
            s1 = s0;
        }
        return 2 * Math.Sqrt(s1 * s1 + s2 * s2 - c * s1 * s2) / (to - from);
    }

    [Fact]
    public void Extract_RemovesCenterAndKeepsSidesAndBass()
    {
        // 60 Hz and 1000 Hz in the center, 3000 Hz only on the left, 5000 Hz only on the right.
        var x = Run(Stereo(3 * RATE, t => (Tone(60, t) + Tone(1000, t) + Tone(3000, t),
            Tone(60, t) + Tone(1000, t) + Tone(5000, t))));
        for (var channel = 0; channel < 2; channel++)
        {
            Assert.InRange(Level(x, channel, 1000), 0, 0.01);
            Assert.InRange(Level(x, channel, 60), 0.28, 0.32);
        }
        Assert.InRange(Level(x, 0, 3000), 0.28, 0.32);
        Assert.InRange(Level(x, 1, 5000), 0.28, 0.32);
        Assert.InRange(Level(x, 1, 3000), 0, 0.01);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    [InlineData(4096)]
    [InlineData(50001)]
    public void Extract_SideSound_KeepsEachSampleInPlace(int frames)
    {
        // Opposite channels have no center, so the output is the input.
        var data = Stereo(frames, t => (Tone(700, t) + 0.1, -Tone(700, t) - 0.1));
        var x = Run(data);
        Assert.Equal(data.Length, x.Length);
        for (var i = 0; i < x.Length; i++) Assert.InRange(x[i] / 32768.0 - data[i], -1e-3, 1e-3);
    }

    [Fact]
    public void Extract_OtherRate_BecomesTheOutputRate()
    {
        var data = Stereo(2 * 48000, t => (Tone(700, t), 0));
        var audio = KaraokeExtractor.Extract(new ArraySampleProvider(data, 2, 48000), null, CancellationToken.None);
        Assert.Equal(RATE, audio.WaveFormat.SampleRate);
        Assert.InRange(audio.TotalTime.TotalSeconds, 1.98, 2.02);
    }

    [Fact]
    public void Extract_NoStereoSound_Throws()
    {
        var same = Stereo(RATE, t => (Tone(700, t), Tone(700, t)));
        Assert.Throws<NoStereoException>(() => Run(same));
        Assert.Throws<NoStereoException>(() =>
            KaraokeExtractor.Extract(new ArraySampleProvider(new float[RATE]), null, CancellationToken.None));
    }

    [Fact]
    public void Extract_Canceled_Throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            KaraokeExtractor.Extract(new ArraySampleProvider(new float[RATE], 2), null, cts.Token));
    }

    [Fact]
    public void Shift_CutsTheStartOrAddsSilence()
    {
        // One frame is 1 ms.
        var audio = PcmMemoryStream.FromPcm16([1, 0, 2, 0, 3, 0, 4, 0, 5, 0, 6, 0], 1000, 2);
        Assert.Equal<short>([3, 4, 5, 6], Samples(audio.Shift(-1)));
        Assert.Equal<short>([0, 0, 1, 2, 3, 4, 5, 6], Samples(audio.Shift(1)));
        Assert.Empty(Samples(audio.Shift(-10)));
        Assert.Equal<short>([1, 2, 3, 4, 5, 6], Samples(audio.Shift(0)));
    }

    [Fact]
    public void WavFile_SaveOfTooMuchAudio_KeepsTheOldFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lrc-wav-{Guid.NewGuid():N}.wav");
        try
        {
            File.WriteAllText(path, "old");
            // The stream only claims this length, so that the test needs no memory for it.
            var audio = (PcmMemoryStream)Activator.CreateInstance(typeof(PcmMemoryStream),
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                [new List<short[]>(), 1L << 31, new WaveFormat(44100, 16, 2)], null)!;
            Assert.Throws<IOException>(() => WavFile.Save(path, audio));
            Assert.Equal("old", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WavFile_SaveAndParse_KeepTheAudio()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lrc-wav-{Guid.NewGuid():N}.wav");
        try
        {
            var audio = PcmMemoryStream.FromPcm16([1, 0, 2, 0, 3, 0, 4, 0], 44100, 2);
            WavFile.Save(path, audio);
            Assert.Equal(WavFile.ToBytes(audio), File.ReadAllBytes(path));
            Assert.Equal<short>([1, 2, 3, 4], Samples(WavFile.Parse(File.ReadAllBytes(path), "test", 2)));
            Assert.Throws<InvalidDataException>(() => WavFile.Parse(File.ReadAllBytes(path), "test", 1));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
