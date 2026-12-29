// Tests for LyricDocument.InsertBefore and InsertAfter: the empty line sits directly next to the given line, 10 ms
// away unless a neighbor line or the song end is closer.

namespace LrcEditor.Core.Tests;

public sealed class InsertLineTests
{
    private const long DURATION = 60000;

    private static LyricDocument Doc(params (long Ms, string Text)[] lines)
    {
        var doc = new LyricDocument();
        foreach (var (ms, text) in lines) doc.Add(ms, text);
        return doc;
    }

    private static (long, string)[] Lines(LyricDocument doc) => [.. doc.Lines.Select(l => (l.TimeMs, l.Text))];

    [Fact]
    public void InsertBefore_Is10MsEarlier()
    {
        var doc = Doc((1000, "A"), (2000, "B"));
        var changed = 0;
        doc.Changed += () => changed++;

        Assert.Equal(1, doc.InsertBefore(1));

        Assert.Equal([(1000L, "A"), (1990L, ""), (2000L, "B")], Lines(doc));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void InsertAfter_Is10MsLater()
    {
        var doc = Doc((1000, "A"), (2000, "B"));
        var changed = 0;
        doc.Changed += () => changed++;

        Assert.Equal(1, doc.InsertAfter(0, DURATION));

        Assert.Equal([(1000L, "A"), (1010L, ""), (2000L, "B")], Lines(doc));
        Assert.Equal(1, changed);
    }

    [Theory]
    [InlineData(80684)]
    [InlineData(80685)]
    [InlineData(80689)]
    [InlineData(80690)]
    public void InsertedLines_HaveTheirOwnExportTime(long ms)
    {
        var doc = Doc((ms, "A"));
        doc.InsertBefore(0);
        doc.InsertAfter(1, 100000);

        Assert.Equal(3, doc.Lines.Select(l => TimeFormat.Format(l.TimeMs)).Distinct().Count());
    }

    [Fact]
    public void FirstAndLastLine_HaveNoNeighbor()
    {
        var doc = Doc((1000, "A"));

        Assert.Equal(0, doc.InsertBefore(0));
        Assert.Equal(2, doc.InsertAfter(1, DURATION));

        Assert.Equal([(990L, ""), (1000L, "A"), (1010L, "")], Lines(doc));
    }

    [Fact]
    public void LinesAtZero_NewLineStaysNextToTheGivenLine()
    {
        var doc = Doc((0, "A"), (0, "B"), (0, "C"));

        Assert.Equal(1, doc.InsertBefore(1));
        Assert.Equal(3, doc.InsertAfter(2, DURATION));

        Assert.Equal([(0L, "A"), (0L, ""), (0L, "B"), (0L, ""), (0L, "C")], Lines(doc));
    }

    [Fact]
    public void InsertAfter_ClampsAtSongEnd()
    {
        var doc = Doc((DURATION, "A"));

        Assert.Equal(1, doc.InsertAfter(0, DURATION));

        Assert.Equal([(DURATION, "A"), (DURATION, "")], Lines(doc));
    }

    [Fact]
    public void InsertAfter_LineBehindSongEnd_KeepsOrder()
    {
        var doc = Doc((DURATION + 500, "A"));

        Assert.Equal(1, doc.InsertAfter(0, DURATION));

        Assert.Equal([(DURATION + 500, "A"), (DURATION + 500, "")], Lines(doc));
    }
}
