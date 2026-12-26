// Matches heard words (with times) to lyric words, and gives each lyric line a start time. Heard words only serve as
// time anchors. Their text never reaches the lyrics.
using System.Globalization;
using System.Text;

namespace LrcEditor.Core;

public sealed record TimedWord(string Text, long StartMs);

public sealed record LineTiming(long TimeMs, bool Matched);

public static class WordAligner
{
    private const int MatchScore = 2;
    private const int MismatchScore = -1;
    private const int GapScore = -1;
    private const int MinFuzzyLength = 4;

    /// <summary>
    /// Lowercase words with accents folded and apostrophes removed. Other punctuation separates words. Each CJK
    /// ideograph, Hiragana or Katakana character is its own word.
    /// </summary>
    public static IReadOnlyList<string> Words(string text)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (IsCjk(c))
            {
                Flush();
                words.Add(c.ToString());
            }
            else if (char.IsLetterOrDigit(c))
            {
                current.Append(char.ToLowerInvariant(c));
            }
            else if (c is not ('\'' or '\u2019' or '\u02BC'))
            {
                Flush();
            }
        }
        Flush();
        return words;

        void Flush()
        {
            if (current.Length > 0) words.Add(current.ToString().Normalize(NormalizationForm.FormC));
            current.Clear();
        }
    }

    /// <summary>
    /// Aligns the lyric words with the heard words by global sequence alignment. A line takes the time of its first
    /// matched word. Other lines take times between their neighbors, or at the matched word rate at the edges.
    /// Times are clamped to [0, durationMs] and are non-decreasing.
    /// </summary>
    public static IReadOnlyList<LineTiming> Align(IReadOnlyList<string> lines, IReadOnlyList<TimedWord> heard,
        long durationMs)
    {
        if (lines.Count == 0) return [];
        var lyricWords = new List<(string Word, int Line)>();
        var linePos = new int[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            linePos[i] = lyricWords.Count;
            foreach (var w in Words(lines[i])) lyricWords.Add((w, i));
        }
        var heardWords = heard.SelectMany(h => Words(h.Text).Select(w => (Word: w, h.StartMs))).ToList();

        var anchors = Anchors(lyricWords.Select(w => w.Word).ToList(), heardWords.Select(w => w.Word).ToList());
        var lineTime = new long?[lines.Count];
        var anchorPoints = new List<(int Index, long Ms)>();
        foreach (var (li, hi) in anchors)
        {
            var ms = heardWords[hi].StartMs;
            anchorPoints.Add((li, ms));
            lineTime[lyricWords[li].Line] ??= ms;
        }

        var total = lyricWords.Count;
        double rate = total == 0 ? 0 : (double)durationMs / total;
        if (anchorPoints.Count >= 2)
        {
            var (fi, ft) = anchorPoints[0];
            var (la, lt) = anchorPoints[^1];
            if (la > fi && lt > ft) rate = (double)(lt - ft) / (la - fi);
        }

        var matched = Enumerable.Range(0, lines.Count).Where(i => lineTime[i] is not null).ToList();
        var result = new long[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            if (lineTime[i] is { } t)
            {
                result[i] = t;
                continue;
            }
            var before = matched.LastOrDefault(m => m < i, -1);
            var after = matched.FirstOrDefault(m => m > i, -1);
            double guess;
            if (before < 0 && after < 0) guess = rate * linePos[i];
            else if (before < 0) guess = lineTime[after]!.Value - rate * (linePos[after] - linePos[i]);
            else if (after < 0) guess = lineTime[before]!.Value + rate * (linePos[i] - linePos[before]);
            else
            {
                var span = linePos[after] - linePos[before];
                var ta = lineTime[before]!.Value;
                var tb = lineTime[after]!.Value;
                guess = span == 0 ? ta : ta + (double)(tb - ta) * (linePos[i] - linePos[before]) / span;
            }
            result[i] = (long)Math.Round(guess, MidpointRounding.AwayFromZero);
        }

        var timings = new LineTiming[lines.Count];
        long floor = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            floor = Math.Max(floor, Math.Clamp(result[i], 0, Math.Max(0, durationMs)));
            timings[i] = new LineTiming(floor, lineTime[i] is not null);
        }
        return timings;
    }

    /// <summary>Needleman-Wunsch alignment. Returns the (lyric index, heard index) pairs whose words match.</summary>
    private static List<(int Lyric, int Heard)> Anchors(List<string> lyric, List<string> heard)
    {
        int n = lyric.Count, m = heard.Count;
        var score = new int[n + 1, m + 1];
        for (var i = 1; i <= n; i++) score[i, 0] = i * GapScore;
        for (var j = 1; j <= m; j++) score[0, j] = j * GapScore;
        for (var i = 1; i <= n; i++)
        {
            for (var j = 1; j <= m; j++)
            {
                var diag = score[i - 1, j - 1] + (IsMatch(lyric[i - 1], heard[j - 1]) ? MatchScore : MismatchScore);
                score[i, j] = Math.Max(diag, Math.Max(score[i - 1, j], score[i, j - 1]) + GapScore);
            }
        }

        var pairs = new List<(int, int)>();
        int a = n, b = m;
        while (a > 0 && b > 0)
        {
            var match = IsMatch(lyric[a - 1], heard[b - 1]);
            if (score[a, b] == score[a - 1, b - 1] + (match ? MatchScore : MismatchScore))
            {
                if (match) pairs.Add((a - 1, b - 1));
                a--;
                b--;
            }
            else if (score[a, b] == score[a - 1, b] + GapScore) a--;
            else b--;
        }
        pairs.Reverse();
        return pairs;
    }

    private static bool IsMatch(string a, string b) =>
        a == b || (a.Length >= MinFuzzyLength && b.Length >= MinFuzzyLength && WithinOneEdit(a, b));

    private static bool WithinOneEdit(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return false;
        if (a.Length > b.Length) (a, b) = (b, a);
        int i = 0, j = 0;
        var edits = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j])
            {
                i++;
                j++;
                continue;
            }
            if (++edits > 1) return false;
            if (a.Length == b.Length) i++;
            j++;
        }
        return edits + (b.Length - j) + (a.Length - i) <= 1;
    }

    public static bool IsCjk(char c) =>
        c is >= '\u4E00' and <= '\u9FFF' or >= '\u3400' and <= '\u4DBF' or >= '\u3040' and <= '\u30FF';
}
