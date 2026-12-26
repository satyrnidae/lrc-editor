// Tests for LyricDocument.ApplyTimes: guessed times are set by line reference and keep the line order.

namespace LrcEditor.Core.Tests;

public sealed class ApplyTimesTests
{
    [Fact]
    public void ApplyTimes_EqualNewTimes_KeepOrder()
    {
        var doc = new LyricDocument();
        doc.Add(1000, "A");
        doc.Add(2000, "B");
        var snapshot = doc.Lines.ToArray();
        doc.ApplyTimes(snapshot, [2000, 2000]);
        Assert.Equal(["A", "B"], doc.Lines.Select(l => l.Text));
        Assert.All(doc.Lines, l => Assert.Equal(2000, l.TimeMs));
    }

    [Fact]
    public void ApplyTimes_DuplicateTextAtZero_ByReference()
    {
        var doc = new LyricDocument();
        doc.Add(0, "la");
        doc.Add(0, "x");
        doc.Add(0, "la");
        doc.ApplyTimes(doc.Lines.ToArray(), [100, 200, 300]);
        Assert.Equal([100L, 200, 300], doc.Lines.Select(l => l.TimeMs));
        Assert.Equal(["la", "x", "la"], doc.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ApplyTimes_CountMismatch_Throws() =>
        Assert.Throws<ArgumentException>(() => new LyricDocument().ApplyTimes([], [1]));
}
