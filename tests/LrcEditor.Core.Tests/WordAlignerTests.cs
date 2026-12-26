// Tests for WordAligner: word normalization and line times from matched heard words.

namespace LrcEditor.Core.Tests;

public sealed class WordAlignerTests
{
    private static TimedWord W(string t, long ms) => new(t, ms);

    [Fact]
    public void Words_Normalizes() =>
        Assert.Equal(["dont", "cafe", "stop"], WordAligner.Words("Don't café, STOP!"));

    [Fact]
    public void Words_SplitsCjk() => Assert.Equal(["我", "爱", "你"], WordAligner.Words("我爱你"));

    [Fact]
    public void Align_ExactWords_LineStarts()
    {
        var r = WordAligner.Align(["hello there", "general kenobi"],
            [W("hello", 1000), W("there", 1400), W("general", 3000), W("kenobi", 3500)], 10000);
        Assert.Equal([new LineTiming(1000, true), new LineTiming(3000, true)], r);
    }

    [Fact]
    public void Align_OneLetterTypo_Matches() =>
        Assert.Equal(2000, WordAligner.Align(["running home"], [W("runnin", 2000), W("home", 2500)], 9000)[0].TimeMs);

    [Fact]
    public void Align_ShortWordTypo_DoesNotMatch() =>
        Assert.False(WordAligner.Align(["cat"], [W("cut", 2000)], 9000)[0].Matched);

    [Fact]
    public void Align_ExtraHeardWords_Ignored() =>
        Assert.Equal(5000, WordAligner.Align(["the end"],
            [W("uh", 1000), W("yeah", 2000), W("the", 5000), W("end", 5300)], 9000)[0].TimeMs);

    [Fact]
    public void Align_HeardTokenWithSeveralWords_SharesStart() =>
        Assert.Equal(4000, WordAligner.Align(["x", "rock and roll"], [W("x", 1000), W("rock-and", 4000),
            W("roll", 4500)], 9000)[1].TimeMs);

    [Fact]
    public void Align_RepeatedChorus_InOrder()
    {
        var r = WordAligner.Align(["la la", "verse", "la la"],
            [W("la", 1000), W("la", 1200), W("verse", 2000), W("la", 3000), W("la", 3200)], 9000);
        Assert.Equal([1000L, 2000, 3000], r.Select(t => t.TimeMs));
    }

    [Fact]
    public void Align_UnmatchedMiddle_Interpolates()
    {
        // Lines of 1 word each: 1000, ?, 3000 -> 2000.
        var r = WordAligner.Align(["a1", "zzz", "c3"], [W("a1", 1000), W("c3", 3000)], 9000);
        Assert.Equal(new LineTiming(2000, false), r[1]);
    }

    [Fact]
    public void Align_UnmatchedEdges_UseMatchedRate()
    {
        // Anchors: "bb" at 2000, "cc" at 3000 -> 1000 ms per word. "aa" before -> 1000; "dd" after -> 4000.
        var r = WordAligner.Align(["aa", "bb", "cc", "dd"], [W("bb", 2000), W("cc", 3000)], 9000);
        Assert.Equal([1000L, 2000, 3000, 4000], r.Select(t => t.TimeMs));
    }

    [Fact]
    public void Align_NoAnchors_SpreadsByWords()
    {
        var r = WordAligner.Align(["one two", "three", "four"], [], 8000);
        Assert.Equal([0L, 4000, 6000], r.Select(t => t.TimeMs));
        Assert.All(r, t => Assert.False(t.Matched));
    }

    [Fact]
    public void Align_OneAnchor_UsesSongRate()
    {
        // 4 words over 8000 ms -> 2000 ms per word. "bb" at 5000; "aa" -> 3000, "cc" -> 7000,
        // "dd" -> 9000, clamped to 8000.
        var r = WordAligner.Align(["aa", "bb", "cc", "dd"], [W("bb", 5000)], 8000);
        Assert.Equal([3000L, 5000, 7000, 8000], r.Select(t => t.TimeMs));
    }

    [Fact]
    public void Align_ClampsAndOrders()
    {
        var r = WordAligner.Align(["aa", "bb", "cc"], [W("bb", 100), W("cc", 50)], 9000);
        Assert.True(r[0].TimeMs >= 0 && r[0].TimeMs <= r[1].TimeMs && r[1].TimeMs <= r[2].TimeMs);
    }

    [Fact]
    public void Align_LineWithNoWords_GetsNeighborTime()
    {
        var r = WordAligner.Align(["aa", "...", "bb"], [W("aa", 1000), W("bb", 3000)], 9000);
        Assert.InRange(r[1].TimeMs, 1000, 3000);
        Assert.False(r[1].Matched);
    }

    [Fact]
    public void Align_NoLines_Empty() => Assert.Empty(WordAligner.Align([], [W("a", 1)], 9000));
}
