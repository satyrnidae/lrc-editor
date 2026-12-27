// The clipboard text of copied lyric lines: one LRC line per lyric line, with millisecond times.
using System.Globalization;

namespace LrcEditor.Core;

public static class LineClipboard
{
    /// <summary>Each line as [mm:ss.fff]text, joined with CRLF, so that other programs read it as LRC text.</summary>
    public static string Format(IEnumerable<LyricLine> lines) =>
        string.Join("\r\n", lines.Select(l => $"[{Time(l.TimeMs)}]{l.Text}"));

    /// <summary>
    /// Reads copied lines. Each time becomes its offset from the first time. Text with no timestamps gives one line
    /// per non-empty text line, all at offset 0, in order. Returns null for text with no lines and for copied
    /// offsets.
    /// </summary>
    public static IReadOnlyList<LyricLine>? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.TrimStart().StartsWith(LineOffsets.MARKER, StringComparison.Ordinal))
            return null;
        var timed = LrcFormat.Parse(text).Lines;
        if (timed.Count > 0)
        {
            var first = timed[0].TimeMs;
            return [.. timed.Select(l => l with { TimeMs = l.TimeMs - first })];
        }
        List<LyricLine> plain = [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)
            .Select(l => new LyricLine(0, l))];
        return plain.Count == 0 ? null : plain;
    }

    private static string Time(long ms) =>
        string.Create(CultureInfo.InvariantCulture, $"{ms / 60000:00}:{ms / 1000 % 60:00}.{ms % 1000:000}");
}
