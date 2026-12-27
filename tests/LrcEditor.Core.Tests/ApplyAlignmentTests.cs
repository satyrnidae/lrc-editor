// Tests for LyricDocument.ApplyAlignment: guessed times are set by line reference, copies are added for repeated
// lines, and bad input changes nothing.

namespace LrcEditor.Core.Tests;

public sealed class ApplyAlignmentTests
{
    private static LyricDocument Doc(params string[] texts)
    {
        var doc = new LyricDocument();
        foreach (var t in texts) doc.Add(0, t);
        return doc;
    }

    [Fact]
    public void ApplyAlignment_SetsTimesAndAddsCopies()
    {
        var doc = Doc("A", "B", "C");
        var changed = 0;
        doc.Changed += () => changed++;
        var added = doc.ApplyAlignment([.. doc.Lines],
            [new LineTiming(0, 1000, true), new LineTiming(1, 5000, true), new LineTiming(2, 9000, true),
                new LineTiming(1, 13000, true)]);
        Assert.Equal(1, added);
        Assert.Equal(["A", "B", "C", "B"], doc.Lines.Select(l => l.Text));
        Assert.Equal([1000L, 5000, 9000, 13000], doc.Lines.Select(l => l.TimeMs));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void ApplyAlignment_EqualNewTimes_KeepOrder()
    {
        var doc = new LyricDocument();
        doc.Add(1000, "A");
        doc.Add(2000, "B");
        doc.ApplyAlignment([.. doc.Lines], [new LineTiming(0, 2000, true), new LineTiming(1, 2000, true)]);
        Assert.Equal(["A", "B"], doc.Lines.Select(l => l.Text));
        Assert.All(doc.Lines, l => Assert.Equal(2000, l.TimeMs));
    }

    [Fact]
    public void ApplyAlignment_DuplicateTextAtZero_ByReference()
    {
        var doc = Doc("la", "x", "la");
        doc.ApplyAlignment([.. doc.Lines],
            [new LineTiming(0, 100, true), new LineTiming(1, 200, true), new LineTiming(2, 300, true)]);
        Assert.Equal([100L, 200, 300], doc.Lines.Select(l => l.TimeMs));
        Assert.Equal(["la", "x", "la"], doc.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ApplyAlignment_LineIndexOutOfRange_Throws()
    {
        var doc = Doc("A", "B", "C");
        var before = doc.Lines.ToArray();
        Assert.Throws<ArgumentException>(() => doc.ApplyAlignment(before,
            [new LineTiming(0, 1, true), new LineTiming(1, 2, true), new LineTiming(2, 3, true),
                new LineTiming(3, 4, true)]));
        Assert.Equal(before, doc.Lines);
    }

    [Fact]
    public void ApplyAlignment_MissingLine_Throws()
    {
        var doc = Doc("A", "B", "C");
        var before = doc.Lines.ToArray();
        Assert.Throws<ArgumentException>(() => doc.ApplyAlignment(before,
            [new LineTiming(0, 1, true), new LineTiming(1, 2, true)]));
        Assert.Equal(before, doc.Lines);
    }

    [Fact]
    public void ApplyAlignment_LineNotInDocument_Throws()
    {
        var doc = Doc("A");
        Assert.Throws<ArgumentException>(() =>
            doc.ApplyAlignment([new LyricLine(0, "A")], [new LineTiming(0, 1, true)]));
        Assert.Equal(0, doc.Lines[0].TimeMs);
    }
}
