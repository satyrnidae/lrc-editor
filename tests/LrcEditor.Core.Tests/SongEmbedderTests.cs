// Tests for SongEmbedder: the PCM copy of a song with its samples and tags, and the cases that keep the song file.
using System.Diagnostics;
using NAudio.Wave;

namespace LrcEditor.Core.Tests;

public sealed class SongEmbedderTests : IDisposable
{
    private const int RATE = 44100;

    private readonly string _dir = Directory.CreateTempSubdirectory("embed").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>A song of one second with a sine and tags.</summary>
    private string Song(string name, params string[] options)
    {
        var path = Path.Combine(_dir, name);
        using var process = Process.Start(new ProcessStartInfo(FfmpegTools.Find()!.Ffmpeg,
            ["-v", "error", "-nostdin", "-f", "lavfi", "-i", $"sine=440:sample_rate={RATE}:duration=1", "-af",
                "volume=6,pan=stereo|c0=c0|c1=-0.5*c0", .. options, path]) { CreateNoWindow = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return path;
    }

    private static float[] Samples(AudioReader reader)
    {
        var all = new List<float>();
        var buffer = new float[4096];
        int read;
        while ((read = reader.Samples.Read(buffer)) > 0) all.AddRange(buffer.AsSpan(0, read));
        return [.. all];
    }

    /// <summary>
    /// The copy differs by at most one step of its sample size. A lossy song can go above full scale, and PCM cannot.
    /// </summary>
    private static void AssertClose(float[] expected, float[] samples, int bits)
    {
        var largest = expected.Zip(samples, (a, b) => Math.Abs(Math.Clamp((double)a, -1, 1) - b)).Max();
        // Positive full scale is one step below 1.
        Assert.InRange(largest, 0, 1.01 / (1 << (bits - 1)));
    }

    /// <summary>Opens the copy without FFmpeg, as another computer does.</summary>
    private (WaveFormat File, float[] Samples) Open(EmbeddedSong song)
    {
        var path = Path.Combine(_dir, "copy.wav");
        File.WriteAllBytes(path, song.Data);
        using var wav = new WaveFileReader(path);
        using var reader = AudioReader.Open(path, () => null);
        return (wav.WaveFormat, Samples(reader));
    }

    [FfmpegTheory]
    [InlineData("a.flac", 16, "-sample_fmt", "s16")]
    [InlineData("b.flac", 24, "-sample_fmt", "s32", "-bits_per_raw_sample", "24")]
    [InlineData("c.wv", 24, "-sample_fmt", "s32p")]
    public void Read_LosslessSong_KeepsTheExactSamples(string name, int bits, params string[] options)
    {
        var path = Song(name, options);
        var song = SongEmbedder.Read(path, name, FfmpegTools.Find());
        Assert.Equal(Path.ChangeExtension(name, ".wav"), song.FileName);
        var (format, samples) = Open(song);
        Assert.Equal((WaveFormatEncoding.Pcm, bits, RATE, 2),
            (format.Encoding, format.BitsPerSample, format.SampleRate, format.Channels));
        using var original = AudioReader.Open(path);
        var expected = Samples(original);
        Assert.Equal(RATE * 2, expected.Length);
        // 32-bit WavPack has more bits than the copy.
        if (name.EndsWith(".flac", StringComparison.Ordinal)) Assert.Equal(expected, samples);
        else AssertClose(expected, samples, bits);
    }

    [FfmpegTheory]
    [InlineData("a.mp3")]
    [InlineData("a.m4a")]
    [InlineData("a.opus")]
    public void Read_LossySong_HasTheSamplesOfThePlayback(string name)
    {
        var path = Song(name);
        var (format, samples) = Open(SongEmbedder.Read(path, name, FfmpegTools.Find()));
        Assert.Equal(16, format.BitsPerSample);
        using var original = AudioReader.Open(path);
        var expected = Samples(original);
        Assert.Equal(expected.Length, samples.Length);
        AssertClose(expected, samples, 16);
    }

    [FfmpegFact]
    public void Read_CopiesTheTags()
    {
        const string LYRICS = "[00:00.50]one";
        var path = Song("t.flac", "-metadata", "title=Tïtle", "-metadata", "artist=Artist", "-metadata", "album=Album",
            "-metadata", "composer=Writer", "-metadata", "lyrics=" + LYRICS);
        var song = SongEmbedder.Read(path, "t.flac", FfmpegTools.Find());
        Open(song);
        var copy = Path.Combine(_dir, "copy.wav");
        Assert.Equal(SongTags.Read(path), SongTags.Read(copy));
        Assert.Equal("Tïtle", SongTags.Read(copy)["ti"]);
        Assert.Equal("Writer", SongTags.Read(copy)["au"]);
        Assert.Equal(LYRICS, SongTags.ReadLyrics(copy)?.Trim());
    }

    [FfmpegFact]
    public void Read_TooLongForPcm_KeepsTheSongFile()
    {
        var path = Song("a.flac");
        var song = SongEmbedder.Read(path, "a.flac", FfmpegTools.Find(), 1000);
        Assert.Equal("a.flac", song.FileName);
        Assert.Equal(File.ReadAllBytes(path), song.Data);
    }

    [FfmpegFact]
    public void Read_NotAudio_KeepsTheFile()
    {
        var path = Path.Combine(_dir, "x.flac");
        File.WriteAllText(path, "not audio");
        var song = SongEmbedder.Read(path, "x.flac", FfmpegTools.Find());
        Assert.Equal("x.flac", song.FileName);
        Assert.Equal(9, song.Data.Length);
    }

    [Theory]
    [InlineData("a.mp3", "Song.mp3", "Song.mp3")]
    // The song plays from the PCM copy of a project, and the project names the original file.
    [InlineData("hash.wav", "Song.flac", "Song.wav")]
    public void Read_WithoutFfmpeg_KeepsTheBytesAndNamesTheirFormat(string file, string name, string expected)
    {
        var path = Path.Combine(_dir, file);
        File.WriteAllBytes(path, [1, 2, 3]);
        var song = SongEmbedder.Read(path, name, null);
        Assert.Equal(expected, song.FileName);
        Assert.Equal([1, 2, 3], song.Data);
    }

    [FfmpegFact]
    public void Read_WavFile_StaysAsItIs()
    {
        var path = Song("a.wav");
        Assert.Equal(File.ReadAllBytes(path), SongEmbedder.Read(path, "a.wav", FfmpegTools.Find()).Data);
    }
}
