// Tests for Quantizer: snap with clamps, and moving selected document lines onto the grid.

namespace LrcEditor.Core.Tests;

public sealed class QuantizerTests
{
    private static readonly BeatGrid G = new(120, 0);

    private static LyricDocument Doc(params (long Ms, string Text)[] lines)
    {
        var doc = new LyricDocument();
        foreach (var (ms, text) in lines) doc.Add(ms, text);
        return doc;
    }

    private static (long, string)[] Snapshot(LyricDocument doc) => [.. doc.Lines.Select(l => (l.TimeMs, l.Text))];

    [Fact]
    public void Apply_SnapsOnlyGivenRows()
    {
        var doc = Doc((480, "a"), (1010, "b"), (1600, "c"));
        Quantizer.Apply(doc, [0, 2], G, 1, 10000);
        Assert.Equal([(500L, "a"), (1010L, "b"), (1500L, "c")], Snapshot(doc));
    }

    [Fact]
    public void Apply_KeepsOrderOnCollision()
    {
        var doc = Doc((480, "a"), (520, "b"));
        Quantizer.Apply(doc, [1, 0], G, 1, 10000);
        Assert.Equal([(500L, "a"), (500L, "b")], Snapshot(doc));
    }

    [Fact]
    public void Apply_KeepsOrderOnCollision_WhenLaterLineIsAlreadyOnGrid()
    {
        // "b" is already on 1000. "a" snaps to 1000 and must stay before "b".
        var doc = Doc((990, "a"), (1000, "b"));
        Quantizer.Apply(doc, [0, 1], G, 1, 10000);
        Assert.Equal([(1000L, "a"), (1000L, "b")], Snapshot(doc));
    }

    [Fact]
    public void Apply_ReturnsNewIndices()
    {
        var doc = Doc((480, "a"), (1010, "b"), (1600, "c"));
        Assert.Equal([0, 2], Quantizer.Apply(doc, [2, 0], G, 1, 10000));
    }

    [Fact]
    public void Apply_LineMovesPastAnother_ReturnsItsNewIndex()
    {
        // "b" at 740 snaps to 500 and moves before "a" at 600.
        var doc = Doc((600, "a"), (740, "b"));
        Assert.Equal([0], Quantizer.Apply(doc, [1], G, 1, 10000));
        Assert.Equal([(500L, "b"), (600L, "a")], Snapshot(doc));
    }

    [Fact]
    public void Apply_IgnoresOutOfRangeRows()
    {
        var doc = Doc((480, "a"));
        Assert.Empty(Quantizer.Apply(doc, [-1, 9], G, 1, 10000));
        Assert.Equal([(480L, "a")], Snapshot(doc));
    }

    // 120 BPM offset 0, sixteenth = 125 ms, duration 1900.
    [Fact] public void StepTarget_Forward() => Assert.Equal(1125L, Quantizer.StepTarget(1000, G, 0.25, true, 1900));

    [Fact] public void StepTarget_Back() => Assert.Equal(875L, Quantizer.StepTarget(1000, G, 0.25, false, 1900));

    // A 1/32 note is half of a 1/16 note: 62.5 ms at this grid. The ms value rounds.
    [Fact]
    public void StepTarget_ThirtySecond_StepsHalfASixteenth() =>
        Assert.InRange(Quantizer.StepTarget(1000, G, 0.125, true, 1900)!.Value, 1062L, 1063L);

    [Fact] public void StepTarget_PastEnd_IsNull() => Assert.Null(Quantizer.StepTarget(1875, G, 0.25, true, 1900));

    [Fact] public void StepTarget_BeforeStart_IsNull() => Assert.Null(Quantizer.StepTarget(0, G, 0.25, false, 1900));

    [Fact]
    public void StepTarget_BeforeStartWithOffset_IsNull() =>
        Assert.Null(Quantizer.StepTarget(50, new BeatGrid(120, 100), 1, false, 1900));

    [Fact] public void Snap_ClampsToDuration() => Assert.Equal(1900, Quantizer.Snap(1890, G, 1, 1900));

    [Fact] public void Snap_ClampsToZero() => Assert.Equal(0, Quantizer.Snap(5, new BeatGrid(120, 400), 1, 1900));
}
