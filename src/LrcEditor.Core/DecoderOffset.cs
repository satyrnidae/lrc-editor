// Measures how much later a song plays in the Windows decoder than in FFmpeg. The two decoders treat the silence that
// an MP3 or AAC encoder adds in different ways, so times from one decoder do not fit the other one.
using System.Numerics.Tensors;
using NAudio.Wave;

namespace LrcEditor.Core;

public static class DecoderOffset
{
    private const int MAX_LAG_MS = 250;
    private const int READ_SECONDS = 60;
    private const int WINDOWS = 3;

    /// <summary>A window with less than this mean power (-60 dB) counts as silence.</summary>
    private const double MIN_POWER = 1e-6;

    /// <summary>The same sound from two decoders matches almost fully. 1 is a full match.</summary>
    private const double MIN_MATCH = 0.9;

    /// <summary>
    /// The offset in whole ms, above 0 if the Windows decoder is late. It is 0 if Windows cannot decode the song,
    /// because FFmpeg then made all times. Null if the two decodes cannot be compared, for example in a silent song.
    /// </summary>
    public static long? Measure(string path, FfmpegTools tools)
    {
        try
        {
            using var ffmpeg = new FfmpegStream(tools, path);
            WaveStream windows;
            try
            {
                windows = AudioReader.OpenWindows(path);
            }
            catch (Exception)
            {
                return 0;
            }
            using (windows)
            {
                var rate = ffmpeg.WaveFormat.SampleRate;
                if (windows.WaveFormat.SampleRate != rate) return null;
                return Compare(ReadMono(ffmpeg), ReadMono(windows), rate) is { } frames
                    ? (long)Math.Round(frames * 1000.0 / rate)
                    : null;
            }
        }
        catch (Exception)
        {
            // A song that fails in the middle has no measured offset.
            return null;
        }
    }

    /// <summary>
    /// The number of samples that second is late against first. The loudest second of each third of the song part must
    /// give the same result, within one ms. Null if they differ or if there is no clear match.
    /// </summary>
    public static int? Compare(float[] first, float[] second, int rate)
    {
        var lag = rate * MAX_LAG_MS / 1000;
        var size = Math.Min(rate, (Math.Min(first.Length, second.Length) - 2 * lag) / WINDOWS);
        if (size < rate / 10) return null;
        List<int> found = [];
        var third = (Math.Min(first.Length, second.Length) - 2 * lag) / WINDOWS;
        for (var w = 0; w < WINDOWS; w++)
        {
            var start = Loudest(first, lag + w * third, third, size);
            var window = first.AsSpan(start, size);
            var power = TensorPrimitives.SumOfSquares(window);
            if (power / size < MIN_POWER) continue;
            var (best, match) = (0, 0.0);
            for (var d = -lag; d <= lag; d++)
            {
                var other = second.AsSpan(start + d, size);
                var otherPower = TensorPrimitives.SumOfSquares(other);
                if (otherPower <= 0) continue;
                var m = TensorPrimitives.Dot(window, other) / Math.Sqrt((double)power * otherPower);
                if (m > match) (best, match) = (d, m);
            }
            if (match < MIN_MATCH) return null;
            found.Add(best);
        }
        if (found.Count == 0 || found.Max() - found.Min() > rate / 1000) return null;
        found.Sort();
        return found[found.Count / 2];
    }

    /// <summary>The start of the window with the most power in a part of the samples.</summary>
    private static int Loudest(float[] samples, int from, int length, int size)
    {
        var (best, bestPower) = (from, -1f);
        for (var at = from; at + size <= from + length; at += Math.Max(1, size / 4))
        {
            var power = TensorPrimitives.SumOfSquares(samples.AsSpan(at, size));
            if (power > bestPower) (best, bestPower) = (at, power);
        }
        return best;
    }

    /// <summary>The first channel of the first minute.</summary>
    private static float[] ReadMono(WaveStream stream)
    {
        var source = stream as ISampleProvider ?? stream.ToSampleProvider();
        var channels = source.WaveFormat.Channels;
        var limit = source.WaveFormat.SampleRate * READ_SECONDS;
        var mono = new List<float>(limit);
        var buffer = new float[4096 * channels];
        int read;
        while (mono.Count < limit && (read = source.Read(buffer)) > 0)
            for (var i = 0; i < read; i += channels) mono.Add(buffer[i]);
        return [.. mono];
    }
}
