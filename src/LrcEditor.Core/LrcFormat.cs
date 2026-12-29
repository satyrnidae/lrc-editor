// Reads and writes .lrc text. A line with word times has a <mm:ss.xx> mark in front of each timed word, and one
// behind the last word for an end time (the enhanced LRC format). Header tags are kept; [offset:] is stored but not
// applied.
using System.Text;
using System.Text.RegularExpressions;

namespace LrcEditor.Core;

public static partial class LrcFormat
{
    [GeneratedRegex("<([0-9]+:[0-9]{2}(?:[.][0-9]{1,3})?)>")]
    private static partial Regex WordMark();

    private static readonly UTF8Encoding UTF8_NO_BOM = new(false);

    public static LyricDocument Parse(string text)
    {
        var doc = new LyricDocument();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0) continue;

            var times = new List<long>();
            var pos = 0;
            while (pos < line.Length && line[pos] == '[')
            {
                var close = line.IndexOf(']', pos);
                if (close < 0 || !TimeFormat.TryParse(line[(pos + 1)..close], out var ms)) break;
                times.Add(ms);
                pos = close + 1;
            }

            if (times.Count > 0)
            {
                // With several times, the word marks belong to the first one. The copies have the same offsets.
                var lyric = ParseText(line[pos..], times[0]);
                foreach (var t in times) doc.Add(lyric with { TimeMs = t });
            }
            else if (TryParseTag(line, out var key, out var value))
            {
                doc.Tags[key] = value;
            }
        }
        return doc;
    }

    /// <summary>
    /// Writes ID tags, then lyric lines. Song tags come first and replace project tags with the same key.
    /// Lines with the same trimmed text become one line with all their timestamps, in order of first timestamp. A line
    /// with word times stays on its own, because its marks fit only its own time. If wordTimes is false, the text has
    /// no word marks. Times have centiseconds, or milliseconds if milliseconds is true (.elrc).
    /// </summary>
    public static string Write(LyricDocument doc, IReadOnlyDictionary<string, string>? songTags = null,
        bool wordTimes = true, bool milliseconds = false)
    {
        Func<long, string> format = milliseconds ? TimeFormat.FormatExact : TimeFormat.Format;
        var sb = new StringBuilder();
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in (songTags ?? new Dictionary<string, string>()).Concat(doc.Tags))
        {
            if (!written.Add(key)) continue;
            sb.Append('[').Append(key).Append(':').Append(value).Append("]\n");
        }

        // Lines are already in time order, so each group's first entry fixes its output position.
        var groups = doc.Lines.Select((l, i) => (Line: wordTimes ? l : l with { Words = null }, Index: i))
            .GroupBy(l => (Text: TextWithMarks(l.Line, format), Alone: l.Line.Words is null ? -1 : l.Index));
        foreach (var group in groups)
        {
            foreach (var (line, _) in group) sb.Append('[').Append(format(line.TimeMs)).Append(']');
            sb.Append(group.Key.Text).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// The trimmed text of a line, with a mark in front of each timed word if it has word times. A mark at the end is
    /// the end time.
    /// </summary>
    public static string TextWithMarks(LyricLine line, Func<long, string> format) =>
        line.Words is null
            ? line.Text.Trim()
            : string.Concat(WordTimes.Parts(line with { Text = line.Text.Trim() })
                .Select(p => $"<{format(p.Ms)}>{p.Text}"));

    /// <summary>Takes the word marks out of a text. Text in other angle brackets stays.</summary>
    private static LyricLine ParseText(string text, long lineMs)
    {
        var clean = new StringBuilder();
        var marks = new List<(int Position, long Ms)>();
        var from = 0;
        foreach (Match match in WordMark().Matches(text))
        {
            if (!TimeFormat.TryParse(match.Groups[1].Value, out var ms)) continue;
            Append(text[from..match.Index]);
            marks.Add((clean.Length, ms));
            from = match.Index + match.Length;
        }
        if (marks.Count == 0) return new LyricLine(lineMs, text.Trim());
        Append(text[from..]);
        var result = clean.ToString().TrimEnd();
        return new LyricLine(lineMs, result, WordTimes.FromMarks(result, lineMs, marks));

        // A mark can have a space on both sides. One of them goes away with the mark.
        void Append(string part)
        {
            if (clean.Length == 0 || char.IsWhiteSpace(clean[^1])) part = part.TrimStart();
            clean.Append(part);
        }
    }

    /// <summary>Reads a file. A UTF-8 or UTF-16 BOM is detected; otherwise UTF-8 is assumed.</summary>
    public static LyricDocument ReadFile(string path) => Parse(File.ReadAllText(path));

    /// <summary>Writes UTF-8 without BOM.</summary>
    public static void WriteFile(string path, LyricDocument doc, IReadOnlyDictionary<string, string>? songTags = null,
        bool wordTimes = true, bool milliseconds = false) =>
        File.WriteAllText(path, Write(doc, songTags, wordTimes, milliseconds), UTF8_NO_BOM);

    private static bool TryParseTag(string line, out string key, out string value)
    {
        key = value = "";
        if (line.Length < 4 || line[0] != '[' || line[^1] != ']') return false;
        var colon = line.IndexOf(':');
        if (colon < 2) return false;
        var name = line[1..colon];
        if (!name.All(char.IsAsciiLetter)) return false;
        key = name.ToLowerInvariant();
        value = line[(colon + 1)..^1];
        return true;
    }
}
