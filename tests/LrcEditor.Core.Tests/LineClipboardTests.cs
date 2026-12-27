// Tests for LineClipboard (the clipboard text of copied lines) and LyricDocument.InsertLines.
namespace LrcEditor.Core.Tests;

public sealed class LineClipboardTests
{
    [Fact]
    public void Format_WritesLrcLinesWithMilliseconds() =>
        Assert.Equal("[01:02.345]one\r\n[01:03.000]two",
            LineClipboard.Format([new LyricLine(62345, "one"), new LyricLine(63000, "two")]));

    [Fact]
    public void Format_Parse_RoundTripsOffsetsAndTexts()
    {
        var parsed = LineClipboard.Parse(LineClipboard.Format(
            [new LyricLine(10000, "a"), new LyricLine(10250, "b"), new LyricLine(12001, "c")]));
        Assert.Equal([new LyricLine(0, "a"), new LyricLine(250, "b"), new LyricLine(2001, "c")], parsed);
    }

    [Fact]
    public void Parse_PlainText_GivesUntimedLinesInOrder() =>
        Assert.Equal([new LyricLine(0, "first"), new LyricLine(0, "second")],
            LineClipboard.Parse("first\r\n\r\n  second  \n"));

    [Fact]
    public void Parse_TimedTextSkipsTagsAndUntimedLines() =>
        Assert.Equal([new LyricLine(0, "a"), new LyricLine(1000, "b")],
            LineClipboard.Parse("[ar:Someone]\n[00:05.00]a\nnote\n[00:06.00]b"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n ")]
    public void Parse_Empty_IsNull(string? text) => Assert.Null(LineClipboard.Parse(text));

    [Fact]
    public void Parse_OffsetsText_IsNull() => Assert.Null(LineClipboard.Parse(LineOffsets.Format([0, 100])));

    [Fact]
    public void InsertLines_FirstGoesToTimeOthersKeepOffsets()
    {
        var doc = new LyricDocument();
        doc.Add(1000, "x");
        doc.Add(9000, "y");
        var rows = doc.InsertLines([new LyricLine(0, "a"), new LyricLine(500, "b")], 4000, 10000);
        Assert.Equal(["x", "a", "b", "y"], doc.Lines.Select(l => l.Text));
        Assert.Equal([4000L, 4500], rows.Select(r => doc.Lines[r].TimeMs));
        Assert.Equal([1, 2], rows);
    }

    [Fact]
    public void InsertLines_ClampsToSongEnd()
    {
        var doc = new LyricDocument();
        doc.InsertLines([new LyricLine(0, "a"), new LyricLine(5000, "b")], 8000, 10000);
        Assert.Equal([8000L, 10000], doc.Lines.Select(l => l.TimeMs));
    }

    [Fact]
    public void InsertLines_EqualTimesKeepGivenOrderAndFireOneChange()
    {
        var doc = new LyricDocument();
        var changes = 0;
        doc.Changed += () => changes++;
        doc.InsertLines([new LyricLine(0, "a"), new LyricLine(0, "b")], 100, 10000);
        Assert.Equal(["a", "b"], doc.Lines.Select(l => l.Text));
        Assert.Equal(1, changes);
    }
}
