// Tests for LyricAligner: the prompt, and the run from song file to line times with a fake recognizer.
using NAudio.Wave;

namespace LrcEditor.Core.Tests;

public sealed class LyricAlignerTests : IDisposable
{
    private readonly string _song =
        Path.Combine(Path.GetTempPath(), "lrc-align-" + Guid.NewGuid().ToString("N") + ".wav");

    public LyricAlignerTests()
    {
        // 5 s of stereo silence at 44.1 kHz.
        using var writer = new WaveFileWriter(_song, WaveFormat.CreateIeeeFloatWaveFormat(44100, 2));
        writer.WriteSamples(new float[44100 * 2 * 5], 0, 44100 * 2 * 5);
    }

    public void Dispose() => File.Delete(_song);

    [Fact]
    public void Prompt_JoinsLines() => Assert.Equal("one two three", LyricAligner.Prompt(["one two", "three"]));

    [Fact]
    public void Prompt_CutsTo150Words() =>
        Assert.Equal(150, LyricAligner.Prompt([string.Join(' ', Enumerable.Repeat("w", 200))]).Split(' ').Length);

    [Fact]
    public void Prompt_CountsEachCjkCharacter() =>
        Assert.Equal(150, LyricAligner.Prompt([string.Concat(Enumerable.Repeat("我爱你", 100))]).Length);

    [Fact]
    public void Prompt_MixedText_CutsInsideCjkWord() =>
        Assert.Equal(string.Join(' ', Enumerable.Repeat("w", 148)) + " 我爱",
            LyricAligner.Prompt([string.Join(' ', Enumerable.Repeat("w", 148)) + " 我爱你"]));

    [Fact]
    public async Task AlignAsync_PassesPromptAndMapsWords()
    {
        var fake = new FakeRecognizer([new TimedWord("one", 1000), new TimedWord("two", 3000)]);
        var r = await LyricAligner.AlignAsync(_song, ["one", "two"], fake, null, CancellationToken.None);
        Assert.Equal([new LineTiming(0, 1000, true), new LineTiming(1, 3000, true)], r);
        Assert.Equal("one two", fake.Prompt);
        Assert.InRange(fake.SampleCount, 80000 - 512, 80000 + 512);
    }

    [Fact]
    public async Task AlignAsync_PassesLyricLanguage()
    {
        var fake = new FakeRecognizer([]);
        await LyricAligner.AlignAsync(_song, ["running down, running down", "like a river over me"], fake, null,
            CancellationToken.None);
        Assert.Equal("en", fake.Language);
    }

    [Fact]
    public async Task AlignAsync_Stereo_HearsVocalsWithOverlapThenMix()
    {
        var fake = new FakeRecognizer([]);
        await LyricAligner.AlignAsync(_song, ["one"], fake, null, CancellationToken.None);
        Assert.Equal([true, false], fake.Overlaps);
    }

    [Fact]
    public async Task AlignAsync_Mono_HearsOnce()
    {
        var mono = Path.Combine(Path.GetTempPath(), "lrc-align-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            await using (var writer = new WaveFileWriter(mono, WaveFormat.CreateIeeeFloatWaveFormat(44100, 1)))
                writer.WriteSamples(new float[44100], 0, 44100);
            var fake = new FakeRecognizer([]);
            await LyricAligner.AlignAsync(mono, ["one"], fake, null, CancellationToken.None);
            Assert.Equal([true], fake.Overlaps);
        }
        finally
        {
            File.Delete(mono);
        }
    }

    [Fact]
    public async Task AlignAsync_MergesPassesBySlot()
    {
        // The vocal pass hears nothing of the lyrics; the mix pass hears both lines.
        var fake = new FakeRecognizer([new TimedWord("noise", 1000)],
            [new TimedWord("one", 1000), new TimedWord("two", 3000)]);
        var r = await LyricAligner.AlignAsync(_song, ["one", "two"], fake, null, CancellationToken.None);
        Assert.Equal([new LineTiming(0, 1000, true), new LineTiming(1, 3000, true)], r);
    }

    [Fact]
    public async Task AlignAsync_ReportsStages()
    {
        var stages = new List<string>();
        var progress = new SyncProgress<(string Stage, double Fraction)>(p => stages.Add(p.Stage));
        await LyricAligner.AlignAsync(_song, ["one"], new FakeRecognizer([]), progress, CancellationToken.None);
        Assert.Equal(["Extracting vocals", "Aligning"], stages.Distinct());
    }

    [Fact]
    public async Task AlignAsync_Canceled_Throws() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LyricAligner.AlignAsync(_song, ["one"], new FakeRecognizer([]), null, new CancellationToken(true)));

    [Fact]
    public async Task TranscribeAsync_HearsVocalsOnceWithoutPrompt_AndMakesLines()
    {
        var fake = new FakeRecognizer([new TimedWord("one", 1000), new TimedWord("two", 3000)]);
        var r = await LyricAligner.TranscribeAsync(_song, fake, null, CancellationToken.None);
        Assert.Equal([new LyricLine(1000, "one"), new LyricLine(3000, "two")], r);
        Assert.Equal("", fake.Prompt);
        Assert.Equal("auto", fake.Language);
        Assert.Equal([true], fake.Overlaps);
    }

    [Fact]
    public async Task TranscribeAsync_ReportsStages()
    {
        var stages = new List<string>();
        var progress = new SyncProgress<(string Stage, double Fraction)>(p => stages.Add(p.Stage));
        await LyricAligner.TranscribeAsync(_song, new FakeRecognizer([]), progress, CancellationToken.None);
        Assert.Equal(["Extracting vocals", "Transcribing"], stages.Distinct());
    }

    [Fact]
    public async Task TranscribeAsync_Canceled_Throws() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            LyricAligner.TranscribeAsync(_song, new FakeRecognizer([]), null, new CancellationToken(true)));

    /// <summary>Returns the first word list for the first call, and the second list (or the first) later.</summary>
    private sealed class FakeRecognizer(IReadOnlyList<TimedWord> words, IReadOnlyList<TimedWord>? later = null)
        : IWordRecognizer
    {
        public List<bool> Overlaps { get; } = [];
        public string? Prompt { get; private set; }
        public string? Language { get; private set; }
        public int SampleCount { get; private set; }

        public Task<IReadOnlyList<TimedWord>> RecognizeAsync(float[] samples16K, string prompt, string language,
            bool overlap, IProgress<double>? progress, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Prompt = prompt;
            Language = language;
            Overlaps.Add(overlap);
            SampleCount = samples16K.Length;
            progress?.Report(1);
            return Task.FromResult(Overlaps.Count > 1 && later is not null ? later : words);
        }
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
