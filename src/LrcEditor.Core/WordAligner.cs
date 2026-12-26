// Matches heard words (with times) to lyric words, and gives each lyric line a start time. Heard words only serve as
// time anchors. Their text never reaches the lyrics.
using System.Globalization;
using System.Text;

namespace LrcEditor.Core;

/// <summary>
/// A heard word. Confidence is the mean probability of its Whisper tokens, from 0 to 1. SegmentStart is true for
/// the first word of a Whisper segment.
/// </summary>
public sealed record TimedWord(string Text, long StartMs, double Confidence = 1, bool SegmentStart = false);

/// <summary>One sung instance of a lyric line. <see cref="Line"/> is the index of the written line.</summary>
public sealed record LineTiming(int Line, long TimeMs, bool Matched);

public static class WordAligner
{
    private const int MATCH_SCORE = 2;
    private const int MISMATCH_SCORE = -1;
    private const int GAP_SCORE = -1;
    private const int MIN_FUZZY_LENGTH = 4;

    /// <summary>The cost of a jump between lines: the score of three matched words.</summary>
    private const int JUMP_SCORE = -6;

    /// <summary>
    /// A run of at least this many heard words with one start time is a stack. Whisper gives stacks when its timing
    /// fails, often at a window end or in text that repeats the prompt. Shorter runs usually sit inside one line, so
    /// they cannot give several lines one time. 3 and 4 lost matches on a tuning song, and 5 lost none.
    /// </summary>
    private const int MIN_STACK = 5;

    /// <summary>Heard words closer than this have collapsed times. Sung words are further apart.</summary>
    private const long COLLAPSED_GAP_MS = 50;

    /// <summary>The fewest matched words in a run for the echo rule. Fewer gaps give no clear rate.</summary>
    private const int MIN_ECHO_WORDS = 4;

    /// <summary>
    /// An echo run spans less than this per word gap. Real singing with collapsed times still spans its real length
    /// (0.6 s per gap on a tuning song), and prompt echoes span about 0.2 s per gap.
    /// </summary>
    private const long MAX_ECHO_GAP_MS = 300;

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
    /// Aligns the lyric words with the heard words and returns the line instances in sung order. The match may jump
    /// from the end of a line to the start of any line, so a line that the singer repeats gets one instance per
    /// repeat. An instance takes the time of its first matched word. Other instances take times between their
    /// neighbors, or at the matched word rate at the edges. Times are clamped to [0, durationMs] and are
    /// non-decreasing. Every written line appears at least once.
    /// </summary>
    public static IReadOnlyList<LineTiming> Align(IReadOnlyList<string> lines, IReadOnlyList<TimedWord> heard,
        long durationMs)
    {
        if (lines.Count == 0) return [];
        var lyricWords = new List<(string Word, int Line)>();
        var linePos = new int[lines.Count];
        var lineLen = new int[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            linePos[i] = lyricWords.Count;
            foreach (var w in Words(lines[i])) lyricWords.Add((w, i));
            lineLen[i] = lyricWords.Count - linePos[i];
        }
        var heardWords = Unstacked(heard).SelectMany(h => Words(h.Text).Select(w => (Word: w, h.StartMs))).ToList();

        var path = MatchPath([.. lyricWords.Select(w => w.Word)], [.. heardWords.Select(w => w.Word)], linePos,
            lineLen);
        var instances = Instances(path, lyricWords, heardWords, linePos, lines.Count);
        return Times(instances, lineLen, durationMs);
    }

    /// <summary>
    /// The heard words without stacks, except the first word of each stack. The words of a stack have no real times,
    /// and they can be invented text. As anchors they give many lines one time, and they can add false line copies.
    /// </summary>
    private static List<TimedWord> Unstacked(IReadOnlyList<TimedWord> heard)
    {
        var kept = new List<TimedWord>();
        for (var start = 0; start < heard.Count;)
        {
            var end = start + 1;
            while (end < heard.Count && heard[end].StartMs == heard[start].StartMs) end++;
            if (end - start >= MIN_STACK) kept.Add(heard[start]);
            else kept.AddRange(heard.Skip(start).Take(end - start));
            start = end;
        }
        return kept;
    }

    /// <summary>One visit of the match path to a written line, with the heard times of its matched words.</summary>
    private sealed class Instance(int line)
    {
        public int Line { get; } = line;
        public List<(int Offset, long Ms)> Matches { get; } = [];
    }

    /// <summary>
    /// A step of the match path. Lyric is -1 for a skipped heard word. Jump marks a jump just before the step.
    /// </summary>
    private readonly record struct Step(int Lyric, int Heard, bool Matched, bool Jump);

