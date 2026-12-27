// Tests for LyricDocument.ClearTimes: selected lines go to 0 and keep their order among themselves.
namespace LrcEditor.Core.Tests;

public sealed class ClearTimesTests
{
    private static LyricDocument Doc(params long[] times)
    {
        var doc = new LyricDocument();
        for (var i = 0; i < times.Length; i++) doc.Add(times[i], "l" + i);
        return doc;
    }

    [Fact]
    public void ClearTimes_All_KeepsOrder()
    {
        var doc = Doc(1000, 2000, 3000);
        var rows = doc.ClearTimes([0, 1, 2]);
        Assert.Equal(["l0", "l1", "l2"], doc.Lines.Select(l => l.Text));
        Assert.All(doc.Lines, l => Assert.Equal(0, l.TimeMs));
        Assert.Equal([0, 1, 2], rows);
    }

    [Fact]
    public void ClearTimes_FromTop_KeepsWholeTableOrder()
    {
        var doc = Doc(1000, 2000, 3000);
        doc.ClearTimes([0, 1]);
        Assert.Equal(["l0", "l1", "l2"], doc.Lines.Select(l => l.Text));
        Assert.Equal([0L, 0, 3000], doc.Lines.Select(l => l.TimeMs));
    }

    [Fact]
    public void ClearTimes_MiddleLines_GoFirstInTheirOrderAfterExistingZeroLines()
    {
        var doc = Doc(0, 1000, 2000, 3000, 4000);
        var rows = doc.ClearTimes([2, 3]);
        Assert.Equal(["l0", "l2", "l3", "l1", "l4"], doc.Lines.Select(l => l.Text));
        Assert.Equal([1, 2], rows);
    }

    [Fact]
    public void ClearTimes_FiresOneChange()
    {
        var doc = Doc(1000, 2000);
        var changes = 0;
        doc.Changed += () => changes++;
        doc.ClearTimes([0, 1]);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void ClearTimes_AlreadyZero_ChangesNothing()
    {
        var doc = Doc(0, 0, 1000);
        var changes = 0;
        doc.Changed += () => changes++;
        var rows = doc.ClearTimes([0, 1]);
        Assert.Equal(0, changes);
        Assert.Equal([0, 1], rows);
    }

    [Fact]
    public void ClearTimes_Empty_ReturnsEmpty() => Assert.Empty(Doc(1000).ClearTimes([]));
}
