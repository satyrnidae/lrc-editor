// Tests for AudioReader: opening a generated WAV, seeking, and failure wrapping.

using NAudio.Wave;

namespace LrcEditor.Core.Tests;

public sealed class AudioReaderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("audio").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string MakeWav()
    {
        var path = Path.Combine(_dir, "tone.wav");
        using var writer = new WaveFileWriter(path, new WaveFormat(44100, 16, 1));
        var samples = new float[44100];
        for (var i = 0; i < samples.Length; i++) samples[i] = (float)Math.Sin(i * 0.05) * 0.5f;
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    [Fact]
    public void Wav_OpensWithDuration()
    {
        using var reader = AudioReader.Open(MakeWav());
        Assert.InRange(reader.TotalTime.TotalMilliseconds, 990, 1010);
        Assert.Equal(44100, reader.TotalFrames);
    }

    [Fact]
    public void Seek_ThenRead_Works()
    {
        using var reader = AudioReader.Open(MakeWav());
        reader.CurrentTime = TimeSpan.FromSeconds(0.5);
        Assert.Equal(100, reader.Samples.Read(new float[100]));
    }

    [Fact]
    public void TextFileAsMp3_Throws()
    {
        var path = Path.Combine(_dir, "x.mp3");
        File.WriteAllText(path, "not audio");
        Assert.Throws<AudioOpenException>(() => AudioReader.Open(path));
    }

    [Fact]
    public void MissingFile_Throws() =>
        Assert.Throws<AudioOpenException>(() => AudioReader.Open(Path.Combine(_dir, "none.flac")));
}
