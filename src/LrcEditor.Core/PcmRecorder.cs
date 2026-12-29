// Records a sample stream while another reader reads it, and gives an in-memory copy that seeks to the exact frame.
// Media Foundation seeks in compressed files (for example FLAC) can land seconds away from the requested time, so
// playback uses the copy once the first full read of the song is done.
using NAudio.Wave;

namespace LrcEditor.Core;

/// <summary>Passes the samples of <paramref name="source"/> through and keeps a 16-bit copy of them.</summary>
public sealed class PcmRecorder(ISampleProvider source) : ISampleProvider
{
    /// <summary>Samples per storage chunk. Chunks keep each array small, whatever the song length.</summary>
    internal const int CHUNK_SAMPLES = 1 << 20;

    private readonly List<short[]> _chunks = [];
    private long _count;

    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(Span<float> buffer)
    {
        var read = source.Read(buffer);
        foreach (var value in buffer[..read])
        {
            var at = (int)(_count % CHUNK_SAMPLES);
            if (at == 0) _chunks.Add(new short[CHUNK_SAMPLES]);
            _chunks[^1][at] = ToShort(value);
            _count++;
        }
        return read;
    }

    /// <summary>A stream over the samples recorded so far, cut to whole frames.</summary>
    public PcmMemoryStream ToStream()
    {
        var channels = WaveFormat.Channels;
        return new PcmMemoryStream(_chunks, _count - _count % channels,
            new WaveFormat(WaveFormat.SampleRate, 16, channels));
    }

    internal static short ToShort(float value)
    {
        if (!float.IsFinite(value)) return 0;
        return (short)Math.Round(Math.Clamp(value, -1f, 1f) * (value < 0 ? 32768 : 32767));
    }
}

/// <summary>16-bit PCM in memory. A position change takes effect at the next read, at the exact frame.</summary>
public sealed class PcmMemoryStream : WaveStream
{
    private readonly List<short[]> _chunks;
    private long _position;

    internal PcmMemoryStream(List<short[]> chunks, long sampleCount, WaveFormat format)
    {
        _chunks = chunks;
        Length = sampleCount;
        WaveFormat = format;
    }

    /// <summary>A mono stream over the given samples at the given rate. Samples are clamped to [-1, 1].</summary>
    public static PcmMemoryStream FromMono(float[] samples, int rate)
    {
        var chunks = new List<short[]>();
        for (var from = 0; from < samples.Length; from += PcmRecorder.CHUNK_SAMPLES)
        {
            var chunk = new short[PcmRecorder.CHUNK_SAMPLES];
            var count = Math.Min(PcmRecorder.CHUNK_SAMPLES, samples.Length - from);
            for (var i = 0; i < count; i++) chunk[i] = PcmRecorder.ToShort(samples[from + i]);
            chunks.Add(chunk);
        }
        return new PcmMemoryStream(chunks, samples.Length, new WaveFormat(rate, 16, 1));
    }

    /// <summary>A stream over 16-bit little-endian PCM bytes. A part of a frame at the end is dropped.</summary>
    public static PcmMemoryStream FromPcm16(ReadOnlySpan<byte> pcm, int rate, int channels)
    {
        var values = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(pcm);
        values = values[..^(values.Length % channels)];
        var chunks = new List<short[]>();
        for (var from = 0; from < values.Length; from += PcmRecorder.CHUNK_SAMPLES)
        {
            var chunk = new short[PcmRecorder.CHUNK_SAMPLES];
            values.Slice(from, Math.Min(PcmRecorder.CHUNK_SAMPLES, values.Length - from)).CopyTo(chunk);
            chunks.Add(chunk);
        }
        return new PcmMemoryStream(chunks, values.Length, new WaveFormat(rate, 16, channels));
    }

    /// <summary>Another stream over the same audio, with its own position.</summary>
    public PcmMemoryStream Share() => new(_chunks, Length / 2, WaveFormat);

    /// <summary>
    /// The same audio, moved by a number of ms. A move to an earlier time cuts the start, and a move to a later time adds
    /// silence there.
    /// </summary>
    public PcmMemoryStream Shift(long ms)
    {
        if (ms == 0) return Share();
        var frame = WaveFormat.BlockAlign;
        var offset = ms * WaveFormat.SampleRate / 1000 * frame;
        var cut = Math.Clamp(-offset, 0, Length);
        var silence = Math.Max(0, offset);
        var pcm = new byte[silence + Length - cut];
        var source = Share();
        source.Position = cut;
        source.ReadExactly(pcm, (int)silence, pcm.Length - (int)silence);
        return FromPcm16(pcm, WaveFormat.SampleRate, WaveFormat.Channels);
    }

    public override WaveFormat WaveFormat { get; }

    public override long Length => field * 2;

    /// <summary>Byte position. A set value is clamped to the stream and rounded down to a whole frame.</summary>
    public override long Position
    {
        get => Interlocked.Read(ref _position);
        set
        {
            var clamped = Math.Clamp(value, 0, Length);
            Interlocked.Exchange(ref _position, clamped - clamped % WaveFormat.BlockAlign);
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var position = Position;
        var bytes = (int)Math.Min(count - count % 2, Length - position);
        if (bytes <= 0) return 0;
        var sample = position / 2;
        for (var i = 0; i < bytes; i += 2, sample++)
        {
            var value = _chunks[(int)(sample / PcmRecorder.CHUNK_SAMPLES)][sample % PcmRecorder.CHUNK_SAMPLES];
            buffer[offset + i] = (byte)value;
            buffer[offset + i + 1] = (byte)(value >> 8);
        }
        // A seek from another thread during the read wins over the read end.
        Interlocked.CompareExchange(ref _position, position + bytes, position);
        return bytes;
    }
}
