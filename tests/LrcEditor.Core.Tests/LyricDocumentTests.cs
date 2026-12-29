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

    [Theory]
    [InlineData(0, true, 1000L)]
    [InlineData(999, true, 2000L)] // The playhead can read 1 ms less after a seek to the line.
    [InlineData(1000, true, 2000L)]
    [InlineData(2000, true, null)] // The last line starts after the song end.
    [InlineData(1500, false, 1000L)]
    [InlineData(2001, false, 1000L)]
    [InlineData(1000, false, null)]
    [InlineData(99999, false, null)]
    public void StepTime_GoesToTheNeighborLine(long position, bool forward, long? expected) =>
        Assert.Equal(expected, Make(1000, 2000, 2000, 9000).StepTime(position, forward, 5000));

    [Fact]
    public void StepTime_BackTwiceWhilePlaying_GoesBackTwoLines()
    {
        var doc = Make(1000, 2000, 3000);
        long now = 0;
        // The clock must see each new time.
        // ReSharper disable once AccessToModifiedClosure
        var stepper = new GridStepper(() => now);
        Assert.Equal(3000, Back(3400));
        now = 200;
        Assert.Equal(2000, Back(3200));

        long? Back(long position) => stepper.Step(position, false, start => doc.StepTime(start, false, 5000));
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
    public void NewWordBeforeTheFirst_TakesTheLineStartAndKeepsTheOtherTimes()
    {
        var line = new LyricLine(1000, "world is big", WordTimes.Create("world is big", [0, 300, 600], 900));
        const string TEXT = "Hello world is big";
        var expected = new LyricLine(1000, TEXT, WordTimes.Create(TEXT, [0, null, 300, 600], 900));

        var doc = new LyricDocument();
        doc.Add(line);
        doc.SetText(0, TEXT);
        Assert.NotNull(expected.Words);
        Assert.Equal(expected, doc.Lines[0]);

        var editor = new WordTimingEditor(line, 60000);
        editor.SetText(TEXT, "Hello ".Length);
        Assert.Equal(expected, editor.ToLine());
    }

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
