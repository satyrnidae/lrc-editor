// Builds lines from the entries of an ID3 synced lyrics frame. An entry can be a line, a word or a syllable. A newline
// in the text starts a new line.
using System.Text;

namespace LrcEditor.Core;

public static class SyncedText
{
    /// <summary>
    /// The lines of the entries. Without any newline, each entry is a line. A line has the time of its first text. An
    /// entry that starts at a later word gives that word its time. An entry without text or newline after the last word
    /// gives the line its end time. A blank line stays only if an entry holds nothing but
    /// a newline for it.
    /// </summary>
    public static IReadOnlyList<LyricLine> Lines(IEnumerable<LyricLine> entries)
    {
        var parts = entries.Select(e => e with { Text = LyricText.Normalize(e.Text) }).ToList();
        if (!parts.Any(p => p.Text.Contains('\n'))) return [.. parts.Select(p => p with { Text = p.Text.Trim() })];

        var lines = new List<LyricLine>();
        var text = new StringBuilder();
        var marks = new List<(int Position, long Ms)>();
        var time = 0L;
        // False for the empty rest after a newline at the end of an entry with text.
        var keepsBlank = false;
        for (var i = 0; i < parts.Count; i++)
        {
            var rows = parts[i].Text.Split('\n');
            for (var row = 0; row < rows.Length; row++)
            {
                if (row > 0)
                {
                    EndLine();
                    keepsBlank = string.IsNullOrWhiteSpace(parts[i].Text);
                    time = parts[i].TimeMs;
                }
                if (string.IsNullOrWhiteSpace(text.ToString()) && !string.IsNullOrWhiteSpace(rows[row]))
                    time = parts[i].TimeMs;
                // The spaces in front of the first word go away at the end of the line.
                var piece = text.Length == 0 ? rows[row].TrimStart() : rows[row];
                // The newline of an entry starts the next line. Its time does not end the line before it.
                if (rows.Length == 1 || !string.IsNullOrWhiteSpace(piece))
                    marks.Add((text.Length + piece.Length - piece.TrimStart().Length, parts[i].TimeMs));
                text.Append(piece);
            }
        }
        EndLine();
        return lines;

        void EndLine()
        {
            var line = text.ToString().Trim();
            if (line.Length > 0 || keepsBlank)
                lines.Add(new LyricLine(time, line, WordTimes.FromMarks(line, time, marks)));
            text.Clear();
            marks.Clear();
        }
    }
}
