// Reads and writes line-level .lrc text. Header tags are kept; [offset:] is stored but not applied.
using System.Text;

namespace LrcEditor.Core;

public static class LrcFormat
{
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
                var lyric = line[pos..].Trim();
                foreach (var t in times) doc.Add(t, lyric);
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
    /// Lines with the same trimmed text become one line with all their timestamps, in order of first timestamp.
    /// </summary>
    public static string Write(LyricDocument doc, IReadOnlyDictionary<string, string>? songTags = null)
    {
        var sb = new StringBuilder();
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in (songTags ?? new Dictionary<string, string>()).Concat(doc.Tags))
        {
            if (!written.Add(key)) continue;
            sb.Append('[').Append(key).Append(':').Append(value).Append("]\n");
        }

        // Lines are already in time order, so each group's first entry fixes its output position.
        var groups = doc.Lines.GroupBy(l => l.Text.Trim(), StringComparer.Ordinal);
        foreach (var group in groups)
        {
            foreach (var line in group) sb.Append('[').Append(TimeFormat.Format(line.TimeMs)).Append(']');
            sb.Append(group.Key).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Reads a file. A UTF-8 or UTF-16 BOM is detected; otherwise UTF-8 is assumed.</summary>
    public static LyricDocument ReadFile(string path) => Parse(File.ReadAllText(path));

    /// <summary>Writes UTF-8 without BOM.</summary>
    public static void WriteFile(string path, LyricDocument doc, IReadOnlyDictionary<string, string>? songTags = null) =>
        File.WriteAllText(path, Write(doc, songTags), UTF8_NO_BOM);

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
