// Tests for WordClipboard (the clipboard text of copied word times) and LyricDocument.PasteWords.
namespace LrcEditor.Core.Tests;

public sealed class WordClipboardTests
{
    private static readonly long?[] OFFSETS = [0, null, 900];

    [Fact]
    public void Format_Parse_RoundTrips()
    {
        var text = WordClipboard.Format(WordTimes.Create("one two three", OFFSETS)!);
        Assert.Equal("lrc-editor-words:0,-,900", text);
        Assert.Equal(OFFSETS, WordClipboard.Parse($" {text}\r\n")!.Offsets);
        text = WordClipboard.Format(WordTimes.Create("one two three", OFFSETS, 1500)!);
        Assert.Equal("lrc-editor-words:0,-,900;1500", text);
        Assert.Equal(1500, WordClipboard.Parse(text)!.End);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0,-,900")]
    [InlineData("lrc-editor-words:")]
    [InlineData("lrc-editor-words:0,abc")]
    [InlineData("lrc-editor-words:0,-10")]
    [InlineData("lrc-editor-words:0,10;")]
    [InlineData("lrc-editor-words:0,10;-")]
    [InlineData("lrc-editor-words:0,10;20;30")]
    [InlineData("lrc-editor-offsets:0,900")]
    public void Parse_RejectsOtherText(string? text) => Assert.Null(WordClipboard.Parse(text));

    [Fact]
    public void LineClipboard_DoesNotReadWordTimesAsLines() =>
        Assert.Null(LineClipboard.Parse("lrc-editor-words:0,-,900"));

    [Fact]
    public void PasteWords_ChangesOnlyLinesWithTheSameWordCount()
    {
        var doc = new LyricDocument();
        doc.Add(1000, "one two three");
        doc.Add(2000, "one two");
        doc.Add(3000, "  other\twords,  here ");
        var changes = 0;
        doc.Changed += () => changes++;

        Assert.Equal(2, doc.PasteWords([0, 1, 2], new CopiedWords(OFFSETS, 1200)));

        Assert.Equal(1, changes);
        Assert.Equal(OFFSETS, doc.Lines[0].Words!.Offsets);
        Assert.Equal(1200, doc.Lines[0].Words!.End);
        Assert.Null(doc.Lines[1].Words);
        Assert.Equal(OFFSETS, doc.Lines[2].Words!.Offsets);
        Assert.Equal([1000L, 2000, 3000], doc.Lines.Select(l => l.TimeMs));
        Assert.Equal("  other\twords,  here ", doc.Lines[2].Text);
    }

    [Fact]
    public void PasteWords_ReplacesOldTimes()
    {
        var doc = new LyricDocument();
        doc.Add(new LyricLine(0, "a b c", WordTimes.Create("a b c", [0, 10, 20])));
        Assert.Equal(1, doc.PasteWords([0], new CopiedWords(OFFSETS)));
        Assert.Equal(OFFSETS, doc.Lines[0].Words!.Offsets);
    }

    [Theory]
    [InlineData("lrc-editor-words:0,500")]
    [InlineData("lrc-editor-words:5,500,900")]
    [InlineData("lrc-editor-words:0,900,500")]
    [InlineData("lrc-editor-words:0,500,900;900")]
    public void PasteWords_NoFit_ChangesNothing(string text)
    {
        var doc = new LyricDocument();
        doc.Add(0, "a b c");
        doc.Changed += () => Assert.Fail("No change expected.");
        Assert.Equal(0, doc.PasteWords([0], WordClipboard.Parse(text)!));
        Assert.Null(doc.Lines[0].Words);
    }
}
