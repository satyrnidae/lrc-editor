// Tests for PcmRecorder and PcmMemoryStream: a recorded copy of a sample stream that seeks to the exact frame.
using NAudio.Wave;

namespace LrcEditor.Core.Tests;

public sealed class PcmRecorderTests
{
    private const int RATE = 1000;

    /// <summary>A stereo ramp. Frame f has (f % 1000) / 1000 on the left and its negative on the right.</summary>
    private sealed class Ramp(int frames) : ISampleProvider
    {
        private int _frame;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(RATE, 2);

        public int Read(Span<float> buffer)
        {
            var n = 0;
            while (n + 2 <= buffer.Length && _frame < frames)
            {
                buffer[n++] = Value(_frame);
                buffer[n++] = -Value(_frame);
                _frame++;
            }
            return n;
        }
    }

    private static float Value(int frame) => frame % 1000 / 1000f;

    private static PcmMemoryStream Record(int frames)
    {
        var recorder = new PcmRecorder(new Ramp(frames));
        var buffer = new float[37 * 2];
        while (recorder.Read(buffer) > 0)
        {
        }
        return recorder.ToStream();
    }

    private static float[] ReadFrames(WaveStream stream, int frames)
    {
        var samples = stream.ToSampleProvider();
        var buffer = new float[frames * 2];
        var got = 0;
        while (got < buffer.Length)
        {
            var n = samples.Read(buffer.AsSpan(got));
            if (n == 0) break;
            got += n;
        }
        return buffer[..got];
    }

    [Fact]
    public void Read_PassesSamplesThrough()
    {
        var recorder = new PcmRecorder(new Ramp(3));
        var buffer = new float[8];
        Assert.Equal(6, recorder.Read(buffer));
        Assert.Equal([0f, 0f, 0.001f, -0.001f, 0.002f, -0.002f], buffer[..6]);
    }

    [Fact]
    public void ToStream_LengthAndFormat()
    {
        using var stream = Record(2500);
        Assert.Equal(2500 * 4, stream.Length);
        Assert.Equal(RATE, stream.WaveFormat.SampleRate);
        Assert.Equal(2, stream.WaveFormat.Channels);
        Assert.Equal(TimeSpan.FromMilliseconds(2500), stream.TotalTime);
    }

    [Fact]
    public void Seek_BackAfterRead_StartsAtExactFrame()
    {
        using var stream = Record(5000);
        ReadFrames(stream, 3000);
        stream.CurrentTime = TimeSpan.FromMilliseconds(1234);
        var samples = ReadFrames(stream, 2);
        Assert.Equal(Value(1234), samples[0], 4);
        Assert.Equal(-Value(1234), samples[1], 4);
        Assert.Equal(Value(1235), samples[2], 4);
    }

    [Fact]
    public void Seek_UnalignedPosition_RoundsDownToFrame()
    {
        using var stream = Record(100);
        stream.Position = 4 * 10 + 3;
        Assert.Equal(40, stream.Position);
    }

    [Fact]
    public void Read_AtEnd_ReturnsZero()
    {
        using var stream = Record(10);
        stream.Position = stream.Length;
        Assert.Empty(ReadFrames(stream, 4));
    }

    [Fact]
    public void FromMono_LengthFormatAndSeek()
    {
        var samples = Enumerable.Range(0, 3000).Select(Value).ToArray();
        samples[5] = 7f;
        using var stream = PcmMemoryStream.FromMono(samples, RATE);
        Assert.Equal(3000 * 2, stream.Length);
        Assert.Equal(1, stream.WaveFormat.Channels);
        Assert.Equal(TimeSpan.FromMilliseconds(3000), stream.TotalTime);
        Assert.Equal(1f, MathF.Round(ReadFrames(stream, 6)[5], 3));
        stream.CurrentTime = TimeSpan.FromMilliseconds(2100);
        Assert.Equal(Value(2100), ReadFrames(stream, 1)[0], 4);
    }

    [Fact]
    public void Record_LoudSamples_AreClamped()
    {
        var loud = new PcmRecorder(new Loud());
        loud.Read(new float[2]);
        using var stream = loud.ToStream();
        Assert.Equal([1f, -1f], ReadFrames(stream, 1).Select(v => MathF.Round(v, 3)));
    }

    private sealed class Loud : ISampleProvider
    {
        private bool _done;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(RATE, 2);

        public int Read(Span<float> buffer)
        {
            if (_done) return 0;
            _done = true;
            buffer[0] = 3f;
            buffer[1] = -3f;
            return 2;
        }
    }
}
