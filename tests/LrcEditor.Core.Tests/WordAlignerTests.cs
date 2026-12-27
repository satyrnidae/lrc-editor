// Tests for WordAligner: word normalization and line times from matched heard words.

namespace LrcEditor.Core.Tests;

public sealed class WordAlignerTests
{
    private static TimedWord W(string t, long ms) => new(t, ms);

    /// <summary>The words of <paramref name="text"/>, heard 400 ms apart from <paramref name="startMs"/>.</summary>
    private static IEnumerable<TimedWord> Heard(string text, long startMs) =>
        text.Split(' ').Select((w, i) => new TimedWord(w, startMs + 400L * i));

    private const string VERSE_A = "walking down the empty street";
    private const string CHORUS = "sing it loud sing it proud";
    private const string VERSE_B = "back at home before tonight";
    private const string VERSE_C = "rain against my window glass";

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
        Assert.Equal([new LineTiming(0, 1000, true), new LineTiming(1, 3000, true)], r);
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
        Assert.Equal(new LineTiming(1, 2000, false), r[1]);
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
    public void Align_ChorusHeardTwice_AddsCopy()
    {
        var r = WordAligner.Align([VERSE_A, CHORUS, VERSE_B],
            [.. Heard(VERSE_A, 1000), .. Heard(CHORUS, 5000), .. Heard(VERSE_B, 9000), .. Heard(CHORUS, 13000)], 20000);
        Assert.Equal([0, 1, 2, 1], r.Select(t => t.Line));
        Assert.Equal([1000L, 5000, 9000, 13000], r.Select(t => t.TimeMs));
        Assert.All(r, t => Assert.True(t.Matched));
    }

    [Fact]
    public void Align_ChorusBetweenVerses_JumpsBackAndForward()
    {
        var r = WordAligner.Align([VERSE_A, CHORUS, VERSE_B, VERSE_C],
            [.. Heard(VERSE_A, 1000), .. Heard(CHORUS, 5000), .. Heard(VERSE_B, 9000), .. Heard(CHORUS, 13000),
                .. Heard(VERSE_C, 17000), .. Heard(CHORUS, 21000)], 30000);
        Assert.Equal([0, 1, 2, 1, 3, 1], r.Select(t => t.Line));
        Assert.Equal([1000L, 5000, 9000, 13000, 17000, 21000], r.Select(t => t.TimeMs));
    }

    [Fact]
    public void Align_LineHeardTwiceInARow_TwoInstances()
    {
        var r = WordAligner.Align(["hold me closer tiny dancer", "count the headlights"],
            [.. Heard("hold me closer tiny dancer", 1000), .. Heard("hold me closer tiny dancer", 4000),
                .. Heard("count the headlights", 8000)], 12000);
        Assert.Equal([0, 0, 1], r.Select(t => t.Line));
        Assert.Equal([1000L, 4000, 8000], r.Select(t => t.TimeMs));
    }

    [Fact]
    public void Align_StrayWord_NoCopy()
    {
        var r = WordAligner.Align([VERSE_A, CHORUS],
            [.. Heard(VERSE_A, 1000), .. Heard(CHORUS, 5000), W("sing", 9000)], 12000);
        Assert.Equal([0, 1], r.Select(t => t.Line));
    }

    [Fact]
    public void Align_UnheardLine_AppearsOnceUnmatched()
    {
        var r = WordAligner.Align(["one two three four", "never sung at all here", "five six seven eight"],
            [.. Heard("one two three four", 1000), .. Heard("five six seven eight", 5000)], 9000);
        Assert.Equal([0, 1, 2], r.Select(t => t.Line));
        Assert.False(r[1].Matched);
    }

    [Fact]
    public void Align_PunctuationOnlyLine_AppearsOnce()
    {
        var r = WordAligner.Align(["hello world", "...", "good night moon"],
            [.. Heard("hello world", 1000), .. Heard("good night moon", 3000)], 9000);
        Assert.Equal([0, 1, 2], r.Select(t => t.Line));
    }

    [Fact]
    public void Align_NoHeardWords_EachLineOnce()
    {
        var r = WordAligner.Align(["a b", "c d e"], [], 9000);
        Assert.Equal([0, 1], r.Select(t => t.Line));
        Assert.All(r, t => Assert.False(t.Matched));
    }

    [Fact]
    public void Align_JumpThenGap_KeepsLineTimeInsideLine()
    {
        // A jump raises a line start after the cells below it were computed. The back-trace must still follow the
        // table, so line 1 keeps its first heard word.
        var r = WordAligner.Align(["f", "a d f f f"], [.. Heard("a d f f f d f f", 1000)], 9000);
        Assert.Contains(r, t => t is { Line: 1, TimeMs: 1000, Matched: true });
        Assert.True(r.First(t => t.Line == 0).TimeMs <= 1000);
    }

