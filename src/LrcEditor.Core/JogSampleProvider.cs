// The sound of a jog: a short sample of the song from each point that the playhead reaches while the user drags it.
// Each sample fades into the next one. While the playhead rests, the output is silent.
using NAudio.Wave;

namespace LrcEditor.Core;

/// <summary>
/// Reads samples from <paramref name="stream"/>. Nothing else can read or move the stream until <see cref="End"/>.
/// </summary>
public sealed class JogSampleProvider(WaveStream stream) : ISampleProvider
{
    public const int SAMPLE_MS = 80;
    public const int FADE_MS = 10;

    private readonly ISampleProvider _source = stream.ToSampleProvider();
    private readonly Lock _lock = new();
    private float[] _sample = [];
    private float[] _next = [];

    // Counts single values, not frames.
    private int _offset;
    private long _targetMs = -1;
    private long _playedMs = -1;
    private bool _ended;

    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>Plays the sample at this time as soon as the current sample starts to fade out.</summary>
    public void MoveTo(long ms) => Volatile.Write(ref _targetMs, ms);

    /// <summary>Stops all use of the stream. If the audio thread reads it now, waits until that read ends.</summary>
    public void End()
    {
        lock (_lock) _ended = true;
    }

    /// <summary>Always fills the buffer, so that the output stays open between two samples.</summary>
    public int Read(Span<float> buffer)
    {
        lock (_lock)
        {
            var fade = Frames(FADE_MS) * WaveFormat.Channels;
            for (var done = 0; done < buffer.Length;)
            {
                var target = Volatile.Read(ref _targetMs);
                if (!_ended && target != _playedMs && _offset >= _sample.Length - fade) Load(target);
                if (_offset >= _sample.Length)
                {
                    buffer[done..].Clear();
                    break;
                }
                // The next sample can start only at the fade-out of this one, so the copy ends there first.
                var fadeStart = _sample.Length - fade;
                var end = _offset < fadeStart ? fadeStart : _sample.Length;
                var count = Math.Min(end - _offset, buffer.Length - done);
                _sample.AsSpan(_offset, count).CopyTo(buffer[done..]);
                _offset += count;
                done += count;
            }
            return buffer.Length;
        }
    }

    private int Frames(int ms) => WaveFormat.SampleRate * ms / 1000;

    /// <summary>Reads and fades the sample at a time, and adds the rest of the current sample to its start.</summary>
    private void Load(long ms)
    {
        var channels = WaveFormat.Channels;
        var frames = Frames(SAMPLE_MS);
        var fade = Frames(FADE_MS);
        if (_next.Length != frames * channels) _next = new float[frames * channels];
        stream.CurrentTime = TimeSpan.FromMilliseconds(ms);
        var read = 0;
        while (read < _next.Length && _source.Read(_next.AsSpan(read)) is var n and > 0) read += n;
        // The song can end inside the sample.
        Array.Clear(_next, read, _next.Length - read);

        for (var i = 0; i < fade; i++)
        {
            var gain = (i + 0.5f) / fade;
            for (var c = 0; c < channels; c++)
            {
                _next[i * channels + c] *= gain;
                _next[(frames - 1 - i) * channels + c] *= gain;
            }
        }
        for (var i = _offset; i < _sample.Length; i++) _next[i - _offset] += _sample[i];
        (_sample, _next) = (_next, _sample);
        _offset = 0;
        _playedMs = ms;
    }
}
