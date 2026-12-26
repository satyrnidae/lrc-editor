// Tests for LrcFormat: tags, multi-timestamp lines, empty text, BOM handling, round trip.
using System.Text;

namespace LrcEditor.Core.Tests;

public class LrcFormatTests
{
    [Fact]
    public void Parse_TagsAndMultiTimestampLines()
    {
        var doc = LrcFormat.Parse("[ar:Artist]\n[00:10.00]a\n[00:20.5][00:30.00]b\r\n");
        Assert.Equal("Artist", doc.Tags["ar"]);
        Assert.Equal(
            [new LyricLine(10000, "a"), new LyricLine(20500, "b"), new LyricLine(30000, "b")],
            doc.Lines);
    }

    [Fact]
    public void Parse_TimestampWithoutText_GivesEmptyLine() =>
        Assert.Equal([new LyricLine(10000, "")], LrcFormat.Parse("[00:10.00]\n").Lines);

    [Fact]
    public void Parse_IgnoresUntaggedText() =>
        Assert.Single(LrcFormat.Parse("hello\n[00:10.00]a\n").Lines);

    [Fact]
    public void Parse_OffsetIsStoredNotApplied()
    {
        var doc = LrcFormat.Parse("[offset:+500]\n[00:01.00]x\n");
        Assert.Equal("+500", doc.Tags["offset"]);
        Assert.Equal(1000, doc.Lines[0].TimeMs);
    }

    [Fact]
    public void ReadFile_HandlesBomAndNonAscii()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "[00:10.00]é\n", new UTF8Encoding(true));
        Assert.Equal("é", LrcFormat.ReadFile(path).Lines[0].Text);
        File.Delete(path);
    }

    [Fact]
    public void Write_ProducesTagsThenLines()
    {
        var doc = new LyricDocument
        {
            Tags =
            {
                ["ar"] = "Artist"
            }
        };
        doc.Add(12400, "x");
        Assert.Equal("[ar:Artist]\n[00:12.40]x\n", LrcFormat.Write(doc));
    }

    [Fact]
    public void Write_MergesLinesWithSameText()
    {
        var doc = new LyricDocument();
        doc.Add(10000, "A");
        doc.Add(20000, "B");
        doc.Add(30000, "A ");
        Assert.Equal("[00:10.00][00:30.00]A\n[00:20.00]B\n", LrcFormat.Write(doc));
    }

    [Fact]
    public void Write_MergedLines_RoundTrip()
    {
        var doc = new LyricDocument();
        doc.Add(10000, "A");
        doc.Add(20000, "B");
        doc.Add(30000, "A");
        doc.Add(40000);
        doc.Add(50000);
        Assert.Equal(doc.Lines, LrcFormat.Parse(LrcFormat.Write(doc)).Lines);
    }

    [Fact]
    public void Write_SongTagsFirstAndOverrideProjectTags()
    {
        var doc = new LyricDocument
        {
            Tags =
            {
                ["ar"] = "Old",
                ["by"] = "Me"
            }
        };
        doc.Add(0, "x");
        var song = new Dictionary<string, string> { ["ti"] = "T", ["ar"] = "New" };
        Assert.Equal("[ti:T]\n[ar:New]\n[by:Me]\n[00:00.00]x\n", LrcFormat.Write(doc, song));
    }

    [Fact]
    public void RoundTrip_KeepsOrderOfEqualTimes()
    {
        var doc = new LyricDocument();
        doc.Add(1000, "first");
        doc.Add(1000, "second");
        Assert.Equal(doc.Lines, LrcFormat.Parse(LrcFormat.Write(doc)).Lines);
    }

    [Fact]
    public void WriteFile_HasNoBom()
    {
        var path = Path.GetTempFileName();
        var doc = new LyricDocument();
        doc.Add(0, "x");
        LrcFormat.WriteFile(path, doc);
        Assert.NotEqual(0xEF, File.ReadAllBytes(path)[0]);
        File.Delete(path);
    }
}
