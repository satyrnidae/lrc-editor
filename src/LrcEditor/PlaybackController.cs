// Plays one song through NAudio WaveOut. Position comes from the output device clock, not the read-ahead position.
// Playback starts on the decoder stream. When an exact in-memory copy of the song is ready, playback moves to it,
// because decoder seeks in compressed files can land seconds away from the requested time. A preview plays
// the vocals, or the song without them, in place of the song. A speed other than 1 plays through SoundTouch, which
// keeps the pitch.
// A jog stops the output and plays short samples through an output of its own. A step of a paused playhead is a short
// jog, which ends by itself.
using LrcEditor.Core;
using NAudio.Wave;

namespace LrcEditor;

public sealed class PlaybackController : IDisposable
{
    private AudioReader? _reader;

    // The stream that playback reads: the reader stream, or the exact copy after UseExactCopy.
    private WaveStream? _stream;
    private PcmMemoryStream? _exact;
    private PcmMemoryStream? _preview;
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
    private float _metronomeGain = 1;
    private IBeatGrid? _metronomeGrid;

    // A jog: the playhead time, the play state to go back to, and the output of the samples if it could start.
    private long? _jogMs;
    private bool _jogResume;
    private JogSampleProvider? _jog;
    private WaveOut? _jogOutput;

    // Runs while the jog comes from a step. The output stays open between fast steps, for example from a held key.
    private readonly System.Windows.Forms.Timer _stepEnd = new() { Interval = STEP_END_MS };

    public PlaybackController() => _stepEnd.Tick += (_, _) => EndJog();

    public event Action? PlaybackEnded;

    public bool IsLoaded { get; private set; }

    /// <summary>True while playback reads a preview: the vocals, or the song without them.</summary>
    public bool PlaysPreview => _preview is not null;

    /// <summary>During a jog, this is the state that comes back after it.</summary>
    public bool IsPlaying => _jogMs is null ? _output?.PlaybackState == PlaybackState.Playing : _jogResume;

    public long DurationMs { get; private set; }

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            if (_output is not null) _output.Volume = _volume;
            if (_jogOutput is not null) _jogOutput.Volume = _volume;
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

    /// <summary>The factor for the click level. The volume also applies to the clicks.</summary>
    public float MetronomeGain
    {
        get => _metronomeGain;
        set
        {
            _metronomeGain = value;
            if (_metronome is not null) _metronome.Gain = value;
        }
    }

    public IBeatGrid? MetronomeGrid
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

    /// <summary>
    /// The time from the last step to the end of its jog. It is longer than a sample and than the first pause of a held
    /// key.
    /// </summary>
    private const int STEP_END_MS = 600;

    /// <summary>Position in ms, clamped to the duration.</summary>
    public long PositionMs
    {
        get
        {
            if (_output is null) return 0;
            if (_jogMs is { } jogMs) return jogMs;
            // The device counter resets only on Stop(). After a natural end it keeps counting from its old value,
            // so playback time is measured from _startBytes, the counter value at the last reposition.
            var bytes = Math.Max(0, _output.GetPosition() - _startBytes);
            // The device plays output time. At a speed other than 1, one output second holds Speed song seconds.
            var played = PlaybackSpeed.SongMs(bytes, _output.OutputWaveFormat.AverageBytesPerSecond, _speed);
            return Math.Min(DurationMs, _baseMs + played);
        }
    }

    /// <summary>The decoder that opened the song.</summary>
    public SongDecoder Decoder { get; private set; }

