// Tests for TranscriptMerge: per time slot, the transcript with more lyric words wins.
namespace LrcEditor.Core.Tests;

public sealed class TranscriptMergeTests
{
    private static readonly string[] LINES = ["running down", "like a river"];

    [Fact]
    public void Merge_PicksSourceWithMoreLyricWordsPerSlot()
    {
        IReadOnlyList<TimedWord> a = [new("running", 1000), new("down", 1500), new("noise", 6000)];
        IReadOnlyList<TimedWord> b = [new("blah", 1200), new("like", 6000), new("a", 6200), new("river", 6500)];
        Assert.Equal(
            [new("running", 1000), new("down", 1500), new("like", 6000), new("a", 6200), new TimedWord("river", 6500)],
            TranscriptMerge.Merge(LINES, [a, b], 5000));
    }

    [Fact]
    public void Merge_Tie_KeepsFirstSource()
    {
        IReadOnlyList<TimedWord> a = [new("down", 1000)];
        IReadOnlyList<TimedWord> b = [new("river", 1200)];
        Assert.Equal([new TimedWord("down", 1000)], TranscriptMerge.Merge(LINES, [a, b], 5000));
    }

    [Fact]
    public void Merge_OneSource_ReturnsIt()
    {
        IReadOnlyList<TimedWord> a = [new("noise", 1000), new("down", 9000)];
        Assert.Equal(a, TranscriptMerge.Merge(LINES, [a], 5000));
    }

    [Fact]
    public void Merge_NoWords_ReturnsEmpty() => Assert.Empty(TranscriptMerge.Merge(LINES, [[], []], 5000));

    [Fact]
    public void Merge_SameWordOnBothSidesOfSlotEdge_KeepsOne()
    {
        string[] lines = ["star light star bright"];
        // The first source wins slot 0 and the second source wins slot 1. Both hear "star" near the 5 s edge.
        TimedWord[] first = [new("light", 1000), new("star", 4980)];
        TimedWord[] second = [new("star", 5020), new("bright", 6000), new("light", 7000)];
        var merged = TranscriptMerge.Merge(lines, [first, second], 5000);
        Assert.Equal(["light", "star", "bright", "light"], merged.Select(w => w.Text));
    }

    [Fact]
    public void Merge_RepeatedWordInOneSource_KeepsBoth()
    {
        string[] lines = ["go go"];
        TimedWord[] first = [new("go", 4800), new("go", 5100)];
        TimedWord[] second = [];
        var merged = TranscriptMerge.Merge(lines, [first, second], 5000);
        Assert.Equal(2, merged.Count);
    }
}
