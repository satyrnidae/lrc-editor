// Text rules for plain (unsynced) lyrics: one lyric line per non-blank row, section labels skipped.
using System.Text.RegularExpressions;

namespace LrcEditor.Core;

public static partial class LyricText
{
    /// <summary>True if any row starts with an LRC timestamp such as [01:23.45].</summary>
    public static bool HasTimestamps(string text) => TimestampRow().IsMatch(Normalize(text));

    /// <summary>
    /// Trimmed non-blank rows. A row that is only a bracketed label, such as [Chorus] or an LRC header tag, is skipped.
    /// </summary>
    public static IReadOnlyList<string> Lines(string text) =>
    [
        ..Normalize(text).Split('\n').Select(r => r.Trim()).Where(r => r.Length > 0 && !LabelRow().IsMatch(r)),
    ];

    /// <summary>
    /// Every trimmed row, blank and label rows included, without a final empty row. "Keep times" compares this count
    /// with the table, because the dialog shows one row per table line.
    /// </summary>
    public static IReadOnlyList<string> Rows(string text)
    {
        var rows = Normalize(text).Split('\n').Select(r => r.Trim()).ToList();
        if (rows[^1].Length == 0) rows.RemoveAt(rows.Count - 1);
        return rows;
    }


    /// <summary>Converts CR LF and a lone CR (common in ID3 lyrics) to LF.</summary>
    public static string Normalize(string text) => text.ReplaceLineEndings("\n");

    public static string ToText(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines);

    [GeneratedRegex(@"^\s*\[\d+:\d{2}(\.\d{1,3})?\]", RegexOptions.Multiline)]
    private static partial Regex TimestampRow();

    [GeneratedRegex(@"^\[[^\]]*\]$")]
    private static partial Regex LabelRow();
}
