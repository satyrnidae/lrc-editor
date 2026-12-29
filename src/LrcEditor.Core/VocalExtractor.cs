// Extracts center-mixed sound (usually the vocals) from a song for speech alignment. Mid is (L + R) / 2 and side is
// (L - R) / 2; per frequency bin the vocal magnitude is |mid| - |side|, with the phase of mid. Output is 16 kHz mono.
// The audio streams through the transform frame by frame, so memory holds little more than the output.
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace LrcEditor.Core;

/// <summary>The vocal estimate and the plain mix of one song, both 16 kHz mono and of the same length.</summary>
public sealed record VocalSplit(float[] Vocals, float[]? Mix);

public static class VocalExtractor
{
    public const int OUTPUT_RATE = 16000;

    /// <summary>
    /// Moves samples at OUTPUT_RATE by a number of ms. A move to an earlier time cuts the start, and a move to a later
    /// time adds silence there.
    /// </summary>
    public static float[] Shift(float[] samples, long ms)
    {
        var count = (int)(ms * OUTPUT_RATE / 1000);
        return count switch
        {
            0 => samples,
            < 0 => samples[Math.Min(-count, samples.Length)..],
            _ => [.. new float[count], .. samples],
        };
    }
    private const int FRAME_SIZE = 1024;
    private const int FFT_ORDER = 10;
    private const int HOP = 256;
    private const double HIGH_PASS_HZ = 120;

    /// <summary>Sum of the squared periodic Hann window over the frames that overlap one sample at hop N / 4.</summary>
    private const double WINDOW_SQUARE_SUM = 1.5;

    /// <summary>
    /// Reads the whole source once and returns the vocal estimate at 16 kHz mono, clamped to [-1, 1]. A mono source
    /// returns the resampled signal. <paramref name="totalSourceFrames"/>, if known, drives the progress reports.
    /// </summary>
    public static float[] Extract(ISampleProvider source, IProgress<double>? progress, CancellationToken ct,
        long totalSourceFrames = 0) => Run(source, progress, ct, totalSourceFrames, false).Vocals;

    /// <summary>
    /// Like <see cref="Extract"/>, and also returns the plain mix (L + R) / 2 at 16 kHz from the same read. A mono
    /// source has no mix, because the vocal estimate is the source itself.
    /// </summary>
    public static VocalSplit Split(ISampleProvider source, IProgress<double>? progress, CancellationToken ct,
        long totalSourceFrames = 0) => Run(source, progress, ct, totalSourceFrames, true);

