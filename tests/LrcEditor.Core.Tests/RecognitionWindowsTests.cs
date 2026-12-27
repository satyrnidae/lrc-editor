// Tests for RecognitionWindows: the audio windows that Whisper reads, and the part of each window that keeps words.
namespace LrcEditor.Core.Tests;

public sealed class RecognitionWindowsTests
{
    [Fact]
    public void Plan_Overlap_KeepsWindowMiddles() =>
        Assert.Equal(
        [
            new RecognitionWindow(0, 10, 0, 7),
            new RecognitionWindow(5, 10, 7, 12),
            new RecognitionWindow(10, 10, 12, 17),
            new RecognitionWindow(15, 10, 17, 25),
        ], RecognitionWindows.Plan(25, 10, 5));

    [Fact]
    public void Plan_NoOverlap_KeepsWholeWindows() =>
        Assert.Equal(
        [
            new RecognitionWindow(0, 10, 0, 10),
            new RecognitionWindow(10, 10, 10, 20),
            new RecognitionWindow(20, 5, 20, 25),
        ], RecognitionWindows.Plan(25, 10, 10));

    [Fact]
    public void Plan_ShortAudio_OneWindow() =>
        Assert.Equal([new RecognitionWindow(0, 4, 0, 4)], RecognitionWindows.Plan(4, 10, 5));

    [Fact]
    public void Plan_NoAudio_NoWindows() => Assert.Empty(RecognitionWindows.Plan(0, 10, 5));

    [Theory]
    [InlineData(1000, 160, 80)]
    [InlineData(999, 160, 80)]
    [InlineData(1000, 160, 160)]
    [InlineData(161, 160, 80)]
    public void Plan_KeepRangesCoverAudioOnce(int samples, int window, int hop)
    {
        var plan = RecognitionWindows.Plan(samples, window, hop);
        Assert.Equal(0, plan[0].KeepFrom);
        Assert.Equal(samples, plan[^1].KeepTo);
        for (var k = 1; k < plan.Count; k++) Assert.Equal(plan[k - 1].KeepTo, plan[k].KeepFrom);
        Assert.All(plan, w => Assert.True(w.From <= w.KeepFrom && w.KeepTo <= w.From + w.Length && w.Length > 0));
    }

    [Fact]
    public void Place_ShiftsTimesAndDropsTokensOutsideKeepRange()
    {
        // Samples are 16 kHz, so a centisecond is 160 samples. The window starts at 1 s and keeps [1.5 s, 2.5 s).
        var window = new RecognitionWindow(16000, 32000, 24000, 40000);
        var placed = RecognitionWindows.Place(window, [(" early", 40L), (" kept", 50L), (" last", 149L),
            (" late", 150L)]);
        Assert.Equal([(" kept", 150L), (" last", 249L)], placed);
    }

    [Fact]
    public void Place_HeardTokens_KeepConfidenceAndSegmentStart()
    {
        var window = new RecognitionWindow(16000, 32000, 24000, 40000);
        var placed = RecognitionWindows.Place(window, [new HeardToken(" kept", 50, 0.3f, true)]);
        Assert.Equal([new HeardToken(" kept", 150, 0.3f, true)], placed);
    }

    [Fact]
    public void Plan_HopLargerThanWindow_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => RecognitionWindows.Plan(100, 10, 11));

    [Fact]
    public void Loudest_PicksWindowWithMostEnergy()
    {
        var samples = new float[30];
        for (var i = 20; i < 30; i++) samples[i] = 0.5f;
        samples[3] = 0.9f;
        var windows = RecognitionWindows.Plan(samples.Length, 10, 10);
        Assert.Equal(windows[2], RecognitionWindows.Loudest(samples, windows));
    }

    [Fact]
    public void Loudest_NoWindows_IsNull() => Assert.Null(RecognitionWindows.Loudest([], []));
}
