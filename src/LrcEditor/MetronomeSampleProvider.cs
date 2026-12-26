// Passes the song samples to the output and adds metronome clicks when the metronome is on.
using LrcEditor.Core;
using NAudio.Wave;

namespace LrcEditor;

/// <summary>
/// Reads <paramref name="source"/>. The song time of each buffer comes from <paramref name="position"/>, the stream
/// under the source, read before the buffer is filled.
/// </summary>
public sealed class MetronomeSampleProvider(ISampleProvider source, WaveStream position) : ISampleProvider
{
    // The UI thread sets these and the audio thread reads them.
    private volatile bool _enabled;
    private volatile BeatGrid? _grid;

    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    public BeatGrid? Grid
    {
        get => _grid;
        set => _grid = value;
    }

    public WaveFormat WaveFormat => source.WaveFormat;

    public int Read(Span<float> buffer)
    {
        var startMs = position.CurrentTime.TotalMilliseconds;
        var read = source.Read(buffer);
        if (_enabled && _grid is { } grid && read > 0)
            MetronomeClicks.Mix(buffer[..read], WaveFormat.Channels, WaveFormat.SampleRate, startMs, grid);
        return read;
    }
}
