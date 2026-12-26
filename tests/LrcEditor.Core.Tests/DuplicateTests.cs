// Tests for LyricDocument.Duplicate: copies go to the given time, keep their offsets, and clamp to the song end.

namespace LrcEditor.Core.Tests;

public sealed class DuplicateTests
{
    private static LyricDocument Doc(params (long Ms, string Text)[] lines)
    {
        var doc = new LyricDocument();
        foreach (var (ms, text) in lines) doc.Add(ms, text);
        return doc;
    }

    [Fact]
    public void Duplicate_OneLine_AtPlayhead()
    {
        var doc = Doc((1000, "A"));
        var changed = 0;
        doc.Changed += () => changed++;
        var added = doc.Duplicate([0], 7000, 60000);
        Assert.Equal([1], added);
        Assert.Equal([(1000L, "A"), (7000L, "A")], doc.Lines.Select(l => (l.TimeMs, l.Text)));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void Duplicate_Block_KeepsOffsets()
    {
        var doc = Doc((1000, "A"), (2000, "B"), (4000, "C"));
        var added = doc.Duplicate([0, 1, 2], 20000, 60000);
        Assert.Equal([3, 4, 5], added);
        Assert.Equal([20000L, 21000, 23000], doc.Lines.Skip(3).Select(l => l.TimeMs));
        Assert.Equal(["A", "B", "C"], doc.Lines.Skip(3).Select(l => l.Text));
    }

    [Fact]
    public void Duplicate_ClampsAtSongEnd()
    {
        var doc = Doc((1000, "A"), (5000, "B"));
        doc.Duplicate([0, 1], 58000, 60000);
        Assert.Equal([58000L, 60000], doc.Lines.Skip(2).Select(l => l.TimeMs));
    }
}
