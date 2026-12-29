// Passes the song samples to the output and adds metronome clicks when the metronome is on. It sits after the tempo
// stage, so that SoundTouch does not stretch the clicks.
using LrcEditor.Core;
using NAudio.Wave;

namespace LrcEditor;

/// <summary>
/// Reads <paramref name="source"/>, which plays <paramref name="position"/> at <paramref name="speed"/>. The song time
/// starts at the stream position and then counts the frames read: each output frame holds speed / rate song seconds.
/// After a seek of the stream, call Resync.
/// </summary>
public sealed class MetronomeSampleProvider(ISampleProvider source, WaveStream position, double speed = 1)
    : ISampleProvider
{
    // The song time of the next frame. The audio thread owns it after the UI thread asks for a resync.
    private double _songMs;
    private volatile bool _resync = true;

    // The UI thread sets these and the audio thread reads them.
    private volatile bool _enabled;
    private volatile IBeatGrid? _grid;
    private volatile float _gain = 1;

    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    public IBeatGrid? Grid
    {
        get => _grid;
        set => _grid = value;
    }

    /// <summary>The factor for the click level. See MetronomeClicks.Gain.</summary>
    public float Gain
    {
        get => _gain;
        set => _gain = value;
    }

    public WaveFormat WaveFormat => source.WaveFormat;

    /// <summary>Takes the song time from the stream position again at the next read.</summary>
    public void Resync() => _resync = true;

    public int Read(Span<float> buffer)
    {
        if (_resync)
        {
            _resync = false;
            _songMs = position.CurrentTime.TotalMilliseconds;
        }
        var startMs = _songMs;
        var read = source.Read(buffer);
        var channels = WaveFormat.Channels;
        var frames = read / channels;
        _songMs += frames * 1000.0 * speed / WaveFormat.SampleRate;
        if (_enabled && _grid is { } grid && read > 0)
            MetronomeClicks.Mix(buffer[..read], channels, WaveFormat.SampleRate, startMs, grid, speed, _gain);
        return read;
    }
}
