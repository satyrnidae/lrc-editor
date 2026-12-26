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
        Assert.Equal([new LineTiming(1000, true), new LineTiming(3000, true)], r);
        Assert.Equal("one two", fake.Prompt);
        Assert.InRange(fake.SampleCount, 80000 - 512, 80000 + 512);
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

    private sealed class FakeRecognizer(IReadOnlyList<TimedWord> words) : IWordRecognizer
    {
        public string? Prompt { get; private set; }
        public int SampleCount { get; private set; }

        public Task<IReadOnlyList<TimedWord>> RecognizeAsync(float[] samples16k, string prompt,
            IProgress<double>? progress, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Prompt = prompt;
            SampleCount = samples16k.Length;
            progress?.Report(1);
            return Task.FromResult(words);
        }
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
