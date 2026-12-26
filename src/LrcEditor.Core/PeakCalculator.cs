// Reduces a sample stream to one min/max pair per bucket for waveform drawing.
using NAudio.Wave;

namespace LrcEditor.Core;

public sealed record PeakData(float[] Min, float[] Max)
{
    /// <summary>
    /// Min and max over buckets [from, to). An empty range uses the bucket at <paramref name="from"/>. Both ends are
    /// clamped to the bucket array.
    /// </summary>
    public (float Min, float Max) Range(int from, int to)
    {
        var count = Max.Length;
        if (count == 0) return (0, 0);
        from = Math.Clamp(from, 0, count - 1);
        to = Math.Clamp(to, from + 1, count);
        float min = Min[from], max = Max[from];
        for (var i = from + 1; i < to; i++)
        {
            if (Min[i] < min) min = Min[i];
            if (Max[i] > max) max = Max[i];
        }
        return (min, max);
    }
}

public static class PeakCalculator
{
    private const int BLOCK_SAMPLES = 4096;

    /// <summary>
    /// Frame f goes to bucket f * bucketCount / totalFrames. Each bucket takes min and max across all channels.
    /// Buckets that no frame reaches stay 0.
    /// </summary>
    public static PeakData Compute(ISampleProvider source, long totalFrames, int bucketCount,
        IProgress<double>? progress, CancellationToken ct)
    {
        var min = new float[bucketCount];
        var max = new float[bucketCount];
        var touched = new bool[bucketCount];
        if (totalFrames <= 0 || bucketCount <= 0)
        {
            progress?.Report(1.0);
            return new PeakData(min, max);
        }

        var channels = source.WaveFormat.Channels;
        var buffer = new float[BLOCK_SAMPLES - BLOCK_SAMPLES % channels];
        long frame = 0;
        var sampleInFrame = 0;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            for (var i = 0; i < read; i++)
            {
                var bucket = (int)Math.Min(bucketCount - 1, frame * bucketCount / totalFrames);
                var v = buffer[i];
                if (!touched[bucket]) { min[bucket] = max[bucket] = v; touched[bucket] = true; }
                else if (v < min[bucket]) min[bucket] = v;
                else if (v > max[bucket]) max[bucket] = v;
                if (++sampleInFrame == channels) { sampleInFrame = 0; frame++; }
            }
            progress?.Report(Math.Min(1.0, (double)frame / totalFrames));
        }
        ct.ThrowIfCancellationRequested();
        progress?.Report(1.0);
        return new PeakData(min, max);
    }
}
