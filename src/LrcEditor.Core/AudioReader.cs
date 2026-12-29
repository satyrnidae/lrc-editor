// Opens a song as a seekable float sample stream. FFmpeg decodes it, if it is installed. Without FFmpeg, .ogg uses
// NAudio.Vorbis and other types use Media Foundation.
using NAudio.Vorbis;
using NAudio.Wave;

namespace LrcEditor.Core;

public sealed class AudioOpenException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The decoder of a song. A project stores it, because the two can give different times.</summary>
public enum SongDecoder
{
    /// <summary>NAudio with Media Foundation or NAudio.Vorbis.</summary>
    Windows,
    Ffmpeg,
}

public sealed class AudioReader : IDisposable
{
    private readonly WaveStream _stream;

    private AudioReader(WaveStream stream)
    {
        _stream = stream;
        Samples = stream as ISampleProvider ?? stream.ToSampleProvider();
    }

    /// <summary>
    /// Opens a song with FFmpeg, or with NAudio if FFmpeg is missing or cannot open it. FFmpeg removes the silence that
    /// an MP3 or AAC encoder adds at the start. Media Foundation keeps it. A later read of the same song must give
    /// <see cref="Ffmpeg"/> of the first reader to the other overload, so that both agree on the times.
    /// </summary>
    /// <exception cref="AudioOpenException">No decoder can open the file.</exception>
    public static AudioReader Open(string path) => Open(path, FfmpegTools.Find);

    /// <summary>Like <see cref="Open(string)"/>, with another search for FFmpeg.</summary>
    public static AudioReader Open(string path, Func<FfmpegTools?> findFfmpeg)
    {
        var name = Path.GetFileName(path);
        if (!File.Exists(path)) throw new AudioOpenException($"File not found: {name}");
        Exception? first = null;
        if (findFfmpeg() is { } tools)
        {
            try
            {
                return new AudioReader(new FfmpegStream(tools, path));
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                first = ex;
            }
        }
        try
        {
            return new AudioReader(OpenWindows(path));
        }
        catch (Exception ex)
        {
            throw new AudioOpenException(first is null
                ? $"Cannot open {name}: {ex.Message}\n\nFFmpeg may be able to decode this file. Install FFmpeg, or " +
                  "set its folder in Tools > Options. Then open the song again."
                : $"Cannot open {name}.\n\nFFmpeg: {first.Message}\nWindows: {ex.Message}", ex);
        }
    }

    /// <summary>Opens a song without FFmpeg.</summary>
    internal static WaveStream OpenWindows(string path) =>
        Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase)
            ? new VorbisWaveReader(path)
            : new AudioFileReader(path);

    /// <summary>The decoder that reads this song.</summary>
    public SongDecoder Decoder => _stream is FfmpegStream ? SongDecoder.Ffmpeg : SongDecoder.Windows;

    /// <summary>The FFmpeg programs that read this song, or null if the Windows decoder reads it.</summary>
    public FfmpegTools? Ffmpeg => (_stream as FfmpegStream)?.Tools;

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
