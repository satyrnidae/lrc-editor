// Tests for SyncedText: line entries, word entries, and the places of the newline.
namespace LrcEditor.Core.Tests;

public sealed class SyncedTextTests
{
    private static void Check(LyricLine[] expected, params LyricLine[] entries) =>
        Assert.Equal(expected, SyncedText.Lines(entries));

    [Fact]
    public void NoNewline_EachEntryIsALine() => Check([new(0, "one"), new(500, ""), new(900, "two")],
        new(0, "one"), new(500, " "), new(900, "two "));

    [Fact]
    public void NewlineInFront_IsTheFormOfTheSpecification() => Check([new(0, "one"), new(500, ""), new(900, "two")],
        new(0, "one"), new(500, "\n"), new(900, "\ntwo"));

    [Fact]
    public void NewlineAtTheEnd_AddsNoBlankLines() => Check([new(0, "one"), new(900, "two")],
        new(0, "one\r\n"), new(900, "two\n"));

    [Fact]
    public void Words_BecomeLinesWithTheTimeOfTheFirstWord() =>
        Check([new(100, "Strangers in the", WordTimes.Create("Strangers in the", [0, 400, 600])), new(2000, "night")],
            new(100, "Stran"), new(300, "gers"), new(500, " in"), new(700, " the"), new(2000, "\nnight"));

    [Fact]
    public void Words_NewlineAsItsOwnEntry_DoesNotSetTheTime() =>
        Check([new(100, "one two", WordTimes.Create("one two", [0, 200])), new(2000, "three")],
            new(100, "one"), new(300, " two"), new(900, "\n"), new(2000, "three"));

    [Fact]
    public void EntryWithoutText_AfterTheLastWord_IsTheEnd() =>
        Check([new(100, "one two", WordTimes.Create("one two", [0, 200], 500)), new(2000, "three")],
            new(100, "one"), new(300, " two"), new(600, ""), new(2000, "\nthree"));

    [Fact]
    public void Empty_GivesNoLines() => Assert.Empty(SyncedText.Lines([]));
}
