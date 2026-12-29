// Tests for WordTimes (validity, text edits), WordTimingEditor, ConnectorRouter and the word times of LyricDocument.
namespace LrcEditor.Core.Tests;

public sealed class WordTimesTests
{
    private const string TEXT = "one two three";
    private static readonly WordTimes WORDS = WordTimes.Create(TEXT, [0, 300, 900])!;

    [Fact]
    public void Create_RejectsOffsetsThatDoNotFit()
    {
        Assert.NotNull(WordTimes.Create(TEXT, [0, null, 900]));
        Assert.Null(WordTimes.Create(TEXT, [0, 300]));
        Assert.Null(WordTimes.Create(TEXT, [5, 300, 900]));
        Assert.Null(WordTimes.Create(TEXT, [null, 300, 900]));
        Assert.Null(WordTimes.Create(TEXT, [0, 900, 900]));
        Assert.Null(WordTimes.Create(TEXT, [0, null, null]));
        Assert.Null(WordTimes.Create("", []));
        Assert.Equal(1200, WordTimes.Create(TEXT, [0, null, 900], 1200)?.End);
        Assert.Equal(500, WordTimes.Create("one", [0], 500)?.End);
        Assert.NotNull(WordTimes.Create(TEXT, [0, null, null], 500));
        Assert.Null(WordTimes.Create(TEXT, [0, null, 900], 900));
        Assert.Null(WordTimes.Create("", [], 500));
        Assert.NotEqual(WORDS, WordTimes.Create(TEXT, [0, 300, 900], 1200));
    }

    [Theory]
    [InlineData(999, null)]
    [InlineData(1000, "one two")]
    [InlineData(1899, "one two")]
    [InlineData(1900, "three  four")]
    [InlineData(2500, "five")]
    [InlineData(99999, "five")]
    public void PhraseAt_GivesTheWordsAtTheTime(long ms, string? expected)
    {
        const string LINE = " one two three  four five ";
        var line = new LyricLine(1000, LINE, WordTimes.Create(LINE, [0, null, 900, null, 1500]));
        Assert.Equal(expected, WordTimes.PhraseAt(line, ms) is var (start, end) ? LINE[start..end] : null);
        Assert.Null(WordTimes.PhraseAt(line with { Words = null }, ms));
    }

    [Fact]
    public void Equality_ComparesTheOffsets()
    {
        Assert.Equal(new LyricLine(5, TEXT, WORDS), new LyricLine(5, TEXT, WordTimes.Create(TEXT, [0, 300, 900])));
        Assert.NotEqual(new LyricLine(5, TEXT, WORDS), new LyricLine(5, TEXT));
    }

    // The digits are the times of the words, and "-" is a word without a time.
    [Theory]
    [InlineData("la la la", "la la", 3, "13")] // The second word is deleted, not the third.
    [InlineData("la la la", "la la", 5, "12")]
    [InlineData("la la la", "la la", 0, "23")]
    [InlineData("a b c", "a  c", 2, "13")]
    [InlineData("a b c", "a bx c", 4, "123")]
    [InlineData("a b c", "a xb c", 3, "123")]
    [InlineData("a b c", "a word c", 6, "123")]
    [InlineData("a b c", "a x y c", 5, "12-3")]
    [InlineData("a b c", "a x b c", 4, "1-23")]
    [InlineData("a bcd e", "a b cd e", 4, "12-3")]
    [InlineData("a b c", "ab c", 1, "13")]
    [InlineData("a b c", "", 0, "")]
    [InlineData("a b c", "a c", -1, "13")]
    [InlineData("a b c", "a b c d", 99, "123-")]
    [InlineData("one two three", "one three", -1, "13")]
    [InlineData("one two three", "One, two tree", -1, "123")]
    public void Remap_KeepsTheTimesOnTheirWords(string before, string after, int caret, string expected)
    {
        var result = WordTimes.Remap(before, [1, 2, 3], after, caret);
        Assert.Equal(expected, string.Concat(result.Select(t => t?.ToString() ?? "-")));
    }

