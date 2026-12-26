// Plays one song through NAudio WaveOut. Position comes from the output device clock, not the read-ahead position.
using LrcEditor.Core;
using NAudio.Wave;

namespace LrcEditor;

public sealed class PlaybackController : IDisposable
{
    private AudioReader? _reader;
    private WaveOut? _output;
    private long _baseMs;
    private long _startBytes;
    private int _expectedStops;
    private float _volume = 1f;

    public event Action? PlaybackEnded;

    public bool IsLoaded => _reader is not null;

    public bool IsPlaying => _output?.PlaybackState == PlaybackState.Playing;

    public long DurationMs => _reader is null ? 0 : (long)_reader.TotalTime.TotalMilliseconds;

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            if (_output is not null) _output.Volume = _volume;
        }
    }

    /// <summary>Position in ms, clamped to the duration.</summary>
    public long PositionMs
    {
        get
        {
            if (_output is null || _reader is null) return 0;
            // The device counter resets only on Stop(). After a natural end it keeps counting from its old value,
            // so playback time is measured from _startBytes, the counter value at the last reposition.
            var bytes = Math.Max(0, _output.GetPosition() - _startBytes);
            var played = bytes * 1000 / _output.OutputWaveFormat.AverageBytesPerSecond;
            return Math.Min(DurationMs, _baseMs + played);
        }
    }

    /// <summary>Opens a song. On failure throws AudioOpenException and keeps the previous song.</summary>
    public void Open(string path)
    {
        var reader = AudioReader.Open(path);
        var output = new WaveOut { BufferMilliseconds = 50 };
        try
        {
            output.Init(reader.Stream);
        }
        catch (Exception ex)
        {
            output.Dispose();
            reader.Dispose();
            throw new AudioOpenException($"Cannot play {Path.GetFileName(path)}: {ex.Message}", ex);
        }
        Close();
        _reader = reader;
        _output = output;
        _output.Volume = _volume;
        _output.PlaybackStopped += OnPlaybackStopped;
        _baseMs = 0;
        _startBytes = 0;
        _expectedStops = 0;
    }

    public void Play()
    {
        if (_output is null) return;
        if (_output.PlaybackState == PlaybackState.Stopped && PositionMs >= DurationMs - 1) Seek(0);
        _output.Play();
    }

    public void Pause() => _output?.Pause();

    public void Stop() => MoveTo(0, resume: false);

    public void Seek(long ms) => MoveTo(ms, resume: IsPlaying);

    private void MoveTo(long ms, bool resume)
    {
        if (_output is null || _reader is null) return;
        ms = Math.Clamp(ms, 0, DurationMs);
        if (_output.PlaybackState != PlaybackState.Stopped)
        {
            _expectedStops++;
            _output.Stop();
            _startBytes = 0;
        }
        else
        {
            _startBytes = _output.GetPosition();
        }
        _reader.CurrentTime = TimeSpan.FromMilliseconds(ms);
        _baseMs = ms;
        if (resume) _output.Play();
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (_expectedStops > 0)
        {
            _expectedStops--;
            return;
        }
        PlaybackEnded?.Invoke();
    }

    private void Close()
    {
        if (_output is not null)
        {
            _output.PlaybackStopped -= OnPlaybackStopped;
            _output.Dispose();
            _output = null;
        }
        _reader?.Dispose();
        _reader = null;
    }

    public void Dispose() => Close();
}