    private static VocalSplit Run(ISampleProvider source, IProgress<double>? progress, CancellationToken ct,
        long totalSourceFrames, bool keepMix)
    {
        ct.ThrowIfCancellationRequested();
        var channels = source.WaveFormat.Channels;
        var sourceRate = source.WaveFormat.SampleRate;
        ISampleProvider resampled = sourceRate == OUTPUT_RATE ? source : new WdlResamplingSampleProvider(source, OUTPUT_RATE);
        var expectedFrames = totalSourceFrames * OUTPUT_RATE / Math.Max(1, sourceRate);
        var output = new ChunkedFloats();
        var stft = channels == 1 ? null : new Subtractor(output);
        var mix = keepMix && stft is not null ? new ChunkedFloats() : null;
        var buffer = new float[4096 * channels];
        long frames = 0;
        int read;
        while ((read = resampled.Read(buffer)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            for (var i = 0; i + channels <= read; i += channels)
            {
                var l = Finite(buffer[i]);
                if (stft is null)
                {
                    output.Add(l);
                    continue;
                }
                var r = Finite(buffer[i + 1]);
                stft.Push((l + r) / 2, (l - r) / 2);
                mix?.Add((l + r) / 2);
            }
            frames += read / channels;
            if (expectedFrames > 0) progress?.Report(Math.Min(0.99, (double)frames / expectedFrames));
        }
        stft?.Finish();
        progress?.Report(1);
        return new VocalSplit(output.ToArray(frames), mix?.ToArray(frames));
    }

    private static float Finite(float v) => float.IsFinite(v) ? v : 0;

    /// <summary>
    /// Streaming STFT spectral subtraction with overlap-add. The input is padded with one frame of zeros at each end;
    /// the output skips the leading padding.
    /// </summary>
    private sealed class Subtractor
    {
        private readonly ChunkedFloats _output;
        private readonly double[] _window = new double[FRAME_SIZE];
        private readonly float[] _mid = new float[FRAME_SIZE];
        private readonly float[] _side = new float[FRAME_SIZE];
        private readonly double[] _acc = new double[FRAME_SIZE];
        private readonly Complex[] _m = new Complex[FRAME_SIZE];
        private readonly Complex[] _s = new Complex[FRAME_SIZE];
        private readonly int _lowBins = (int)Math.Ceiling(HIGH_PASS_HZ * FRAME_SIZE / OUTPUT_RATE);
        private int _filled;
        private long _toSkip = FRAME_SIZE;

        public Subtractor(ChunkedFloats output)
        {
            _output = output;
            for (var i = 0; i < FRAME_SIZE; i++) _window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FRAME_SIZE);
            for (var i = 0; i < FRAME_SIZE; i++) Push(0, 0);
        }

        public void Push(float mid, float side)
        {
            _mid[_filled] = mid;
            _side[_filled] = side;
            if (++_filled < FRAME_SIZE) return;
            ProcessFrame();
            Array.Copy(_mid, HOP, _mid, 0, FRAME_SIZE - HOP);
            Array.Copy(_side, HOP, _side, 0, FRAME_SIZE - HOP);
            _filled = FRAME_SIZE - HOP;
        }

        /// <summary>Pushes the trailing padding and emits the rest of the accumulator.</summary>
        public void Finish()
        {
            for (var i = 0; i < FRAME_SIZE; i++) Push(0, 0);
            for (var i = 0; i < FRAME_SIZE; i++) Emit(_acc[i]);
        }

        private void ProcessFrame()
        {
            for (var k = 0; k < FRAME_SIZE; k++)
            {
                _m[k].X = (float)(_mid[k] * _window[k]);
                _m[k].Y = 0;
                _s[k].X = (float)(_side[k] * _window[k]);
                _s[k].Y = 0;
            }
            FastFourierTransform.FFT(true, FFT_ORDER, _m);
            FastFourierTransform.FFT(true, FFT_ORDER, _s);
            for (var k = 0; k <= FRAME_SIZE / 2; k++)
            {
                var gain = k < _lowBins ? 0 : Gain(_m[k], _s[k]);
                Scale(ref _m[k], gain);
                if (k is > 0 and < FRAME_SIZE / 2) Scale(ref _m[FRAME_SIZE - k], gain);
            }
            FastFourierTransform.FFT(false, FFT_ORDER, _m);
            for (var k = 0; k < FRAME_SIZE; k++) _acc[k] += _m[k].X * _window[k];

            // No later frame overlaps the first hop of the accumulator, so those samples are final.
            for (var k = 0; k < HOP; k++) Emit(_acc[k]);
            Array.Copy(_acc, HOP, _acc, 0, FRAME_SIZE - HOP);
            Array.Clear(_acc, FRAME_SIZE - HOP, HOP);
        }

        private void Emit(double sum)
        {
            if (_toSkip > 0)
            {
                _toSkip--;
                return;
            }
            _output.Add((float)(sum / WINDOW_SQUARE_SUM));
        }

        private static double Gain(Complex m, Complex s)
        {
            var mm = Math.Sqrt(m.X * m.X + m.Y * m.Y);
            if (mm <= 0) return 0;
            var sm = Math.Sqrt(s.X * s.X + s.Y * s.Y);
            return Math.Max(0, mm - sm) / mm;
        }

        private static void Scale(ref Complex c, double gain)
        {
            c.X = (float)(c.X * gain);
            c.Y = (float)(c.Y * gain);
        }
    }

    /// <summary>A growable float list in fixed blocks, so that growth never copies the whole list.</summary>
    private sealed class ChunkedFloats
    {
        private const int BLOCK_SIZE = 1 << 18;
        private readonly List<float[]> _blocks = [];
        private long _count;

        public void Add(float value)
        {
            var offset = (int)(_count % BLOCK_SIZE);
            if (offset == 0) _blocks.Add(new float[BLOCK_SIZE]);
            _blocks[^1][offset] = value;
            _count++;
        }

        /// <summary>The first <paramref name="length"/> values, clamped to [-1, 1].</summary>
        public float[] ToArray(long length)
        {
            var n = (int)Math.Min(length, _count);
            var result = new float[n];
            for (var i = 0; i < n; i++) result[i] = Math.Clamp(_blocks[i / BLOCK_SIZE][i % BLOCK_SIZE], -1f, 1f);
            return result;
        }
    }
}