    /// <summary>
    /// The FFmpeg programs that opened the song, or null for the Windows decoder. Each later read of the song uses them
    /// too, because the settings can change while the song is open.
    /// </summary>
    public FfmpegTools? Ffmpeg { get; private set; }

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
        Decoder = reader.Decoder;
        Ffmpeg = reader.Ffmpeg;
        IsLoaded = true;
        DurationMs = (long)reader.TotalTime.TotalMilliseconds;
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
        // During a preview the copy waits. Playback moves to it when the preview ends.
        if (_preview is not null || SwitchTo(copy))
        {
            _exact?.Dispose();
            _exact = copy;
            // Nothing reads the song file from here on. The file is then free, so that its tags can change.
            _reader?.Dispose();
            _reader = null;
        }
        else
        {
            copy.Dispose();
        }
    }

    /// <summary>
    /// Plays the given track in place of the song, at the same position and play state. Null ends the preview
    /// and goes back to the song. The controller owns the track from here on. Returns false if the output cannot
    /// start; playback then stays where it was.
    /// </summary>
    public bool UsePreview(PcmMemoryStream? preview)
    {
        if (_output is null || (_exact ?? _reader?.Stream) is not { } song)
        {
            preview?.Dispose();
            return false;
        }
        var target = preview ?? song;
        if (!SwitchTo(target))
        {
            preview?.Dispose();
            return false;
        }
        _preview?.Dispose();
        _preview = preview;
        return true;
    }

    /// <summary>Moves the output to another stream at the same position and play state.</summary>
    private bool SwitchTo(WaveStream stream) => SwitchTo(stream, PositionMs, IsPlaying);

    private bool SwitchTo(WaveStream stream, long position, bool playing)
    {
        EndJog();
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
            Gain = _metronomeGain,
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
        if (_stepEnd.Enabled) EndJog();
        if (_jogMs is not null)
        {
            _jogResume = true;
            return;
        }
        if (_output.PlaybackState == PlaybackState.Stopped &&
            (_stream.Position >= _stream.Length || PositionMs >= DurationMs - END_TOLERANCE_MS))
            Seek(0);
        _output.Play();
    }

    public void Pause()
    {
        if (_jogMs is not null) _jogResume = false;
        else _output?.Pause();
    }

    public void Stop()
    {
        EndJog();
        MoveTo(0, resume: false);
    }

    public void Seek(long ms)
    {
        EndJog();
        MoveTo(ms, resume: IsPlaying);
    }

    /// <summary>
    /// Moves the playhead while the user drags it, and plays a short sample of the song from there. The first call
    /// stops the playback. EndJog, or any other move, goes back to it.
    /// </summary>
    public void Jog(long ms)
    {
        if (_output is null || _stream is null) return;
        // A drag that starts after a step takes over its jog.
        _stepEnd.Stop();
        ms = Math.Clamp(ms, 0, DurationMs);
        if (_jogMs is null)
        {
            _jogResume = IsPlaying;
            MoveTo(ms, resume: false);
            StartJogOutput(_stream);
        }
        _jogMs = ms;
        _jog?.MoveTo(ms);
    }

    /// <summary>
    /// Moves the playhead by a step. During playback it is a seek. Otherwise a short sample of the song plays from
    /// there, as in a jog.
    /// </summary>
    public void Step(long ms)
    {
        if (IsPlaying)
        {
            Seek(ms);
            return;
        }
        Jog(ms);
        if (_jogMs is not null) _stepEnd.Start();
    }

    /// <summary>Ends a jog. The playhead stays, and playback goes on from there if it ran before the jog.</summary>
    public void EndJog()
    {
        _stepEnd.Stop();
        if (_jogMs is not { } ms) return;
        CloseJogOutput();
        _jogMs = null;
        MoveTo(ms, _jogResume);
    }

    /// <summary>If the output cannot start, the jog moves the playhead without sound.</summary>
    private void StartJogOutput(WaveStream stream)
    {
        var output = new WaveOut { BufferMilliseconds = 50 };
        try
        {
            var jog = new JogSampleProvider(stream);
            output.Init(jog);
            output.Volume = _volume;
            output.Play();
            (_jog, _jogOutput) = (jog, output);
        }
        catch (Exception)
        {
            output.Dispose();
        }
    }

    private void CloseJogOutput()
    {
        // The stream is free after End, also if the audio thread of the output still runs.
        _jog?.End();
        _jogOutput?.Dispose();
        _jog = null;
        _jogOutput = null;
    }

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
        _stepEnd.Stop();
        CloseJogOutput();
        _jogMs = null;
        DetachOutput();
        _exact?.Dispose();
        _exact = null;
        _preview?.Dispose();
        _preview = null;
        _stream = null;
        _reader?.Dispose();
        _reader = null;
        IsLoaded = false;
        DurationMs = 0;
    }

    /// <summary>Closes the song. IsLoaded is false after it, and Open can load another song.</summary>
    public void Unload() => Close();

    public void Dispose()
    {
        Close();
        _stepEnd.Dispose();
    }
}
