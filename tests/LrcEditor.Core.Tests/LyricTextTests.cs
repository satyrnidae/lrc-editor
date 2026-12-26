// Tests for the plain-lyrics text rules and tag lyrics.

namespace LrcEditor.Core.Tests;

public sealed class LyricTextTests
{
    [Fact]
    public void Lines_TrimsAndSkipsBlank() =>
        Assert.Equal(["a b", "c"], LyricText.Lines("  a b \r\n\r\n c\n"));

    [Fact]
    public void Lines_SkipsSectionLabels() =>
        Assert.Equal(["x", "y"], LyricText.Lines("[Chorus]\nx\n[Verse 2]\ny"));

    [Fact]
    public void Lines_SkipsHeaderTags() => Assert.Equal(["x"], LyricText.Lines("[ar:Someone]\nx"));

    [Fact]
    public void Lines_KeepsBracketsInsideText() => Assert.Equal(["[oh] yeah"], LyricText.Lines("[oh] yeah"));

    [Fact]
    public void HasTimestamps_Lrc() => Assert.True(LyricText.HasTimestamps("x\n[00:12.34]line"));

    [Fact]
    public void HasTimestamps_Plain() => Assert.False(LyricText.HasTimestamps("[Chorus]\nline"));

    [Fact]
    public void ToText_JoinsLines() => Assert.Equal($"a{Environment.NewLine}b", LyricText.ToText(["a", "b"]));

    [Fact]
    public void Lines_CarriageReturnOnly() => Assert.Equal(["a", "b"], LyricText.Lines("a\rb"));

    [Fact]
    public void HasTimestamps_CarriageReturnOnly() => Assert.True(LyricText.HasTimestamps("x\r[00:01.00]y"));

    [Fact]
    public void Rows_KeepsBlankAndLabelRows() =>
        Assert.Equal(["a", "", "[Chorus]", "b"], LyricText.Rows(" a \r\n\r\n[Chorus]\nb\r\n"));

    [Fact]
    public void Rows_Empty() => Assert.Empty(LyricText.Rows(""));

    [Fact]
    public void ReadLyrics_MissingFile_Null() => Assert.Null(SongTags.ReadLyrics(@"C:\nope\none.mp3"));
}
