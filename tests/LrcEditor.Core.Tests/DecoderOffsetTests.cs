// Tests for the time difference between the two decoders, and for the moves that correct a project.
using System.Diagnostics;

namespace LrcEditor.Core.Tests;

public sealed class DecoderOffsetTests : IDisposable
{
    private const int RATE = 8000;

    private readonly string _dir = Directory.CreateTempSubdirectory("offset").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static float[] Noise(int seconds)
    {
        var random = new Random(1);
        return [.. Enumerable.Range(0, seconds * RATE).Select(_ => random.NextSingle() - 0.5f)];
    }

    [Theory]
    [InlineData(0)]
    [InlineData(313)]
    [InlineData(-370)]
    public void Compare_FindsTheDelay(int delay)
    {
        var first = Noise(10);
        var second = delay >= 0 ? [.. new float[delay], .. first] : first[-delay..];
        Assert.Equal(delay, DecoderOffset.Compare(first, second, RATE));
    }

    [Fact]
    public void Compare_NoCommonSound_GivesNull()
    {
        var first = Noise(10);
        Assert.Null(DecoderOffset.Compare(first, [.. first.Reverse()], RATE));
        Assert.Null(DecoderOffset.Compare(new float[first.Length], new float[first.Length], RATE));
        Assert.Null(DecoderOffset.Compare([], [], RATE));
    }

    [Fact]
    public void Compare_DelayThatChanges_GivesNull()
    {
        var first = Noise(12);
        float[] second = [.. first[..(6 * RATE)], .. new float[200], .. first[(6 * RATE)..]];
        Assert.Null(DecoderOffset.Compare(first, second, RATE));
    }

    /// <summary>The first sample of each decode that is above the noise tells the true delay.</summary>
    [FfmpegTheory]
    [InlineData("a.mp3", true)]
    [InlineData("a.m4a", true)]
    [InlineData("a.flac", false)]
    [InlineData("a.wav", false)]
    [InlineData("a.opus", false)]
    public void Measure_EqualsTheDelayOfAClick(string name, bool late)
    {
        var tools = FfmpegTools.Find()!;
        var path = Path.Combine(_dir, name);
        using (var process = Process.Start(new ProcessStartInfo(tools.Ffmpeg,
                   ["-v", "error", "-nostdin", "-f", "lavfi", "-i",
                       "aevalsrc='if(gte(t,1),0.4*(random(0)-0.5)+0.4*sin(2*PI*300*t),0)':s=44100:d=8", path])
               { CreateNoWindow = true })!)
        {
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        var measured = DecoderOffset.Measure(path, tools);
        if (!late)
        {
            Assert.Equal(0, measured);
            return;
        }
        var expected = Start(path, () => null) - Start(path, () => tools);
        Assert.InRange(expected, 10, 100);
        Assert.InRange(measured!.Value - expected, -2, 2);
    }

    private static double Start(string path, Func<FfmpegTools?> find)
    {
        using var reader = AudioReader.Open(path, find);
        var channels = reader.Samples.WaveFormat.Channels;
        var samples = new float[reader.Samples.WaveFormat.SampleRate * 2 * channels];
        var read = reader.Samples.Read(samples);
        var at = Array.FindIndex(samples, 0, read, s => Math.Abs(s) > 0.15);
        var frame = at / channels;
        return frame * 1000.0 / reader.Samples.WaveFormat.SampleRate;
    }

    [Fact]
    public void Document_Shift_MovesLinesAndKeepsWords()
    {
        var words = WordTimes.Create("a b", [0, 300]);
        Assert.NotNull(words);
        var doc = new LyricDocument();
        doc.Add(0, "no time");
        doc.Add(20, "early");
        doc.Add(new LyricLine(1000, "a b", words));
        var events = 0;
        doc.Changed += () => events++;
        doc.Shift(-39);
        Assert.Equal([new LyricLine(0, "no time"), new LyricLine(0, "early"), new LyricLine(961, "a b", words)], doc.Lines);
        Assert.Equal(1, events);
        doc.Shift(39);
        Assert.Equal([0, 0, 1000], doc.Lines.Select(l => l.TimeMs));
    }

    [Fact]
    public void TempoMap_Shift_MovesEachGridPoint()
    {
        var map = new TempoMap([new TempoSection(0, 120, 250), new TempoSection(10000, 97, 10000),
            new TempoSection(20000, 97, 20100, true)], 3);
        var moved = map.Shift(-39);
        Assert.Equal([0, 9961, 19961], moved.Sections.Select(s => s.StartMs));
        Assert.Equal([211, 9961, 20061], moved.Sections.Select(s => s.OffsetMs));
        Assert.True(moved.Sections[2].RestartsBar);
        Assert.Equal(3, moved.BeatsPerBar);
        for (var ms = 100; ms < 30000; ms += 777) Assert.Equal(map.Nearest(ms, 1) - 39, moved.Nearest(ms - 39, 1));
    }

    [Fact]
    public void TempoMap_ShiftBelowZero_KeepsAscendingStarts()
    {
        var moved = new TempoMap([new TempoSection(0, 120, 0), new TempoSection(10, 90, 10),
            new TempoSection(20, 100, 20)]).Shift(-39);
        Assert.Equal([0, 1, 2], moved.Sections.Select(s => s.StartMs));
        Assert.Equal([-39, -29, -19], moved.Sections.Select(s => s.OffsetMs));
    }

    [Fact]
    public void Vocals_Shift_CutsOrAddsTheStart()
    {
        float[] samples = [.. Enumerable.Range(1, 40).Select(i => (float)i)];
        Assert.Same(samples, VocalExtractor.Shift(samples, 0));
        Assert.Equal(samples[16..], VocalExtractor.Shift(samples, -1));
        Assert.Equal([.. new float[16], .. samples], VocalExtractor.Shift(samples, 1));
        Assert.Empty(VocalExtractor.Shift(samples, -1000));
    }

    [Theory]
    [InlineData(SongDecoder.Ffmpeg)]
    [InlineData(SongDecoder.Windows)]
    [InlineData(null)]
    public void Project_KeepsTheDecoder(SongDecoder? decoder)
    {
        var project = Path.Combine(_dir, "a.lyricproj");
        ProjectFile.Save(project, Path.Combine(_dir, "a.mp3"), new LyricDocument(), decoder: decoder);
        Assert.Equal(decoder, ProjectFile.Load(project).Decoder);
    }
}
