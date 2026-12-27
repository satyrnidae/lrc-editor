// Plays one song through NAudio WaveOut. Position comes from the output device clock, not the read-ahead position.
// Playback starts on the decoder stream. When an exact in-memory copy of the song is ready, playback moves to it,
// because decoder seeks in compressed files can land seconds away from the requested time. A vocal preview plays
// the extracted vocals in place of the song. A speed other than 1 plays through SoundTouch, which keeps the pitch.
using LrcEditor.Core;
using NAudio.Wave;

namespace LrcEditor;

public sealed class PlaybackController : IDisposable
{
    private AudioReader? _reader;

    // The stream that playback reads: the reader stream, or the exact copy after UseExactCopy.
    private WaveStream? _stream;
    private PcmMemoryStream? _exact;
    private PcmMemoryStream? _vocals;
    private WaveOut? _output;
    private long _baseMs;
    private long _startBytes;
    private int _expectedStops;
    private float _volume = 1f;
    private MetronomeSampleProvider? _metronome;

    // The tempo stage of the output, or null at speed 1. A seek clears the samples that it holds.
    private TempoSampleProvider? _stretch;
    private double _speed = 1;
    private bool _metronomeOn;
    private BeatGrid? _metronomeGrid;

    public event Action? PlaybackEnded;

    public bool IsLoaded => _reader is not null;

    /// <summary>True while playback reads the extracted vocals.</summary>
    public bool PlaysVocals => _vocals is not null;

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

    /// <summary>
    /// Playback speed, for example 0.5 for half speed. The pitch stays. A change keeps the position and play state.
    /// </summary>
    public double Speed
    {
        get => _speed;
        set
        {
            if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (PlaybackSpeed.Same(value, _speed)) return;
            // The position needs the old speed, so it is read before the change.
            var position = PositionMs;
            var playing = IsPlaying;
            var old = _speed;
            _speed = value;
            // A new output picks up the speed, and the position counts from the switch.
            if (_stream is not null && !SwitchTo(_stream, position, playing)) _speed = old;
        }
    }

    /// <summary>Adds clicks on the beats of <see cref="MetronomeGrid"/> while it plays.</summary>
    public bool MetronomeOn
    {
        get => _metronomeOn;
        set
        {
            _metronomeOn = value;
            if (_metronome is not null) _metronome.Enabled = value;
        }
    }

    public BeatGrid? MetronomeGrid
    {
        get => _metronomeGrid;
        set
        {
            _metronomeGrid = value;
            if (_metronome is not null) _metronome.Grid = value;
        }
    }

    /// <summary>A stopped position this close to the duration is the song end.</summary>
    private const long END_TOLERANCE_MS = 50;

    /// <summary>Position in ms, clamped to the duration.</summary>
    public long PositionMs
    {
        get
        {
            if (_output is null || _reader is null) return 0;
            // The device counter resets only on Stop(). After a natural end it keeps counting from its old value,
            // so playback time is measured from _startBytes, the counter value at the last reposition.
            var bytes = Math.Max(0, _output.GetPosition() - _startBytes);
            // The device plays output time. At a speed other than 1, one output second holds Speed song seconds.
            var played = PlaybackSpeed.SongMs(bytes, _output.OutputWaveFormat.AverageBytesPerSecond, _speed);
            return Math.Min(DurationMs, _baseMs + played);
        }
    }

    /// <summary>Opens a song. On failure throws AudioOpenException and keeps the previous song.</summary>
    public void Open(string path)
    {
        var reader = AudioReader.Open(path);
        WaveOut output;
        MetronomeSampleProvider metronome;
        TempoSampleProvider? stretch;
        try
        {
            (output, metronome, stretch) = CreateOutput(reader.Stream);
        }
        catch (Exception ex)
        {
            reader.Dispose();
            throw new AudioOpenException($"Cannot play {Path.GetFileName(path)}: {ex.Message}", ex);
        }
        Close();
        _reader = reader;
        _stream = reader.Stream;
        Attach(output, metronome, stretch);
        _baseMs = 0;
    }

    /// <summary>
    /// Moves playback to an exact copy of the open song, at the same position and play state. The controller owns
    /// the copy from here on. If the output cannot start on the copy, playback stays on the decoder stream.
    /// </summary>
    public void UseExactCopy(PcmMemoryStream copy)
    {
        if (_output is null || _stream is null)
        {
            copy.Dispose();
            return;
        }
        // During a vocal preview the copy waits. Playback moves to it when the preview ends.
        if (_vocals is not null || SwitchTo(copy))
        {
            _exact?.Dispose();
            _exact = copy;
        }
        else
        {
            copy.Dispose();
        }
    }

