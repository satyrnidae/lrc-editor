// Tests for LineOffsets (the clipboard text of copied offsets) and LyricDocument.ApplyOffsets.
namespace LrcEditor.Core.Tests;

public sealed class LineOffsetsTests
{
    [Fact]
    public void FromTimes_IsRelativeToFirstLine() =>
        Assert.Equal([0L, 1200, 2500], LineOffsets.FromTimes([10000, 11200, 12500]));

    [Fact]
    public void Format_TryParse_RoundTrips()
    {
        long[] offsets = [0, 1200, 2500];
        Assert.True(LineOffsets.TryParse(LineOffsets.Format(offsets), out var parsed));
        Assert.Equal(offsets, parsed);
    }

    [Fact]
    public void Format_StartsWithMarker() =>
        Assert.StartsWith(LineOffsets.MARKER, LineOffsets.Format([0, 500]));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0,1200")]
    [InlineData("lrc-editor-offsets:")]
    [InlineData("lrc-editor-offsets:0,abc")]
    [InlineData("lrc-editor-offsets:5,10")]
    [InlineData("lrc-editor-offsets:0,-10")]
    [InlineData("lrc-editor-offsets:0,10,5")]
    public void TryParse_RejectsOtherText(string? text) => Assert.False(LineOffsets.TryParse(text, out _));

    [Fact]
    public void TryParse_AcceptsSurroundingWhiteSpace()
    {
        Assert.True(LineOffsets.TryParse("  lrc-editor-offsets:0,10\r\n", out var parsed));
        Assert.Equal([0L, 10], parsed);
    }

    private static LyricDocument Doc(params long[] times)
    {
        var doc = new LyricDocument();
        for (var i = 0; i < times.Length; i++) doc.Add(times[i], "l" + i);
        return doc;
    }

    [Fact]
    public void ApplyOffsets_KeepsFirstTimeAndSpacesTheOthers()
    {
        var doc = Doc(1000, 2000, 3000, 9000);
        var rows = doc.ApplyOffsets([0, 1, 2], [0, 300, 700], 10000);
        Assert.Equal([1000L, 1300, 1700, 9000], doc.Lines.Select(l => l.TimeMs));
        Assert.Equal([0, 1, 2], rows);
    }

    [Fact]
    public void ApplyOffsets_KeepsTexts()
    {
        var doc = Doc(1000, 2000);
        doc.ApplyOffsets([0, 1], [0, 50], 10000);
        Assert.Equal(["l0", "l1"], doc.Lines.Select(l => l.Text));
    }

    [Fact]
    public void ApplyOffsets_ClampsToSongEnd()
    {
        var doc = Doc(9000, 9500);
        doc.ApplyOffsets([0, 1], [0, 5000], 10000);
        Assert.Equal(10000, doc.Lines[1].TimeMs);
    }

    [Fact]
    public void ApplyOffsets_PastLaterLines_ReturnsNewRowsAndFiresOneChange()
    {
        var doc = Doc(1000, 2000, 3000);
        var changes = 0;
        doc.Changed += () => changes++;
        var rows = doc.ApplyOffsets([0, 1], [0, 5000], 10000);
        Assert.Equal([1000L, 3000, 6000], doc.Lines.Select(l => l.TimeMs));
        Assert.Equal([0, 2], rows);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void ApplyOffsets_CountMismatch_Throws() =>
        Assert.Throws<ArgumentException>(() => Doc(1000, 2000).ApplyOffsets([0, 1], [0], 10000));
}
