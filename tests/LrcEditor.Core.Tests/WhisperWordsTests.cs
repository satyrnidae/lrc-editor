// Tests for WhisperWords: Whisper tokens become timed words.

namespace LrcEditor.Core.Tests;

public sealed class WhisperWordsTests
{
    [Fact]
    public void Join_SplitsOnLeadingSpace() =>
        Assert.Equal([new TimedWord("hello", 1000), new TimedWord("world", 1500)],
            WhisperWords.Join([("[_BEG_]", 0), (" hel", 100), ("lo", 120), (" world", 150), ("[_TT_50]", 150)]));

    [Fact]
    public void Join_FirstTokenWithoutSpace_StartsWord() =>
        Assert.Equal("ab", WhisperWords.Join([("a", 10), ("b", 20)]).Single().Text);

    [Fact]
    public void Join_CjkTokens_EachStartAWord() =>
        Assert.Equal([new TimedWord("我", 100), new TimedWord("爱", 200), new TimedWord("你", 300)],
            WhisperWords.Join([("我", 10), ("爱", 20), ("你", 30)]));

    [Fact]
    public void Join_DropsReplacementCharacters() =>
        Assert.Equal(["ab"], WhisperWords.Join([(" a\uFFFD", 10), ("b", 20)]).Select(w => w.Text));

    [Fact]
    public void Join_DropsBlankWords() =>
        Assert.Equal(["x"], WhisperWords.Join([(" ", 10), (" x", 20), (" ", 30)]).Select(w => w.Text));

    [Fact]
    public void Join_WordConfidenceIsMeanOfItsTokens()
    {
        var word = WhisperWords.Join([new HeardToken(" hel", 10, 0.8f), new HeardToken("lo", 12, 0.4f)]).Single();
        Assert.Equal(0.6, word.Confidence, 3);
    }

    [Fact]
    public void Join_SegmentStartOnSpecialToken_MarksNextWord() =>
        Assert.Equal([false, true, false],
            WhisperWords.Join([new HeardToken(" a", 10), new HeardToken("[_BEG_]", 20, SegmentStart: true),
                new HeardToken(" b", 20), new HeardToken(" c", 30)]).Select(w => w.SegmentStart));

    [Fact]
    public void Join_SegmentStartWithoutSpace_StartsItsOwnWord()
    {
        var words = WhisperWords.Join([new HeardToken(" fight", 10), new HeardToken("But", 20, SegmentStart: true),
            new HeardToken(" then", 30)]);
        Assert.Equal(["fight", "But", "then"], words.Select(w => w.Text));
        Assert.Equal([false, true, false], words.Select(w => w.SegmentStart));
    }

    [Fact]
    public void Join_TupleTokens_HaveFullConfidence() =>
        Assert.Equal(1.0, WhisperWords.Join([(" a", 10)]).Single().Confidence);
}
