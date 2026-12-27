// Tests for LyricDocument: sorted insert, stable order, re-sort, current line lookup.

namespace LrcEditor.Core.Tests;

public class LyricDocumentTests
{
    private static LyricDocument Make(params long[] times)
    {
        var doc = new LyricDocument();
        foreach (var t in times) doc.Add(t, $"t{t}");
        return doc;
    }

    [Fact]
    public void Add_KeepsTimeOrder()
    {
        var doc = Make(20, 10, 30);
        Assert.Equal([10, 20, 30], doc.Lines.Select(l => l.TimeMs));
    }

    [Fact]
    public void ResetTimes_SetsEveryTimeToZeroAndKeepsOrder()
    {
        var doc = Make(20, 10, 30);
        doc.ResetTimes();
        Assert.Equal([0, 0, 0], doc.Lines.Select(l => l.TimeMs));
        Assert.Equal(["t10", "t20", "t30"], doc.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ResetTimes_FiresChangedOnce()
    {
        var doc = Make(20, 10);
        var count = 0;
        doc.Changed += () => count++;
        doc.ResetTimes();
        Assert.Equal(1, count);
    }

    [Fact]
    public void Add_SameTime_GoesAfterExisting()
    {
        var doc = new LyricDocument();
        doc.Add(10, "first");
        var index = doc.Add(10, "second");
        Assert.Equal(1, index);
        Assert.Equal(["first", "second"], doc.Lines.Select(l => l.Text));
    }

    [Fact]
    public void SetTime_ReSortsAndReturnsNewIndex()
    {
        var doc = Make(10, 20, 30);
        Assert.Equal(2, doc.SetTime(0, 50));
        Assert.Equal([20, 30, 50], doc.Lines.Select(l => l.TimeMs));
        Assert.Equal("t10", doc.Lines[2].Text);
    }

    [Theory]
    [InlineData(5, -1)]
    [InlineData(10, 0)]
    [InlineData(25, 1)]
    [InlineData(99, 2)]
    public void CurrentIndex_FindsLastStartedLine(long position, int expected) =>
        Assert.Equal(expected, Make(10, 20, 30).CurrentIndex(position));

    [Fact]
    public void IndicesAfter_ReturnsLinesPastDuration() =>
        Assert.Equal([2], Make(10, 20, 30).IndicesAfter(25));

    [Fact]
    public void Changed_FiresOncePerMutation()
    {
        var doc = Make(10, 20);
        var count = 0;
        doc.Changed += () => count++;
        doc.Add(5);
        doc.RemoveAt(0);
        doc.SetTime(0, 40);
        doc.SetText(0, "x");
        doc.Clear();
        Assert.Equal(5, count);
    }
}