    /// <summary>
    /// Needleman-Wunsch alignment with a jump move. From the end of a line, or from the start of the lyrics, the path
    /// may move to the start of any line at the same heard word, for <see cref="JUMP_SCORE"/>. The path may end at
    /// the end of any line. Returns the steps in forward order.
    /// </summary>
    private static List<Step> MatchPath(List<string> lyric, List<string> heard, int[] linePos, int[] lineLen)
    {
        int n = lyric.Count, m = heard.Count;
        var starts = linePos.Distinct().Where(p => p < n).ToArray();
        var ends = linePos.Select((p, k) => p + lineLen[k]).Prepend(0).Distinct().ToArray();
        var score = new int[n + 1, m + 1];
        var jumpFrom = new int[n + 1, m + 1];
        for (var j = 0; j <= m; j++)
        {
            for (var i = 0; i <= n; i++)
            {
                jumpFrom[i, j] = -1;
                if (i == 0) score[0, j] = j * GAP_SCORE;
                else if (j == 0) score[i, 0] = i * GAP_SCORE;
                else
                {
                    var pair = IsMatch(lyric[i - 1], heard[j - 1]) ? MATCH_SCORE : MISMATCH_SCORE;
                    var diag = score[i - 1, j - 1] + pair;
                    score[i, j] = Math.Max(diag, Math.Max(score[i - 1, j], score[i, j - 1]) + GAP_SCORE);
                }
            }

            // The jump update follows the normal cells of the column. A vertical pass then carries raised line
            // starts down the column, so that the path can skip the first words of a line after a jump.
            var bestEnd = ends[0];
            foreach (var e in ends)
                if (score[e, j] > score[bestEnd, j]) bestEnd = e;
            var jumped = score[bestEnd, j] + JUMP_SCORE;
            foreach (var s in starts)
            {
                if (jumped <= score[s, j]) continue;
                score[s, j] = jumped;
                jumpFrom[s, j] = bestEnd;
            }
            for (var i = 1; i <= n; i++)
            {
                if (score[i - 1, j] + GAP_SCORE <= score[i, j]) continue;
                score[i, j] = score[i - 1, j] + GAP_SCORE;
                jumpFrom[i, j] = -1;
            }
        }

        var a = ends[0];
        foreach (var e in ends)
            if (score[e, m] > score[a, m]) a = e;
        var b = m;
        var steps = new List<Step>();
        var jumpPending = false;
        while (a > 0 || b > 0)
        {
            if (jumpFrom[a, b] >= 0)
            {
                jumpPending = true;
                a = jumpFrom[a, b];
                continue;
            }
            Step step;
            if (a > 0 && b > 0 && score[a, b] == score[a - 1, b - 1]
                + (IsMatch(lyric[a - 1], heard[b - 1]) ? MATCH_SCORE : MISMATCH_SCORE))
            {
                step = new Step(a - 1, b - 1, IsMatch(lyric[a - 1], heard[b - 1]), false);
                a--;
                b--;
            }
            else if (a > 0 && (b == 0 || score[a, b] == score[a - 1, b] + GAP_SCORE))
            {
                step = new Step(a - 1, -1, false, false);
                a--;
            }
            else
            {
                step = new Step(-1, b - 1, false, false);
                b--;
            }
            // The back-trace runs backward, so a jump belongs to the step that follows it in sung order: the one
            // found just before the jump was seen.
            if (jumpPending && steps.Count > 0)
            {
                var last = steps[^1];
                steps[^1] = last with { Jump = true };
            }
            jumpPending = false;
            steps.Add(step);
        }
        if (jumpPending && steps.Count > 0) steps[^1] = steps[^1] with { Jump = true };
        steps.Reverse();
        return steps;
    }

