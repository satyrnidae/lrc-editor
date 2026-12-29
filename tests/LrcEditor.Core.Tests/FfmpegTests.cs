// Tests for the FFmpeg fallback: the search for the programs, the ffprobe answer, the decode with exact seeks, and the
// order of the decoders. The decode tests are skipped if FFmpeg is not installed.
using System.Diagnostics;
using NAudio.Wave;

namespace LrcEditor.Core.Tests;

/// <summary>A test that needs ffmpeg.exe and ffprobe.exe on the PATH.</summary>
public sealed class FfmpegFactAttribute : FactAttribute
{
    public FfmpegFactAttribute()
    {
        if (FfmpegTools.Find() is null) Skip = "FFmpeg is not installed.";
    }
}

public sealed class FfmpegTests : IDisposable
{
    private const int RATE = 44100;
    private const int FRAMES = RATE * 3;

    private readonly string _dir = Directory.CreateTempSubdirectory("ffmpeg").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>A stereo ramp, so that each frame shows its own position. The right channel is negative.</summary>
    private static float Left(long frame) => Step(frame) / 32768f;

    private static short Step(long frame) => (short)(frame % 30000 + 1);

    /// <summary>Encodes the ramp. WavPack is lossless, and NAudio cannot open it.</summary>
    private string Encode(string name, params string[] options)
    {
        var wav = Path.Combine(_dir, "source.wav");
        using (var writer = new WaveFileWriter(wav, new WaveFormat(RATE, 16, 2)))
        {
            var samples = new short[FRAMES * 2];
            for (var i = 0; i < FRAMES; i++) (samples[2 * i], samples[2 * i + 1]) = (Step(i), (short)-Step(i));
            writer.WriteSamples(samples, 0, samples.Length);
        }
        var path = Path.Combine(_dir, name);
        using var process = Process.Start(new ProcessStartInfo(FfmpegTools.Find()!.Ffmpeg,
            ["-v", "error", "-nostdin", "-i", wav, .. options, path]) { CreateNoWindow = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return path;
    }

    private string Folder(string name, params string[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, name)).FullName;
        foreach (var file in files) File.WriteAllText(Path.Combine(folder, file), "");
        return folder;
    }

    [Fact]
    public void Find_TakesTheFirstFolderWithBothPrograms()
    {
        var half = Folder("half", "ffmpeg.exe");
        var both = Folder("both", "ffmpeg.exe", "ffprobe.exe");
        var later = Folder("later", "ffmpeg.exe", "ffprobe.exe");
        var tools = FfmpegTools.Find([null, "", " ", "relative", ".", half, $"\"{both}\"", later]);
        Assert.Equal(Path.Combine(both, "ffmpeg.exe"), tools?.Ffmpeg);
        Assert.Equal(Path.Combine(both, "ffprobe.exe"), tools?.Ffprobe);
        Assert.Null(FfmpegTools.Find([half]));
    }

    [Fact]
    public void Parse_PrefersTheStreamDuration()
    {
        Assert.Equal(new FfmpegFormat(48000, 2, TimeSpan.FromSeconds(1.5)), FfmpegTools.Parse(
            """{"streams":[{"sample_rate":"48000","channels":2,"duration":"1.5"}],"format":{"duration":"9"}}"""));
        Assert.Equal(new FfmpegFormat(48000, 2, TimeSpan.FromSeconds(9)), FfmpegTools.Parse(
            """{"streams":[{"sample_rate":"48000","channels":2}],"format":{"duration":"9"}}"""));
        Assert.Null(FfmpegTools.Parse("""{"streams":[{"sample_rate":"48000","channels":2}],"format":{}}""").Duration);
    }

    [Theory]
    [InlineData(1, 9.0)]
    [InlineData(2, null)]
    public void Parse_FileDuration_CountsOnlyForASingleStream(int streams, double? seconds) =>
        Assert.Equal(seconds, FfmpegTools.Parse(
            "{\"streams\":[{\"sample_rate\":\"48000\",\"channels\":2}],\"format\":{\"nb_streams\":" + streams +
            ",\"duration\":\"9\"}}").Duration?.TotalSeconds);

    [Theory]
    [InlineData("0.500000", "0.000000", 500)]
    [InlineData("0.025057", "0.025056", 0)]
    [InlineData("0.025057", "0.025057", 0)]
    public void Parse_GivesTheDelayOfTheAudio(string stream, string file, int ms) =>
        Assert.Equal(ms, FfmpegTools.Parse(
            "{\"streams\":[{\"sample_rate\":\"48000\",\"channels\":2,\"start_time\":\"" + stream +
            "\"}],\"format\":{\"start_time\":\"" + file + "\"}}").Delay.TotalMilliseconds);

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"streams":[]}""")]
    [InlineData("""{"streams":[{"channels":2}]}""")]
    public void Parse_NoAudio_Throws(string json) =>
        Assert.Throws<InvalidDataException>(() => FfmpegTools.Parse(json));

    [FfmpegFact]
    public void Open_FileThatNAudioRefuses_GivesAllSamples()
    {
        using var reader = AudioReader.Open(Encode("odd name, 100% [1] ü.wv"));
        Assert.Equal(new { SampleRate = RATE, Channels = 2 },
            new { reader.Samples.WaveFormat.SampleRate, reader.Samples.WaveFormat.Channels });
        Assert.Equal(FRAMES, reader.TotalFrames);
        var buffer = new float[1000];
        long frame = 0;
        int read;
        while ((read = reader.Samples.Read(buffer)) > 0)
            for (var i = 0; i < read; i += 2, frame++)
            {
                Assert.Equal(Left(frame), buffer[i]);
                Assert.Equal(-Left(frame), buffer[i + 1]);
            }
        Assert.Equal(FRAMES, frame);
    }

    [FfmpegFact]
    public void Seek_LandsOnTheExactFrame()
    {
        using var stream = new FfmpegStream(FfmpegTools.Find()!, Encode("a.wv"));
        var samples = stream.ToSampleProvider();
        foreach (var frame in new[] { 100000L, 1, 33333, 0, FRAMES - 1 })
        {
            stream.Position = frame * stream.WaveFormat.BlockAlign;
            var buffer = new float[2];
            Assert.Equal(2, samples.Read(buffer));
            Assert.Equal(Left(frame), buffer[0]);
        }
        Assert.Equal(0, samples.Read(new float[2]));
        Assert.Equal(stream.Length, stream.Position);
        stream.Position = 0;
        Assert.Equal(2, samples.Read(new float[2]));
    }

    /// <summary>A video of 6 s. The audio starts after 0.5 s and lasts 3 s.</summary>
    private string EncodeLateAudio()
    {
        var path = Path.Combine(_dir, "late.mkv");
        using var process = Process.Start(new ProcessStartInfo(FfmpegTools.Find()!.Ffmpeg,
            ["-v", "error", "-nostdin", "-f", "lavfi", "-i", "color=s=64x64:d=6:r=10", "-itsoffset", "0.5",
                "-i", Encode("late.wv"), "-map", "0:v", "-map", "1:a", "-c:v", "mpeg4", "-c:a", "flac", path])
            { CreateNoWindow = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return path;
    }

    [FfmpegFact]
    public void Video_LengthAndSeekFollowTheAudio()
    {
        using var stream = new FfmpegStream(FfmpegTools.Find()!, EncodeLateAudio());
        Assert.Equal(FRAMES, stream.Length / stream.WaveFormat.BlockAlign);
        const int FRAME = RATE;
        stream.Position = (long)FRAME * stream.WaveFormat.BlockAlign;
        var buffer = new float[2];
        Assert.Equal(2, stream.ToSampleProvider().Read(buffer));
        // The file stores its times in ms, so the seek can be off by one ms.
        const int TOLERANCE = RATE / 1000;
        Assert.InRange((int)MathF.Round(buffer[0] * 32768), Step(FRAME) - TOLERANCE, Step(FRAME) + TOLERANCE);
    }

    [FfmpegFact]
    public void Read_FileErrorInTheMiddle_Throws()
    {
        var path = Encode("a.wav");
        using var stream = new FfmpegStream(FfmpegTools.Find()!, path);
        // Another program cannot read a locked part. For FFmpeg this is the same as a drive that fails.
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        file.Lock(file.Length / 2, file.Length / 4);
        var buffer = new byte[1 << 16];
        var ex = Assert.Throws<IOException>(() =>
        {
            while (stream.Read(buffer, 0, buffer.Length) > 0)
            {
            }
        });
        Assert.Contains("demuxing", ex.Message);
        Assert.Equal(0, stream.Read(buffer, 0, buffer.Length));

        // The drive works again.
        file.Unlock(file.Length / 2, file.Length / 4);
        stream.Position = 0;
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) total += read;
        Assert.Equal(stream.Length, total);
    }

    [FfmpegFact]
    public void Read_AfterADamagedEnd_GivesAShortSong()
    {
        var path = Encode("a.flac");
        using (var file = new FileStream(path, FileMode.Open)) file.SetLength(file.Length / 2);
        using var stream = new FfmpegStream(FfmpegTools.Find()!, path);
        var buffer = new byte[1 << 16];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0) total += read;
        Assert.InRange(total, 1, stream.Length - 1);
    }

    [FfmpegFact]
    public void Reader_GivesTheProgramsForLaterReads()
    {
        var path = Encode("a.mp3");
        using var ffmpeg = AudioReader.Open(path);
        Assert.Equal(FfmpegTools.Find(), ffmpeg.Ffmpeg);
        using var windows = AudioReader.Open(path, () => null);
        Assert.Null(windows.Ffmpeg);
    }

    [FfmpegFact]
    public void Surround_MixesDownToStereo()
    {
        using var reader = AudioReader.Open(Encode("six.wv", "-ac", "6"));
        Assert.Equal(2, reader.Samples.WaveFormat.Channels);
        Assert.Equal(FRAMES, reader.TotalFrames);
    }

    [FfmpegFact]
    public void FileWithoutADuration_CountsTheFrames()
    {
        // Raw AAC has no duration. The encoder adds up to 3 blocks of 1024 frames.
        using var stream = new FfmpegStream(FfmpegTools.Find()!, Encode("raw.aac"));
        Assert.InRange(stream.Length / stream.WaveFormat.BlockAlign, FRAMES, FRAMES + 3 * 1024);
        Assert.Equal(0, stream.Position);
    }

    [FfmpegFact]
    public void Open_NoDecoderReadsIt_NamesBothErrors()
    {
        var path = Path.Combine(_dir, "x.wv");
        File.WriteAllText(path, "not audio");
        var ex = Assert.Throws<AudioOpenException>(() => AudioReader.Open(path));
        Assert.Contains("Windows:", ex.Message);
        Assert.Contains("FFmpeg:", ex.Message);
    }

    [Fact]
    public void Open_WithoutFfmpeg_TellsHowToGetIt()
    {
        var path = Path.Combine(_dir, "x.wv");
        File.WriteAllText(path, "not audio");
        var ex = Assert.Throws<AudioOpenException>(() => AudioReader.Open(path, () => null));
        Assert.Contains("Tools > Options", ex.Message);
    }

    [Fact]
    public void Open_FfmpegCannotStart_UsesNAudio()
    {
        var path = Path.Combine(_dir, "a.wav");
        using (var writer = new WaveFileWriter(path, new WaveFormat(RATE, 16, 1))) writer.WriteSample(0.5f);
        var missing = new FfmpegTools(Path.Combine(_dir, "ffmpeg.exe"), Path.Combine(_dir, "ffprobe.exe"));
        using var reader = AudioReader.Open(path, () => missing);
        Assert.IsType<AudioFileReader>(reader.Stream);
        Assert.Equal(1, reader.Samples.Read(new float[1]));
    }

    [FfmpegFact]
    public void Open_WithFfmpeg_Mp3StartsAtTheFirstSample()
    {
        // An MP3 encoder adds silence at the start. The ramp has none, and FFmpeg removes the added part.
        using var reader = AudioReader.Open(Encode("a.mp3"));
        Assert.IsType<FfmpegStream>(reader.Stream);
        Assert.InRange(reader.TotalFrames, FRAMES - 2, FRAMES + 2);
    }
}
