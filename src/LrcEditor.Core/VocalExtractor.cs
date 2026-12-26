// Extracts center-mixed sound (usually the vocals) from a song for speech alignment. Mid is (L + R) / 2 and side is
// (L - R) / 2; per frequency bin the vocal magnitude is |mid| - |side|, with the phase of mid. Output is 16 kHz mono.
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace LrcEditor.Core;

public static class VocalExtractor
{
    public const int OutputRate = 16000;
    private const int FrameSize = 1024;
    private const int FftOrder = 10;
    private const int Hop = 256;
    private const double HighPassHz = 120;
    private const double NearMonoSideRatio = 0.01;

    /// <summary>
    /// Reads the whole source and returns the vocal estimate at 16 kHz mono, clamped to [-1, 1]. A mono or near-mono
    /// source (side RMS below 1 % of mid RMS) returns the mid signal without the subtraction.
    /// </summary>
    public static float[] Extract(ISampleProvider source, IProgress<double>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var channels = source.WaveFormat.Channels;
        ISampleProvider resampled = source.WaveFormat.SampleRate == OutputRate
            ? source
            : new WdlResamplingSampleProvider(source, OutputRate);
        var interleaved = ReadAll(resampled, ct);
        var frames = interleaved.Count / channels;
        var mid = new float[frames];
        var side = new float[frames];
        double midSquares = 0, sideSquares = 0;
        for (var i = 0; i < frames; i++)
        {
            float l = Finite(interleaved[i * channels]), r = channels > 1 ? Finite(interleaved[i * channels + 1]) : l;
            mid[i] = (l + r) / 2;
            side[i] = (l - r) / 2;
            midSquares += mid[i] * mid[i];
            sideSquares += side[i] * side[i];
        }

        if (channels == 1 || sideSquares < NearMonoSideRatio * NearMonoSideRatio * midSquares)
        {
            progress?.Report(1);
            return Clamp(mid);
        }
        var vocals = Subtract(mid, side, progress, ct);
        progress?.Report(1);
        return Clamp(vocals);
    }

    private static List<float> ReadAll(ISampleProvider source, CancellationToken ct)
    {
        var all = new List<float>();
        var buffer = new float[16384 * source.WaveFormat.Channels];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            all.AddRange(buffer.AsSpan(0, read));
        }
        return all;
    }

    /// <summary>STFT spectral subtraction with overlap-add. The signal is padded by one frame at each end.</summary>
    private static float[] Subtract(float[] mid, float[] side, IProgress<double>? progress, CancellationToken ct)
    {
        var window = new double[FrameSize];
        for (var i = 0; i < FrameSize; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FrameSize);
        var lowBins = (int)Math.Ceiling(HighPassHz * FrameSize / OutputRate);

        var padded = mid.Length + 2 * FrameSize;
        var output = new double[padded];
        var weight = new double[padded];
        var m = new Complex[FrameSize];
        var s = new Complex[FrameSize];
        var frameCount = (padded - FrameSize) / Hop + 1;
        for (var f = 0; f < frameCount; f++)
        {
            ct.ThrowIfCancellationRequested();
            var start = f * Hop;
            for (var k = 0; k < FrameSize; k++)
            {
                var src = start + k - FrameSize;
                var inRange = src >= 0 && src < mid.Length;
                m[k].X = inRange ? (float)(mid[src] * window[k]) : 0;
                s[k].X = inRange ? (float)(side[src] * window[k]) : 0;
                m[k].Y = 0;
                s[k].Y = 0;
            }
            FastFourierTransform.FFT(true, FftOrder, m);
            FastFourierTransform.FFT(true, FftOrder, s);
            for (var k = 0; k <= FrameSize / 2; k++)
            {
                var gain = k < lowBins ? 0 : Gain(m[k], s[k]);
                Scale(ref m[k], gain);
                if (k > 0 && k < FrameSize / 2) Scale(ref m[FrameSize - k], gain);
            }
            FastFourierTransform.FFT(false, FftOrder, m);
            for (var k = 0; k < FrameSize; k++)
            {
                output[start + k] += m[k].X * window[k];
                weight[start + k] += window[k] * window[k];
            }
            if (f % 64 == 0) progress?.Report((double)f / frameCount);
        }

        var result = new float[mid.Length];
        for (var i = 0; i < mid.Length; i++)
        {
            var w = weight[i + FrameSize];
            result[i] = w < 1e-6 ? 0 : (float)(output[i + FrameSize] / w);
        }
        return result;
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

    private static float Finite(float v) => float.IsFinite(v) ? v : 0;

    private static float[] Clamp(float[] x)
    {
        for (var i = 0; i < x.Length; i++) x[i] = Math.Clamp(x[i], -1f, 1f);
        return x;
    }
}