    [Fact]
    public void Align_RepeatMissingFirstWord_AddsCopy()
    {
        var r = WordAligner.Align(["walking down the empty street", "sing it loud tonight", "back at home before dawn"],
            [.. Heard("walking down the empty street", 1000), .. Heard("sing it loud tonight", 4000),
                .. Heard("back at home before dawn", 7000), .. Heard("it loud tonight", 10000)], 15000);
        Assert.Equal([0, 1, 2, 1], r.Select(t => t.Line));
        Assert.Equal(10000, r[3].TimeMs);
    }

    [Fact]
    public void Align_LineSungOutOfOrder_AppearsOnce()
    {
        var r = WordAligner.Align(["walking down the empty street", "hey now", "sing it loud sing it proud"],
            [.. Heard("walking down the empty street", 1000), .. Heard("sing it loud sing it proud", 3000),
                .. Heard("hey now", 5400)], 9000);
        var heyNow = Assert.Single(r, t => t.Line == 1);
        Assert.True(heyNow.Matched);
        Assert.Equal(5400, heyNow.TimeMs);
    }

    [Fact]
    public void Align_RepeatWithMisheardMiddleLine_KeepsCopy()
    {
        // The repeat of the first three lines hears the second line as noise. The noise sits between two matched
        // lines of the same run, so the second line still gets its copy there.
        string[] lines = [VERSE_A, "hold me closer tiny dancer", "count the headlights on the highway", VERSE_B];
        var r = WordAligner.Align(lines,
            [.. Heard(VERSE_A, 1000), .. Heard(lines[1], 3000), .. Heard(lines[2], 5000), .. Heard(VERSE_B, 8000),
                .. Heard(VERSE_A, 11000), .. Heard("xx yy zz qq ww", 13000), .. Heard(lines[2], 15000)], 20000);
        var copies = r.Where(t => t.Line == 1).ToList();
        Assert.Equal(2, copies.Count);
        Assert.InRange(copies[1].TimeMs, 11001, 14999);
        Assert.False(copies[1].Matched);
    }

    [Fact]
    public void Align_WordsStackedAtOneTime_GiveNoTimes()
    {
        // Whisper sometimes gives a run of words one time, for example at a window end or when it repeats the prompt.
        // Here the second verse and an invented copy of the chorus are stacked at 5000 ms. The second verse is sung
        // later at its real times.
        string[] lines = [VERSE_A, CHORUS, VERSE_B, VERSE_C, VERSE_A, CHORUS];
        var stacked = $"{VERSE_B} {VERSE_C} {CHORUS}".Split(' ').Select(w => W(w, 5000));
        var r = WordAligner.Align(lines,
            [.. Heard(VERSE_A, 1000), .. Heard(CHORUS, 3000), .. stacked, .. Heard(VERSE_B, 8000),
                .. Heard(VERSE_C, 11000), .. Heard(VERSE_A, 14000), .. Heard(CHORUS, 16000)], 20000);
        Assert.Single(r, t => t.Line == 2);
        Assert.Equal(8000, r.Single(t => t.Line == 2).TimeMs);
        Assert.Equal(2, r.Count(t => t.Line == 1 || t.Line == 5));
        Assert.Equal(r.Count, r.Select(t => t.TimeMs).Distinct().Count());
    }

    [Fact]
    public void Align_EchoOfLaterLinesWithCollapsedTimes_AddsNoCopies()
    {
        // Whisper repeats the end of its prompt where it cannot read the singing. The repeat has no audio, so its
        // words come in tight groups: VERSE_C and VERSE_B at 4000 to 4200 ms, before their real times.
        string[] lines = [VERSE_A, CHORUS, VERSE_C, VERSE_B];
        TimedWord[] echo =
        [
            W("rain", 4000), W("against", 4000), W("my", 4000), W("window", 4020), W("glass", 4040),
            W("back", 4100), W("at", 4100), W("home", 4120), W("before", 4140), W("tonight", 4160),
        ];
        var r = WordAligner.Align(lines,
            [.. Heard(VERSE_A, 1000), .. echo, .. Heard(CHORUS, 6000), .. Heard(VERSE_C, 9000),
                .. Heard(VERSE_B, 12000)], 20000);
        Assert.Equal([0, 1, 2, 3], r.Select(t => t.Line));
        Assert.Equal(9000, r[2].TimeMs);
        Assert.Equal(12000, r[3].TimeMs);
    }

    [Fact]
    public void Align_RepeatWithFastWords_KeepsCopy()
    {
        // A fast repeat with normal word gaps is real singing, so it keeps its copy.
        string[] lines = [VERSE_A, CHORUS, VERSE_B];
        var fast = CHORUS.Split(' ').Select((w, i) => W(w, 9000 + 150L * i));
        var r = WordAligner.Align(lines,
            [.. Heard(VERSE_A, 1000), .. Heard(CHORUS, 3000), .. Heard(VERSE_B, 6000), .. fast], 20000);
        Assert.Equal(2, r.Count(t => t.Line == 1));
    }

    [Fact]
    public void Align_NoLines_Empty() => Assert.Empty(WordAligner.Align([], [W("a", 1)], 9000));
}
