// Plays a sample source slower or faster with the same pitch, through the managed SoundTouch processor.
using NAudio.Wave;
using SoundTouch;

namespace LrcEditor.Core;

/// <summary>
/// Changes the tempo of a float source and keeps its pitch. Speed 0.5 gives twice as many samples, and 2 gives half.
/// After the source seeks, call Clear, so that samples from before the seek do not play.
/// </summary>
public sealed class TempoSampleProvider : ISampleProvider
{
    private const int BLOCK_FRAMES = 2048;

    private readonly ISampleProvider _source;
    private readonly SoundTouchProcessor _processor;
    private readonly float[] _block;
    private readonly int _channels;
    private bool _flushed;

    public TempoSampleProvider(ISampleProvider source, double speed)
    {
        if (!double.IsFinite(speed) || speed <= 0) throw new ArgumentOutOfRangeException(nameof(speed));
        _source = source;
        _channels = source.WaveFormat.Channels;
        _block = new float[BLOCK_FRAMES * _channels];
        _processor = new SoundTouchProcessor
        {
            Channels = _channels,
            SampleRate = source.WaveFormat.SampleRate,
            Tempo = speed,
        };
    }

    public WaveFormat WaveFormat => _source.WaveFormat;

    public int Read(Span<float> buffer)
    {
        var wanted = buffer.Length / _channels;
        while (_processor.AvailableSamples < wanted && !_flushed)
        {
            var read = _source.Read(_block);
            var frames = read / _channels;
            if (frames > 0)
            {
                _processor.PutSamples(_block.AsSpan(0, frames * _channels), frames);
                continue;
            }
            // The source ended. Flush pushes out the samples that the processor still holds.
            _processor.Flush();
            _flushed = true;
        }
        var got = _processor.ReceiveSamples(buffer[..(wanted * _channels)], wanted);
        return got * _channels;
    }

    /// <summary>Drops held samples, for example after a seek. The source can then play again after its end.</summary>
    public void Clear()
    {
        _processor.Clear();
        _flushed = false;
    }
}
