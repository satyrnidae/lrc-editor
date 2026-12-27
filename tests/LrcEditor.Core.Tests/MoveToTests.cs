// Tests for LyricDocument.MoveTo: the lines move to the given time, keep their offsets, and clamp to the song end.

namespace LrcEditor.Core.Tests;

public sealed class MoveToTests
{
    private static LyricDocument Doc(params (long Ms, string Text)[] lines)
    {
        var doc = new LyricDocument();
        foreach (var (ms, text) in lines) doc.Add(ms, text);
        return doc;
    }

    [Fact]
    public void MoveTo_OneLine_GoesToTime()
    {
        var doc = Doc((1000, "A"), (2000, "B"));
        var moved = doc.MoveTo([0], 3000, 60000);
        Assert.Equal([1], moved);
        Assert.Equal([(2000L, "B"), (3000L, "A")], doc.Lines.Select(l => (l.TimeMs, l.Text)));
    }

    [Fact]
    public void MoveTo_Block_KeepsOffsetsFromFirstLine()
    {
        var doc = Doc((1000, "A"), (2000, "B"), (5000, "C"), (9000, "D"));
        var changed = 0;
        doc.Changed += () => changed++;
        var moved = doc.MoveTo([0, 2], 6000, 60000);
        Assert.Equal([1, 3], moved);
        Assert.Equal([(2000L, "B"), (6000L, "A"), (9000L, "D"), (10000L, "C")],
            doc.Lines.Select(l => (l.TimeMs, l.Text)));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void MoveTo_Earlier_KeepsOffsets()
    {
        var doc = Doc((1000, "A"), (8000, "B"), (9500, "C"));
        doc.MoveTo([1, 2], 500, 60000);
        Assert.Equal([(500L, "B"), (1000L, "A"), (2000L, "C")], doc.Lines.Select(l => (l.TimeMs, l.Text)));
    }

    [Fact]
    public void MoveTo_ClampsAtSongEnd()
    {
        var doc = Doc((1000, "A"), (5000, "B"));
        doc.MoveTo([0, 1], 58000, 60000);
        Assert.Equal([58000L, 60000], doc.Lines.Select(l => l.TimeMs));
    }

    [Fact]
    public void MoveTo_SameTime_ChangesNothing()
    {
        var doc = Doc((1000, "A"), (2000, "B"));
        var changed = 0;
        doc.Changed += () => changed++;
        Assert.Equal([0, 1], doc.MoveTo([0, 1], 1000, 60000));
        Assert.Equal(0, changed);
    }

    [Fact]
    public void MoveTo_MovedLinesAtEqualTime_KeepTheirOrder()
    {
        var doc = Doc((1000, "A"), (1000, "B"), (3000, "C"));
        doc.MoveTo([0, 1], 3000, 60000);
        Assert.Equal(["C", "A", "B"], doc.Lines.Select(l => l.Text));
    }
}