    [Fact]
    public void Editor_Phrase_SetsTheFirstWordAndClearsTheRest()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT, WORDS), 60000);
        Assert.Equal([1000, 1300, 1900], editor.Times);
        Assert.True(editor.SetTime(1, 2, 2500));
        Assert.Equal([1000, 2500, null], editor.Times);
        Assert.Equal(2, editor.PhraseEnd(1));
        Assert.Equal(new LyricLine(1000, TEXT, WordTimes.Create(TEXT, [0, 1500, null])),
            editor.ToLine());
    }

    [Theory]
    [InlineData(999, null)]
    [InlineData(1000, "one")]
    [InlineData(1300, "two three")]
    [InlineData(99999, "two three")]
    public void Editor_PhraseAt_GivesTheWordsAtTheTime(long ms, string? expected)
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT, WordTimes.Create(TEXT, [0, 300, null])), 60000);
        Assert.Equal(expected, editor.PhraseAt(ms) is var (start, end) ? TEXT[start..end] : null);
        editor.ClearTimes(0, 2);
        Assert.Null(editor.PhraseAt(ms));
    }

    [Fact]
    public void Editor_Undo_TakesBackPlacementMoveAndClear()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT), 60000);
        editor.SetTime(1, 1, 1500);
        editor.SetTime(1, 1, 1700);
        editor.SetTime(0, 0, 900);
        editor.ClearTimes(0, 2);

        Assert.Equal((4, 3), editor.Undo());
        Assert.Equal([900, 1700, null], editor.Times);
        Assert.Equal((0, 3), editor.Undo());
        Assert.Equal(1000, editor.LineMs);
        editor.Undo();
        Assert.Equal([1000, 1500, null], editor.Times);
        editor.Undo();
        Assert.Equal([1000, null, null], editor.Times);
        Assert.False(editor.CanUndo);
        Assert.Null(editor.Undo());

        Assert.Equal((4, 3), editor.Redo());
        Assert.Equal([1000, 1500, null], editor.Times);
        editor.SetTime(2, 2, 2000);
        Assert.False(editor.CanRedo);
    }

    [Fact]
    public void Editor_Undo_DeletedWord_GetsItsTimeBack()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT, WordTimes.Create(TEXT, [0, 300, 600])), 60000);
        editor.SetText("one three", 4);
        Assert.Equal([1000, 1600], editor.Times);

        Assert.Equal((8, 0), editor.Undo());
        Assert.Equal(TEXT, editor.Text);
        Assert.Equal([1000, 1300, 1600], editor.Times);
        editor.Redo();
        Assert.Equal("one three", editor.Text);
        Assert.Equal([1000, 1600], editor.Times);
    }

    [Fact]
    public void Editor_Undo_OneGroupIsOneStep()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT), 60000);
        var drag = new object();
        editor.SetTime(1, 1, 1500, drag);
        editor.SetTime(1, 1, 1600, drag);
        editor.SetTime(1, 1, 1700, new object());
        editor.Undo();
        Assert.Equal([1000, 1600, null], editor.Times);
        editor.Undo();
        Assert.Equal([1000, null, null], editor.Times);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void Editor_NoChange_IsNoStep()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT), 60000);
        editor.SetText(TEXT, 0);
        editor.SetTime(0, 0, 1000);
        editor.ClearTimes(0, 2);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void Editor_TimeStaysBetweenTheNeighbors()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT, WORDS), 60000);
        editor.SetTime(1, 1, 0);
        Assert.Equal(1010, editor.Times[1]);
        editor.SetTime(1, 1, 99999);
        Assert.Equal(1890, editor.Times[1]);
        editor.SetTime(2, 2, 99999);
        Assert.Equal(60000, editor.Times[2]);
    }

    [Fact]
    public void Editor_FirstWord_MovesTheLineStartAndNoOtherWord()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT, WORDS), 60000);
        editor.SetTime(0, 0, 400);
        Assert.Equal(400, editor.LineMs);
        Assert.Equal([400, 1300, 1900], editor.Times);
        editor.ClearTimes(0, 2);
        Assert.Equal(new LyricLine(400, TEXT), editor.ToLine());
    }

    [Fact]
    public void Editor_DeletedFirstWord_NextWordStartsTheLine()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT, WORDS), 60000);
        editor.SetText("two three", 0);
        Assert.Equal(1300, editor.LineMs);
        editor.SetText("", 0);
        Assert.Equal(new LyricLine(1300, ""), editor.ToLine());
        editor.SetText("new", 3);
        Assert.Equal([1300], editor.Times);
    }

    [Theory]
    [InlineData(4, 4, 1, 1)] // A double-click also selects the space after the word.
    [InlineData(0, 7, 0, 1)]
    [InlineData(2, 3, 0, 1)]
    public void Editor_WordsAt_TakesTheTouchedWords(int start, int length, int first, int last) =>
        Assert.Equal((first, last), new WordTimingEditor(new LyricLine(0, TEXT), 100).WordsAt(start, length));

    [Fact]
    public void Editor_WordsAt_CaretOrOnlySpaces_IsNull()
    {
        Assert.Null(new WordTimingEditor(new LyricLine(0, "a   b"), 100).WordsAt(2, 1));
        Assert.Null(new WordTimingEditor(new LyricLine(0, TEXT), 100).WordsAt(5, 0));
    }

    /// <summary>Checks the parts of all pairs of lines for a shared pixel, for many random line sets.</summary>
    [Fact]
    public void Lanes_LinesNeverTouch()
    {
        var random = new Random(7);
        for (var run = 0; run < 3000; run++)
        {
            var count = random.Next(1, 16);
            int[] Columns() => [.. Enumerable.Range(0, 200).OrderBy(_ => random.Next()).Take(count).Order()];
            var lines = Columns().Zip(Columns()).ToList();
            var lanes = ConnectorRouter.Lanes(lines, 0);
            var floor = lanes.Max() + 2;
            var used = new Dictionary<(int, int), int>();
            for (var i = 0; i < count; i++)
            {
                var (from, to) = lines[i];
                var y = lanes[i] + 1;
                var cells = Enumerable.Range(0, y + 1).Select(r => (from, r))
                    .Concat(Enumerable.Range(Math.Min(from, to), Math.Abs(from - to) + 1).Select(x => (x, y)))
                    .Concat(Enumerable.Range(y, floor - y + 1).Select(r => (to, r)));
                foreach (var cell in cells)
                    Assert.True(used.TryAdd(cell, i) || used[cell] == i, $"run {run}: {i} touches {used[cell]}");
            }
        }
    }

    [Theory]
    [InlineData("[00:01.00]<00:01.00>one <00:01.50>two <00:02.00>three", "one two three", "0,500,1000")]
    [InlineData("[00:01.00] <00:01.00> one <00:01.50> two three <00:03.00>", "one two three", "0,500,- end 2000")]
    [InlineData("[00:01.00]<00:01.00>one<00:01.40> <00:01.50>two <00:02.00>th<00:02.20>ree", "one two three", "0,500,1000")]
    [InlineData("[00:01.00]one <00:01.50>two three", "one two three", "0,500,-")]
    [InlineData("[00:01.00]<00:01.00>one <00:00.50>two <00:02.00>three", "one two three", "0,-,1000")]
    [InlineData("[00:01.00]<00:01.00>one two<00:02.00>", "one two", "0,- end 1000")]
    [InlineData("[00:01.00]<00:01.00>Oh<00:02.00>", "Oh", "0 end 1000")]
    [InlineData("[00:01.00]<00:01.00>one <00:02.00>two<00:02.00>", "one two", "0,1000")]
    [InlineData("[00:01.00]<00:02.00>", "", "none")]
    [InlineData("[00:01.00]I <3 you <b>", "I <3 you <b>", "none")]
    [InlineData("[00:01.00]<00:01.00>one line", "one line", "none")]
    public void Lrc_ReadsWordMarks(string lrc, string text, string offsets)
    {
        var line = LrcFormat.Parse(lrc).Lines.Single();
        Assert.Equal((1000, text), (line.TimeMs, line.Text));
        Assert.Equal(offsets, line.Words is { } w ? string.Join(",", w.Offsets.Select(o => o?.ToString() ?? "-"))
                                                      + (w.End is { } end ? $" end {end}" : "") : "none");
    }

    [Fact]
    public void Lrc_WritesMarksOnlyOnLinesWithWordTimes()
    {
        var doc = new LyricDocument();
        doc.Add(1000, TEXT);
        doc.Add(new LyricLine(2000, TEXT, WordTimes.Create(TEXT, [0, null, 900])));
        doc.Add(new LyricLine(4000, TEXT, WordTimes.Create(TEXT, [0, null, 900])));
        doc.Add(6000, TEXT);
        var text = LrcFormat.Write(doc);
        Assert.Equal("[00:01.00][00:06.00]one two three\n[00:02.00]<00:02.00>one two <00:02.90>three\n"
                     + "[00:04.00]<00:04.00>one two <00:04.90>three\n", text);
        Assert.Equal(doc.Lines, LrcFormat.Parse(text).Lines);
    }

    [Fact]
    public void Lrc_WithoutWordTimes_WritesNoMarksAndJoinsEqualLines()
    {
        var doc = new LyricDocument();
        doc.Add(1000, TEXT);
        doc.Add(new LyricLine(2000, TEXT, WordTimes.Create(TEXT, [0, null, 900])));
        Assert.Equal("[00:01.00][00:02.00]one two three\n", LrcFormat.Write(doc, wordTimes: false));
        Assert.NotNull(doc.Lines[1].Words);
    }

    [Fact]
    public void EndTime_SurvivesLrcClipboardAndTextEdit()
    {
        var doc = new LyricDocument();
        doc.Add(new LyricLine(2000, TEXT, WordTimes.Create(TEXT, [0, null, 900], 1500)));
        var text = LrcFormat.Write(doc);
        Assert.Equal("[00:02.00]<00:02.00>one two <00:02.90>three<00:03.50>\n", text);
        Assert.Equal(doc.Lines, LrcFormat.Parse(text).Lines);
        Assert.Equal("[00:02.00]one two three\n", LrcFormat.Write(doc, wordTimes: false));
        Assert.Equal(1500, LineClipboard.Parse(LineClipboard.Format(doc.Lines))![0].Words?.End);
        doc.SetText(0, "one two");
        Assert.Equal(1500, doc.Lines[0].Words?.End);
    }

    [Fact]
    public void PhraseAt_StopsAtTheEndTime()
    {
        var line = new LyricLine(1000, TEXT, WordTimes.Create(TEXT, [0, null, 900], 1500));
        var editor = new WordTimingEditor(line, 60000);
        Assert.Equal(new WordSpan(8, 13), WordTimes.PhraseAt(line, 2499));
        Assert.Equal(new WordSpan(8, 13), editor.PhraseAt(2499));
        Assert.Null(WordTimes.PhraseAt(line, 2500));
        Assert.Null(editor.PhraseAt(2500));
        editor.ClearTimes(0, 2);
        Assert.Equal(new WordSpan(0, 13), editor.PhraseAt(1200));
    }

    [Fact]
    public void Editor_End_StaysBehindTheLastWordAndInTheSong()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT, WORDS), 5000);
        Assert.Null(editor.EndMs);
        Assert.True(editor.SetEnd(1200));
        Assert.Equal(1910, editor.EndMs);
        editor.SetEnd(9000);
        Assert.Equal(5000, editor.EndMs);
        Assert.False(new WordTimingEditor(new LyricLine(0, ""), 5000).SetEnd(100));
    }

    [Fact]
    public void Editor_End_DoesNotLimitTheWords()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT, WordTimes.Create(TEXT, [0, 300, 900], 1500)), 5000);
        var drag = new object();
        editor.SetTime(2, 2, 2400, drag);
        Assert.Equal((2400L, 2500L), (editor.Times[2], editor.EndMs));
        editor.SetTime(2, 2, 4000, drag);
        Assert.Equal((4000L, 4010L), (editor.Times[2], editor.EndMs));
        editor.SetTime(2, 2, 9000, drag);
        Assert.Equal((4990L, 5000L), (editor.Times[2], editor.EndMs));
        editor.SetTime(2, 2, 2000, drag);
        Assert.Equal((2000L, 2500L), (editor.Times[2], editor.EndMs));
        editor.SetTime(2, 2, 3000);
        Assert.Equal((3000L, 3010L), (editor.Times[2], editor.EndMs));
        Assert.Equal((8, 5), editor.Undo());
        Assert.Equal((2000L, 2500L), (editor.Times[2], editor.EndMs));
        editor.Undo();
        Assert.Equal((1900L, 2500L), (editor.Times[2], editor.EndMs));
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void Editor_End_UndoesAndClears()
    {
        var editor = new WordTimingEditor(new LyricLine(1000, TEXT, WORDS), 5000);
        var drag = new object();
        editor.SetEnd(2500, drag);
        editor.SetEnd(2600, drag);
        editor.ClearEnd();
        Assert.Null(editor.EndMs);
        Assert.Equal((TEXT.Length, 0), editor.Undo());
        Assert.Equal(2600, editor.EndMs);
        editor.ClearAll();
        Assert.Equal(new LyricLine(1000, TEXT), editor.ToLine());
        editor.Undo();
        Assert.Equal((2600L, 1900L), (editor.EndMs, editor.Times[2]));
        editor.Undo();
        Assert.Null(editor.EndMs);
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void Lrc_WithMilliseconds_KeepsExactTimes()
    {
        var doc = new LyricDocument();
        doc.Add(new LyricLine(2003, TEXT, WordTimes.Create(TEXT, [0, null, 907])));
        var text = LrcFormat.Write(doc, milliseconds: true);
        Assert.Equal("[00:02.003]<00:02.003>one two <00:02.910>three\n", text);
        Assert.Equal(doc.Lines, LrcFormat.Parse(text).Lines);
    }

    [Fact]
    public void Lrc_SeveralTimes_ShareTheOffsets() =>
        Assert.All(LrcFormat.Parse("[00:01.00][00:05.00]<00:01.00>a <00:01.30>b").Lines,
            l => Assert.Equal([0, 300], l.Words!.Offsets));

    [Fact]
    public void Clipboard_KeepsTheWordTimes()
    {
        var line = new LyricLine(1003, TEXT, WordTimes.Create(TEXT, [0, 301, 902]));
        Assert.Equal([line with { TimeMs = 0 }], LineClipboard.Parse(LineClipboard.Format([line])));
    }

    private static LyricDocument Document()
    {
        var doc = new LyricDocument();
        doc.Add(new LyricLine(1000, TEXT, WORDS));
        doc.Add(5000, "plain");
        return doc;
    }

    [Fact]
    public void Document_MoveAndCopy_KeepTheWordTimes()
    {
        var doc = Document();
        doc.SetTime(0, 6000);
        doc.Duplicate([1], 8000, 60000);
        doc.MoveTo([2], 9000, 60000);
        Assert.Equal([null, WORDS, WORDS], doc.Lines.Select(l => l.Words));
    }

    [Fact]
    public void Document_ClearTimes_RemovesTheWordTimes()
    {
        var doc = Document();
        doc.ClearTimes([0]);
        Assert.Null(doc.Lines[0].Words);
        doc = Document();
        doc.ResetTimes();
        Assert.Null(doc.Lines[0].Words);
    }

    [Fact]
    public void Document_SetText_KeepsTheTimesOfTheOtherWords()
    {
        var doc = Document();
        doc.SetText(0, "one three");
        Assert.Equal(WordTimes.Create("one three", [0, 900]), doc.Lines[0].Words);
        doc = Document();
        doc.SetText(0, "two three");
        Assert.Equal(new LyricLine(1000, "two three", WordTimes.Create("two three", [0, 900])), doc.Lines[0]);
    }

    [Fact]
    public void Document_ReplaceLineAndClearWords_FireOneChange()
    {
        var doc = Document();
        var changes = 0;
        doc.Changed += () => changes++;
        Assert.Equal(1, doc.ReplaceLine(0, new LyricLine(7000, TEXT, WORDS)));
        Assert.Equal(1, changes);
        doc.ClearWords([0, 1]);
        Assert.Equal(2, changes);
        Assert.Equal(new LyricLine(7000, TEXT), doc.Lines[1]);
        doc.ClearWords([0, 1]);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Project_RoundTripsWordTimes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lrc-words-{Guid.NewGuid():N}.lyricproj");
        try
        {
            var doc = Document();
            doc.Add(new LyricLine(7000, "a b c", WordTimes.Create("a b c", [0, null, 40])));
            doc.Add(new LyricLine(8000, "a b", WordTimes.Create("a b", [0, null], 700)));
            ProjectFile.Save(path, Path.ChangeExtension(path, ".mp3"), doc);
            Assert.Equal(doc.Lines, ProjectFile.Load(path).Document.Lines);

            // Bad word times go away, and the line stays.
            var song = Path.ChangeExtension(path, ".mp3").Replace('\\', '/');
            File.WriteAllText(path, $$"""
                {"version":1,"song":{"absolutePath":"{{song}}"},
                 "lines":[{"timeMs":5,"text":"a b","wordOffsets":[0,9,12]}]}
                """);
            Assert.Equal([new LyricLine(5, "a b")], ProjectFile.Load(path).Document.Lines);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
