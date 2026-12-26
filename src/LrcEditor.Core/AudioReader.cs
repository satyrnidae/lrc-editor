// Opens a song as a seekable float sample stream. .ogg uses NAudio.Vorbis; other types use Media Foundation.
using NAudio.Vorbis;
using NAudio.Wave;

namespace LrcEditor.Core;

public sealed class AudioOpenException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class AudioReader : IDisposable
{
    private readonly WaveStream _stream;

    private AudioReader(WaveStream stream)
    {
        _stream = stream;
        Samples = stream as ISampleProvider ?? stream.ToSampleProvider();
    }

    public static AudioReader Open(string path)
    {
        var name = Path.GetFileName(path);
        if (!File.Exists(path)) throw new AudioOpenException($"File not found: {name}");
        try
        {
            WaveStream stream = Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase)
                ? new VorbisWaveReader(path)
                : new AudioFileReader(path);
            return new AudioReader(stream);
        }
        catch (Exception ex)
        {
            throw new AudioOpenException($"Cannot open {name}: {ex.Message}", ex);
        }
    }

    public ISampleProvider Samples { get; }

    public WaveStream Stream => _stream;

    public TimeSpan TotalTime => _stream.TotalTime;

    public TimeSpan CurrentTime
    {
        get => _stream.CurrentTime;
        set => _stream.CurrentTime = value;
    }

    public long TotalFrames => _stream.Length / _stream.WaveFormat.BlockAlign;

    public void Dispose() => _stream.Dispose();
}
