// Finds ffmpeg.exe and ffprobe.exe, and reads the audio format of a file with ffprobe. The app does not ship FFmpeg.
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace LrcEditor.Core;

/// <summary>The audio format of a file. Duration is null if the file does not give a reliable one.</summary>
public sealed record FfmpegFormat(int SampleRate, int Channels, TimeSpan? Duration)
{
    /// <summary>The bits of a lossless sample, or 0 if the format has no fixed size, such as MP3.</summary>
    public int Bits { get; init; }

    /// <summary>The time from the start of the file to the first audio sample, for example in a video file.</summary>
    public TimeSpan Delay { get; init; }
}

/// <summary>The full paths of the two programs.</summary>
public sealed record FfmpegTools(string Ffmpeg, string Ffprobe)
{
    private const string FFMPEG_FILE = "ffmpeg.exe";
    private const string FFPROBE_FILE = "ffprobe.exe";
    private const int PROBE_TIMEOUT_MS = 15000;
    private const int STOP_TIMEOUT_MS = 2000;

    /// <summary>ffprobe rounds the start times, so a smaller difference is not a delay.</summary>
    private const double MIN_DELAY_SECONDS = 0.001;

    private static volatile string? _customFolder;

    /// <summary>The folder from the settings, or null. It comes before the app folder and the PATH.</summary>
    public static string? CustomFolder
    {
        get => _customFolder;
        set => _customFolder = value;
    }

    /// <summary>
    /// Searches the folder from the settings, the app folder and the PATH. Returns null if no folder has both.
    /// </summary>
    public static FfmpegTools? Find() =>
        Find([CustomFolder, AppContext.BaseDirectory, .. (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')]);

    /// <summary>
    /// Returns the tools from the first folder that holds both. It skips relative folders, because they depend on the
    /// current folder.
    /// </summary>
    public static FfmpegTools? Find(IEnumerable<string?> folders)
    {
        foreach (var entry in folders)
        {
            var folder = entry?.Trim().Trim('"');
            if (string.IsNullOrEmpty(folder) || !Path.IsPathFullyQualified(folder)) continue;
            var tools = new FfmpegTools(Path.Combine(folder, FFMPEG_FILE), Path.Combine(folder, FFPROBE_FILE));
            if (File.Exists(tools.Ffmpeg) && File.Exists(tools.Ffprobe)) return tools;
        }
        return null;
    }

    /// <summary>Reads the format of the first audio stream.</summary>
    /// <exception cref="InvalidDataException">FFmpeg cannot read the file, or the file has no audio.</exception>
    public FfmpegFormat Probe(string path)
    {
        using var process = Start(Ffprobe,
            ["-v", "warning", .. InputOptions, "-select_streams", "a:0", "-show_entries",
                "stream=sample_rate,channels,start_time,duration,bits_per_sample,bits_per_raw_sample"
                + ":format=nb_streams,start_time,duration",
                "-of", "json", InputUrl(path)]);
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(PROBE_TIMEOUT_MS))
        {
            Stop(process);
            throw new InvalidDataException("ffprobe did not answer.");
        }
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidDataException(LastLine(errors.Result) ?? "ffprobe failed.");
        var format = Parse(output.Result);
        // For a file without a duration, such as raw AAC, ffprobe guesses one and warns.
        return errors.Result.Contains("Estimating duration", StringComparison.OrdinalIgnoreCase)
            ? format with { Duration = null }
            : format;
    }

    /// <summary>Reads the JSON that ffprobe writes.</summary>
    /// <exception cref="InvalidDataException">The text has no audio stream with a sample rate and channels.</exception>
    public static FfmpegFormat Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("streams", out var streams) && streams.GetArrayLength() > 0)
            {
                var stream = streams[0];
                if (Number(stream, "sample_rate") is { } rate and > 0 &&
                    Number(stream, "channels") is { } channels and > 0)
                {
                    var hasFile = root.TryGetProperty("format", out var file);
                    // The duration of the file includes the video, so it counts only if the audio is alone.
                    var isAlone = hasFile && Number(file, "nb_streams") is not > 1;
                    var seconds = Number(stream, "duration") ?? (isAlone ? Number(file, "duration") : null);
                    var delay = hasFile && Number(stream, "start_time") is { } start &&
                                Number(file, "start_time") is { } fileStart
                        ? start - fileStart
                        : 0;
                    return new FfmpegFormat((int)rate, (int)channels,
                        seconds is > 0 ? TimeSpan.FromSeconds(seconds.Value) : null)
                    {
                        Bits = (int)(Number(stream, "bits_per_raw_sample") ?? Number(stream, "bits_per_sample") ?? 0),
                        Delay = delay >= MIN_DELAY_SECONDS ? TimeSpan.FromSeconds(delay) : TimeSpan.Zero,
                    };
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or OverflowException)
        {
            throw new InvalidDataException("ffprobe gave an unknown answer.", ex);
        }
        throw new InvalidDataException("The file has no audio stream.");
    }

    /// <summary>ffprobe writes some numbers as JSON strings.</summary>
    private static double? Number(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number) return value.GetDouble();
        return double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }

    /// <summary>
    /// Input options for both programs. Only local files are allowed, so that a playlist file cannot start a download.
    /// </summary>
    internal static string[] InputOptions => ["-protocol_whitelist", "file"];

    /// <summary>The file prefix stops FFmpeg from reading a file name as another protocol or as an option.</summary>
    internal static string InputUrl(string path) => "file:" + Path.GetFullPath(path);

    internal static string? LastLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();

    /// <summary>Starts a program without a window, with its output and errors redirected.</summary>
    /// <exception cref="InvalidDataException">Windows cannot start the program.</exception>
    internal static Process Start(string program, IEnumerable<string> arguments)
    {
        var info = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        try
        {
            return Process.Start(info)!;
        }
        catch (Win32Exception ex)
        {
            throw new InvalidDataException($"Cannot start {Path.GetFileName(program)}: {ex.Message}", ex);
        }
    }

    /// <summary>Ends a program and waits until it no longer holds the song file.</summary>
    internal static void Stop(Process process)
    {
        try
        {
            process.Kill();
            process.WaitForExit(STOP_TIMEOUT_MS);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // It already ended.
        }
    }
}