    /// <summary>
    /// Groups the path into line instances. An instance with no matched word stays if a matched word comes before it
    /// with no jump between them, and the path pairs one of its words with a heard word. Other unmatched instances are
    /// dropped, except the first instance of a line that has no kept instance. A written line with no instance is
    /// inserted after the first instance of the line above it, or first for line 0.
    /// </summary>
    private static List<Instance> Instances(List<Step> path, List<(string Word, int Line)> lyricWords,
        List<(string Word, long StartMs)> heardWords, int[] linePos, int lineCount)
    {
        var instances = new List<Instance>();
        // An instance is misheard if a matched word comes before it with no jump between them, and the path pairs at
        // least one of its words with a heard word.
        var runStart = new HashSet<Instance>();
        var misheard = new HashSet<Instance>();
        Instance? current = null;
        var newInstance = false;
        var runMatched = false;
        // The instances of each jump-free run, for the echo rule below.
        var runs = new List<List<Instance>> { new() };
        foreach (var step in path)
        {
            if (step.Jump)
            {
                newInstance = true;
                runMatched = false;
                runs.Add([]);
            }
            if (step.Lyric < 0) continue;
            var line = lyricWords[step.Lyric].Line;
            if (current is null || newInstance || current.Line != line)
            {
                current = new Instance(line);
                instances.Add(current);
                runs[^1].Add(current);
                if (runMatched) runStart.Add(current);
                newInstance = false;
            }
            if (step.Heard >= 0 && runStart.Contains(current)) misheard.Add(current);
            if (!step.Matched) continue;
            current.Matches.Add((step.Lyric - linePos[line], heardWords[step.Heard].StartMs));
            runMatched = true;
        }

        // Whisper repeats the end of its prompt where it cannot read the singing. The repeat has no audio, so most of
        // its words get collapsed times. Such a run gives no times and no misheard copies, and the rules below drop
        // its instances unless a line has no other instance.
        foreach (var run in runs.Where(IsEcho))
        {
            foreach (var inst in run)
            {
                inst.Matches.Clear();
                misheard.Remove(inst);
            }
        }

        // A misheard instance stays: the singer went on in written order, and Whisper heard other words in its place.
        // Other unmatched instances go, except the first instance of a line that has no kept instance. A line that the
        // path skips with no heard words in its place is not misheard.
        var keptLines = instances.Where(Kept).Select(inst => inst.Line).ToHashSet();
        var seen = new HashSet<int>();
        instances = [.. instances.Where(inst => Kept(inst) || (!keptLines.Contains(inst.Line) && seen.Add(inst.Line)))];
        for (var k = 0; k < lineCount; k++)
        {
            if (instances.Any(inst => inst.Line == k)) continue;
            var at = k == 0 ? 0 : instances.FindIndex(inst => inst.Line == k - 1) + 1;
            instances.Insert(at, new Instance(k));
        }
        return instances;

        bool Kept(Instance inst) => inst.Matches.Count > 0 || misheard.Contains(inst);
    }

    /// <summary>
    /// True if a run has MIN_ECHO_WORDS or more matched words, spans less than MAX_ECHO_GAP_MS per word gap, and half
    /// or more of its word gaps collapsed.
    /// </summary>
    private static bool IsEcho(List<Instance> run)
    {
        var times = run.SelectMany(inst => inst.Matches.Select(m => m.Ms)).ToList();
        if (times.Count < MIN_ECHO_WORDS) return false;
        if (times[^1] - times[0] >= MAX_ECHO_GAP_MS * (times.Count - 1)) return false;
        var collapsed = times.Zip(times.Skip(1)).Count(p => p.Second - p.First < COLLAPSED_GAP_MS);
        return 2 * collapsed >= times.Count - 1;
    }

    private static LineTiming[] Times(List<Instance> instances, int[] lineLen, long durationMs)
    {
        var count = instances.Count;
        var pos = new int[count];
        var total = 0;
        for (var i = 0; i < count; i++)
        {
            pos[i] = total;
            total += lineLen[instances[i].Line];
        }

        var lineTime = new long?[count];
        var anchorPoints = new List<(int Index, long Ms)>();
        for (var i = 0; i < count; i++)
        {
            foreach (var (offset, ms) in instances[i].Matches) anchorPoints.Add((pos[i] + offset, ms));
            if (instances[i].Matches.Count > 0) lineTime[i] = instances[i].Matches[0].Ms;
        }

        double rate = total == 0 ? 0 : (double)durationMs / total;
        if (anchorPoints.Count >= 2)
        {
            var (fi, ft) = anchorPoints[0];
            var (la, lt) = anchorPoints[^1];
            if (la > fi && lt > ft) rate = (double)(lt - ft) / (la - fi);
        }

        var matched = Enumerable.Range(0, count).Where(i => lineTime[i] is not null).ToList();
        var result = new long[count];
        for (var i = 0; i < count; i++)
        {
            if (lineTime[i] is { } t)
            {
                result[i] = t;
                continue;
            }
            var before = matched.LastOrDefault(x => x < i, -1);
            var after = matched.FirstOrDefault(x => x > i, -1);
            double guess;
            if (before < 0 && after < 0) guess = rate * pos[i];
            else if (before < 0) guess = lineTime[after]!.Value - rate * (pos[after] - pos[i]);
            else if (after < 0) guess = lineTime[before]!.Value + rate * (pos[i] - pos[before]);
            else
            {
                var span = pos[after] - pos[before];
                var ta = lineTime[before]!.Value;
                var tb = lineTime[after]!.Value;
                guess = span == 0 ? ta : ta + (double)(tb - ta) * (pos[i] - pos[before]) / span;
            }
            result[i] = (long)Math.Round(guess, MidpointRounding.AwayFromZero);
        }

        var timings = new LineTiming[count];
        long floor = 0;
        for (var i = 0; i < count; i++)
        {
            floor = Math.Max(floor, Math.Clamp(result[i], 0, Math.Max(0, durationMs)));
            timings[i] = new LineTiming(instances[i].Line, floor, lineTime[i] is not null);
        }
        return timings;
    }

    private static bool IsMatch(string a, string b) =>
        a == b || (a.Length >= MIN_FUZZY_LENGTH && b.Length >= MIN_FUZZY_LENGTH && WithinOneEdit(a, b));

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
