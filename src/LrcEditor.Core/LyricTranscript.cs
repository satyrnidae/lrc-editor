// Turns heard words with start times into timed lyric lines, for lyrics that come from the recognizer alone.
using System.Text;

namespace LrcEditor.Core;

public static class LyricTranscript
{
    /// <summary>A gap of this length or more between two word starts is a pause. A pause starts a new line.</summary>
    public const long PAUSE_MS = 1500;

    /// <summary>A line with this many words ends, so that a long run without pauses still gives short lines.</summary>
    public const int MAX_LINE_WORDS = 10;

    /// <summary>
    /// A line whose words have a lower mean confidence is dropped. Without a prompt, Whisper invents text over
    /// instrumental parts, and those words get low token probabilities. Not yet tuned on real songs.
    /// </summary>
    public const double MIN_LINE_CONFIDENCE = 0.5;

    /// <summary>The shortest time to sing one word. A line repeat cannot start sooner than this per word.</summary>
    public const long MIN_WORD_MS = 250;

    /// <summary>Words that start with a capital letter but do not start a sentence.</summary>
    private static readonly HashSet<string> CONTRACTIONS_OF_THE_WORD_I = ["I", "I'm", "I'll", "I've", "I'd"];

    /// <summary>
    /// Groups words into lines. These end a line:
    /// - a pause between two kept words,
    /// - the start of a Whisper segment,
    /// - a word that starts with a capital letter, other than "I" and its short forms,
    /// - a word that ends with ".", "!" or "?",
    /// - the word limit.
    /// A line starts at the time of its first word. Notes in brackets, parentheses or asterisks (such as "[Music]",
    /// "(upbeat music)" or "*laughs*") are removed, also when they span words. Text before a closing mark without an
    /// opening mark is removed too. A segment start or a pause after any word ends an open note. Words without a
    /// letter or digit are dropped. A trailing comma, period, semicolon or colon is removed from each line. Two CJK
    /// words join without a space. Lines below <see cref="MIN_LINE_CONFIDENCE"/> are dropped.
    /// </summary>
    public static IReadOnlyList<LyricLine> ToLines(IReadOnlyList<TimedWord> words)
    {
        var lines = new List<LyricLine>();
        var text = new StringBuilder();
        var count = 0;
        double confidence = 0;
        long start = 0;
        long? previousKept = null;
        long? previousAny = null;
        var lastCjk = false;
        var notes = new NoteState();
        foreach (var word in words)
        {
            if (word.SegmentStart || word.StartMs - previousAny >= PAUSE_MS) notes = new NoteState();
            previousAny = word.StartMs;
            var kept = StripNotes(word.Text, ref notes);
            if (!kept.Any(char.IsLetterOrDigit)) continue;
            if (word.SegmentStart || word.StartMs - previousKept >= PAUSE_MS || StartsSentence(kept)) Flush();
            previousKept = word.StartMs;
            var cjk = kept.Any(WordAligner.IsCjk);
            if (count == 0) start = word.StartMs;
            else if (!(cjk && lastCjk)) text.Append(' ');
            text.Append(kept);
            confidence += word.Confidence;
            lastCjk = cjk;
            count++;
            if (count >= MAX_LINE_WORDS || kept[^1] is '.' or '!' or '?') Flush();
        }
        Flush();
        return lines;

        void Flush()
        {
            var line = text.ToString().TrimEnd('.', ',', ';', ':', ' ');
            if (line.Length > 0 && confidence / count >= MIN_LINE_CONFIDENCE && !IsWindowEcho(lines, start, line))
                lines.Add(new LyricLine(start, line));
            text.Clear();
            count = 0;
            confidence = 0;
            lastCjk = false;
        }
    }

    /// <summary>
    /// True if the line has the same words as the last kept line and starts sooner than those words can be sung.
    /// Overlapping recognition windows can both keep a phrase near a window edge, each at a slightly different time.
    /// </summary>
    private static bool IsWindowEcho(List<LyricLine> lines, long start, string line)
    {
        if (lines.Count == 0) return false;
        var previous = lines[^1];
        var words = WordAligner.Words(line).ToList();
        return words.SequenceEqual(WordAligner.Words(previous.Text))
               && start - previous.TimeMs < words.Count * MIN_WORD_MS;
    }

    private static bool StartsSentence(string word)
    {
        if (!char.IsUpper(word[0])) return false;
        var bare = word.Replace('\u2019', '\'').TrimEnd(',', '.', '!', '?', ';', ':');
        return !CONTRACTIONS_OF_THE_WORD_I.Contains(bare);
    }

    /// <summary>Open brackets and parentheses, and an open asterisk note.</summary>
    private struct NoteState
    {
        public int Depth;
        public bool InStar;
    }

    /// <summary>
    /// Removes the note parts of a word. An asterisk opens a note at the word start or after a mark, and closes the
    /// open asterisk note. An asterisk after a letter or digit with no open note, and a closing bracket with no open
    /// bracket, close a note that started before the words: the text before them is removed.
    /// </summary>
    private static string StripNotes(string word, ref NoteState state)
    {
        var kept = new StringBuilder();
        for (var i = 0; i < word.Length; i++)
        {
            var c = word[i];
            switch (c)
            {
                case '(' or '[':
                    state.Depth++;
                    break;
                case ')' or ']':
                    if (state.Depth > 0) state.Depth--;
                    else kept.Clear();
                    break;
                case '*' when state.InStar:
                    state.InStar = false;
                    break;
                case '*' when i > 0 && char.IsLetterOrDigit(word[i - 1]):
                    kept.Clear();
                    break;
                case '*':
                    state.InStar = true;
                    break;
                default:
                    if (state is { Depth: 0, InStar: false }) kept.Append(c);
                    break;
            }
        }
        return kept.ToString();
    }
}
