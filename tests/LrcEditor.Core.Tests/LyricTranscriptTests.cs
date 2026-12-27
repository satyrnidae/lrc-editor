// Tests for LyricTranscript: heard words with times become timed lyric lines.
namespace LrcEditor.Core.Tests;

public sealed class LyricTranscriptTests
{
    private static TimedWord W(string text, long ms) => new(text, ms);

    [Fact]
    public void ToLines_NoWords_GivesNoLines() => Assert.Empty(LyricTranscript.ToLines([]));

    [Fact]
    public void ToLines_JoinsWordsAndTakesFirstWordTime() =>
        Assert.Equal([new LyricLine(1200, "hold me close")],
            LyricTranscript.ToLines([W("hold", 1200), W("me", 1500), W("close", 1900)]));

    [Fact]
    public void ToLines_PauseStartsNewLine() =>
        Assert.Equal([new LyricLine(0, "one two"), new LyricLine(2600, "three")],
            LyricTranscript.ToLines([W("one", 0), W("two", 1000), W("three", 2600)]));

    [Fact]
    public void ToLines_GapUnderPause_StaysOnLine() =>
        Assert.Single(LyricTranscript.ToLines([W("one", 0), W("two", 1499)]));

    [Fact]
    public void ToLines_SentenceEndStartsNewLine_AndKeepsQuestionMark() =>
        Assert.Equal([new LyricLine(0, "Where are you?"), new LyricLine(900, "I am here")],
            LyricTranscript.ToLines([W("Where", 0), W("are", 300), W("you?", 600), W("I", 900), W("am", 1100),
                W("here.", 1300)]));

    [Fact]
    public void ToLines_DropsTrailingCommaAndPeriod() =>
        Assert.Equal([new LyricLine(0, "run, run")], LyricTranscript.ToLines([W("run,", 0), W("run,", 400)]));

    [Fact]
    public void ToLines_LongRun_BreaksAfterTenWords()
    {
        var words = Enumerable.Range(0, 13).Select(i => W("w" + i, i * 300L)).ToList();
        var lines = LyricTranscript.ToLines(words);
        Assert.Equal([0L, 3000L], lines.Select(l => l.TimeMs));
        Assert.Equal(10, lines[0].Text.Split(' ').Length);
    }

    [Fact]
    public void ToLines_CjkWords_JoinWithoutSpaces() =>
        Assert.Equal([new LyricLine(0, "我爱你 baby")],
            LyricTranscript.ToLines([W("我", 0), W("爱", 200), W("你", 400), W("baby", 600)]));

    [Fact]
    public void ToLines_DropsMusicMarksAndBracketNotes() =>
        Assert.Equal([new LyricLine(3000, "hello")],
            LyricTranscript.ToLines([W("♪", 0), W("[Music]", 500), W("(instrumental)", 900), W("hello", 3000)]));

    [Fact]
    public void ToLines_SegmentStartStartsNewLine() =>
        Assert.Equal([new LyricLine(0, "one two"), new LyricLine(600, "three")],
            LyricTranscript.ToLines([W("one", 0), W("two", 300), new TimedWord("three", 600, SegmentStart: true)]));

    [Fact]
    public void ToLines_CapitalWordStartsNewLine() =>
        Assert.Equal([new LyricLine(0, "I need to fix"), new LyricLine(900, "He always minds")],
            LyricTranscript.ToLines([W("I", 0), W("need", 200), W("to", 400), W("fix", 600), W("He", 900),
                W("always", 1100), W("minds", 1300)]));

    [Fact]
    public void ToLines_IWords_DoNotStartNewLine() =>
        Assert.Single(LyricTranscript.ToLines([W("and", 0), W("I", 200), W("I'm", 400), W("I'll", 600),
            W("I’ve", 800), W("I'd", 1000)]));

    [Fact]
    public void ToLines_DropsNoteThatSpansWords() =>
        Assert.Equal([new LyricLine(900, "hello")],
            LyricTranscript.ToLines([W("(upbeat", 0), W("music)", 400), W("hello", 900)]));

    [Fact]
    public void ToLines_DropsTextBeforeUnmatchedCloser() =>
        Assert.Equal([new LyricLine(400, "hello")], LyricTranscript.ToLines([W("music)", 0), W("hello", 400)]));

    [Fact]
    public void ToLines_DropsJoinedBracketAndStarNotes() =>
        Assert.Equal([new LyricLine(400, "hello")],
            LyricTranscript.ToLines([W("[Mumbling]Spanish*", 0), W("hello", 400)]));

    [Fact]
    public void ToLines_DropsStarNote() =>
        Assert.Equal([new LyricLine(400, "yes")], LyricTranscript.ToLines([W("*laughs*", 0), W("yes", 400)]));

    [Fact]
    public void ToLines_UnclosedNote_EndsAtSegmentStart() =>
        Assert.Equal([new LyricLine(500, "hi")],
            LyricTranscript.ToLines([W("(oops", 0), new TimedWord("hi", 500, SegmentStart: true)]));

    [Fact]
    public void ToLines_UnclosedNote_EndsAtPause() =>
        Assert.Equal([new LyricLine(2000, "hi")], LyricTranscript.ToLines([W("(oops", 0), W("hi", 2000)]));

    [Fact]
    public void ToLines_DropsLineWithLowMeanConfidence() =>
        Assert.Equal([new LyricLine(3000, "real words")],
            LyricTranscript.ToLines([new TimedWord("military", 0, 0.3), new TimedWord("power", 300, 0.5),
                new TimedWord("real", 3000, 0.9), new TimedWord("words", 3300, 0.4)]));

    [Fact]
    public void ToLines_SameLineTooSoon_IsWindowEcho_AndDropped()
    {
        string[] text = ["and", "that", "wolf", "put", "up", "a", "fight"];
        var first = text.Select((t, i) => W(t, 118940 + i * 150L));
        var echo = text.Select((t, i) => new TimedWord(t, 120220 + i * 150L, SegmentStart: i == 0));
        Assert.Equal([new LyricLine(118940, "and that wolf put up a fight")],
            LyricTranscript.ToLines([.. first, .. echo]));
    }

    [Fact]
    public void ToLines_SameLineAfterSingingTime_IsKept() =>
        Assert.Equal(2, LyricTranscript.ToLines([W("hey", 0), W("you", 300), new TimedWord("Hey", 600, SegmentStart: true),
            W("you", 900)]).Count);

    [Fact]
    public void ToLines_DroppedWordDoesNotJoinLinesAcrossPause() =>
        Assert.Equal(2, LyricTranscript.ToLines([W("one", 0), W("♪", 1000), W("two", 2000)]).Count);
}