    /// <summary>
    /// Plays the given vocal track in place of the song, at the same position and play state. Null ends the preview
    /// and goes back to the song. The controller owns the track from here on. Returns false if the output cannot
    /// start; playback then stays where it was.
    /// </summary>
    public bool UseVocals(PcmMemoryStream? vocals)
    {
        if (_output is null || _reader is null)
        {
            vocals?.Dispose();
            return false;
        }
        var target = vocals ?? (WaveStream?)_exact ?? _reader.Stream;
        if (!SwitchTo(target))
        {
            vocals?.Dispose();
            return false;
        }
        _vocals?.Dispose();
        _vocals = vocals;
        return true;
    }

    /// <summary>Moves the output to another stream at the same position and play state.</summary>
    private bool SwitchTo(WaveStream stream) => SwitchTo(stream, PositionMs, IsPlaying);

    private bool SwitchTo(WaveStream stream, long position, bool playing)
    {
        WaveOut output;
        MetronomeSampleProvider metronome;
        TempoSampleProvider? stretch;
        try
        {
            (output, metronome, stretch) = CreateOutput(stream);
        }
        catch (Exception)
        {
            return false;
        }
        DetachOutput();
        _stream = stream;
        _stream.CurrentTime = TimeSpan.FromMilliseconds(Math.Min(position, (long)stream.TotalTime.TotalMilliseconds));
        Attach(output, metronome, stretch);
        _baseMs = position;
        if (playing) _output!.Play();
        return true;
    }

    /// <summary>
    /// Builds the output chain: stream, the SoundTouch tempo stage if the speed is not 1, then the metronome. At speed
    /// 1 the stage is left out, so that normal playback has no extra processing or delay.
    /// </summary>
    private (WaveOut Output, MetronomeSampleProvider Metronome, TempoSampleProvider? Stretch) CreateOutput(
        WaveStream stream)
    {
        var output = new WaveOut { BufferMilliseconds = 50 };
        var samples = stream.ToSampleProvider();
        var stretch = PlaybackSpeed.Same(_speed, 1) ? null : new TempoSampleProvider(samples, _speed);
        // Clicks go in after the tempo stage, so that SoundTouch does not smear them. The metronome places them at
        // the output time of each beat.
        var metronome = new MetronomeSampleProvider(stretch ?? samples, stream, stretch is null ? 1 : _speed)
        {
            Enabled = _metronomeOn,
            Grid = _metronomeGrid,
        };
        try
        {
            output.Init(metronome);
        }
        catch
        {
            output.Dispose();
            throw;
        }
        return (output, metronome, stretch);
    }

    private void Attach(WaveOut output, MetronomeSampleProvider metronome, TempoSampleProvider? stretch)
    {
        _output = output;
        _metronome = metronome;
        _stretch = stretch;
        _output.Volume = _volume;
        _output.PlaybackStopped += OnPlaybackStopped;
        _startBytes = 0;
        _expectedStops = 0;
    }

    private void DetachOutput()
    {
        if (_output is null) return;
        _output.PlaybackStopped -= OnPlaybackStopped;
        _output.Dispose();
        _output = null;
        _metronome = null;
        _stretch = null;
    }

    /// <summary>
    /// Starts or resumes playback. If playback stopped at the song end, it starts again from 0. After a natural end the
    /// device count can fall short of the duration, so the stream end also counts as the song end.
    /// </summary>
    public void Play()
    {
        if (_output is null || _stream is null) return;
        if (_output.PlaybackState == PlaybackState.Stopped &&
            (_stream.Position >= _stream.Length || PositionMs >= DurationMs - END_TOLERANCE_MS))
            Seek(0);
        _output.Play();
    }

    public void Pause() => _output?.Pause();

    public void Stop() => MoveTo(0, resume: false);

    public void Seek(long ms) => MoveTo(ms, resume: IsPlaying);

    private void MoveTo(long ms, bool resume)
    {
        if (_output is null || _stream is null) return;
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
        _stream.CurrentTime = TimeSpan.FromMilliseconds(ms);
        // The tempo stage still holds samples from before the seek, and the metronome counts from the old time.
        _stretch?.Clear();
        _metronome?.Resync();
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
        DetachOutput();
        _exact?.Dispose();
        _exact = null;
        _vocals?.Dispose();
        _vocals = null;
        _stream = null;
        _reader?.Dispose();
        _reader = null;
    }

    /// <summary>Closes the song. IsLoaded is false after it, and Open can load another song.</summary>
    public void Unload() => Close();

    public void Dispose() => Close();
}
