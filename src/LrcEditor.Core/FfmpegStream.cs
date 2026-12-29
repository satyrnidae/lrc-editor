// Decodes a song with FFmpeg. The program writes 32-bit float PCM into a pipe, so there are no temporary files. A seek
// starts the program again at the new time.
using System.Diagnostics;
using System.Globalization;
using System.Text;
using NAudio.Wave;

namespace LrcEditor.Core;

public sealed class FfmpegStream : WaveStream
{
    // Output devices do not take the very high rates of DSD files.
    private const int MAX_RATE = 192000;
    private const int REDUCED_RATE = 48000;
    private const int MAX_CHANNELS = 2;

    /// <summary>FFmpeg writes this text if it cannot read the rest of the file.</summary>
    private const string INPUT_ERROR = "Error during demuxing";

    private readonly Lock _lock = new();
    private readonly string _path;
    private readonly TimeSpan _delay;
    private readonly StringBuilder _errors = new();
    private Process? _process;
    private long _position;
    private bool _ended;
    private volatile bool _inputFailed;
    private bool _disposed;

    /// <summary>
    /// Opens a song and decodes its first samples, so that a file that FFmpeg cannot decode fails here. Without a
    /// format, the stream keeps the sample rate of the song and mixes more than 2 channels down to 2.
    /// </summary>
    /// <exception cref="InvalidDataException">FFmpeg cannot decode the file.</exception>
    /// <exception cref="IOException">FFmpeg stopped with an error.</exception>
    public FfmpegStream(FfmpegTools tools, string path, WaveFormat? format = null)
    {
        Tools = tools;
        _path = path;
        var source = tools.Probe(path);
        _delay = source.Delay;
        WaveFormat = format ?? WaveFormat.CreateIeeeFloatWaveFormat(
            source.SampleRate > MAX_RATE ? REDUCED_RATE : source.SampleRate, Math.Min(source.Channels, MAX_CHANNELS));
        try
        {
            var first = new byte[WaveFormat.BlockAlign];
            if (Read(first, 0, first.Length) == 0)
                throw new InvalidDataException(ErrorText() ?? "FFmpeg found no sound in the file.");
            Length = source.Duration is { } duration
                ? (long)Math.Round(duration.TotalSeconds * WaveFormat.SampleRate) * WaveFormat.BlockAlign
                : first.Length + CountRest();
            Position = 0;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>The programs that decode the song.</summary>
    public FfmpegTools Tools { get; }

    /// <summary>32-bit float samples.</summary>
    public override WaveFormat WaveFormat { get; }

    public override long Length { get; }

    /// <summary>
    /// Byte position. A set value is clamped to the stream and rounded down to a whole frame. After the last sample it
    /// is at least the length, also if the file is shorter than its header says.
    /// </summary>
    public override long Position
    {
        get
        {
            lock (_lock) return _ended ? Math.Max(_position, Length) : _position;
        }
        set
        {
            lock (_lock)
            {
                var clamped = Math.Clamp(value, 0, Length);
                clamped -= clamped % WaveFormat.BlockAlign;
                if (clamped == _position && !_ended) return;
                StopProcess();
                _position = clamped;
                _ended = false;
            }
        }
    }

    /// <exception cref="IOException">FFmpeg stopped before the song end.</exception>
    public override int Read(byte[] buffer, int offset, int count)
    {
        lock (_lock)
        {
            if (_disposed || _ended) return 0;
            count -= count % WaveFormat.BlockAlign;
            _process ??= StartProcess();
            // The pipe can give less than asked, also a part of a frame. Only the song end gives a short read.
            var read = _process.StandardOutput.BaseStream.ReadAtLeast(buffer.AsSpan(offset, count), count, false);
            if (read < count)
            {
                _ended = true;
                ThrowIfFailed(_process);
            }
            read -= read % WaveFormat.BlockAlign;
            _position += read;
            return read;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_lock)
            {
                _disposed = true;
                StopProcess();
            }
        }
        base.Dispose(disposing);
    }

    /// <summary>The song length for a file that does not name it. It needs one full decode.</summary>
    private long CountRest()
    {
        var buffer = new byte[1 << 16];
        long total = 0;
        int read;
        while ((read = Read(buffer, 0, buffer.Length)) > 0) total += read;
        return total;
    }

    /// <summary>
    /// Waits for the end of the program, and throws if it failed. A damaged part of a song is not a failure. After a
    /// read error of the file, the exit code is 0, so the error text shows it.
    /// </summary>
    private void ThrowIfFailed(Process process)
    {
        process.WaitForExit();
        if (process.ExitCode != 0 || _inputFailed)
            throw new IOException(ErrorText() ?? "FFmpeg stopped before the song end.");
    }

    private Process StartProcess()
    {
        List<string> arguments = ["-v", "error", "-nostdin", .. FfmpegTools.InputOptions];
        // Before the input, FFmpeg jumps close to the time and then drops samples up to the exact time.
        if (_position > 0)
        {
            var frame = _position / WaveFormat.BlockAlign;
            // FFmpeg counts from the start of the file, but position 0 is the first sample of the audio.
            var seconds = (decimal)frame / WaveFormat.SampleRate + (decimal)_delay.TotalSeconds;
            arguments.AddRange(["-ss", seconds.ToString("0.000000", CultureInfo.InvariantCulture)]);
        }
        arguments.AddRange(["-i", FfmpegTools.InputUrl(_path), "-map", "0:a:0",
            "-ar", WaveFormat.SampleRate.ToString(CultureInfo.InvariantCulture),
            "-ac", WaveFormat.Channels.ToString(CultureInfo.InvariantCulture),
            "-c:a", "pcm_f32le", "-f", "f32le", "pipe:1"]);
        _inputFailed = false;
        var process = FfmpegTools.Start(Tools.Ffmpeg, arguments);
        // A full error pipe would block the program, so the errors are read all the time.
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            // The last error counts, but later decode errors do not hide a read error.
            if (_inputFailed) return;
            lock (_errors) _errors.Clear().Append(e.Data);
            _inputFailed = e.Data.Contains(INPUT_ERROR, StringComparison.OrdinalIgnoreCase);
        };
        process.BeginErrorReadLine();
        return process;
    }

    private string? ErrorText()
    {
        // Waits for the end of the program and of its error output.
        _process?.WaitForExit();
        lock (_errors) return _errors.Length > 0 ? _errors.ToString().Trim() : null;
    }

    private void StopProcess()
    {
        if (_process is null) return;
        FfmpegTools.Stop(_process);
        _process.Dispose();
        _process = null;
    }
}
