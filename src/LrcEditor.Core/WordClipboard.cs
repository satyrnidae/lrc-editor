// The clipboard text of copied word times: one entry for each word, as an offset from the line start, then the end
// time.
using System.Globalization;

namespace LrcEditor.Core;

/// <summary>Word times without a text. See WordTimes for the offsets and the end.</summary>
public sealed record CopiedWords(IReadOnlyList<long?> Offsets, long? End = null)
{
    /// <summary>The times for a line with this text, or null if they do not fit it.</summary>
    public WordTimes? For(string text) => WordTimes.Create(text, Offsets, End);
}

public static class WordClipboard
{
    /// <summary>The start of the clipboard text. Other clipboard text is not word times.</summary>
    public const string MARKER = "lrc-editor-words:";

    /// <summary>The entry of a word without its own time.</summary>
    private const string NO_TIME = "-";

    /// <summary>In front of the end time of the line.</summary>
    private const char END_MARK = ';';

    /// <summary>
    /// The marker, then one entry for each word, separated by commas. The end time comes last, if the line has one.
    /// </summary>
    public static string Format(WordTimes words) =>
        MARKER + string.Join(",", words.Offsets.Select(o => o is { } ms ? Number(ms) : NO_TIME))
               + (words.End is { } end ? END_MARK + Number(end) : "");

    /// <summary>
    /// Reads text from Format. Returns null for other text. WordTimes.Create checks if the entries fit a line.
    /// </summary>
    public static CopiedWords? Parse(string? text)
    {
        var trimmed = text?.Trim();
        if (trimmed is null || !trimmed.StartsWith(MARKER, StringComparison.Ordinal)) return null;
        var sections = trimmed[MARKER.Length..].Split(END_MARK);
        long? end = null;
        if (sections.Length > 2) return null;
        if (sections.Length == 2)
        {
            if (!TryNumber(sections[1], out var ms)) return null;
            end = ms;
        }
        var offsets = new List<long?>();
        foreach (var part in sections[0].Split(','))
        {
            if (part == NO_TIME) offsets.Add(null);
            else if (TryNumber(part, out var ms)) offsets.Add(ms);
            else return null;
        }
        return new CopiedWords(offsets, end);
    }

    private static string Number(long ms) => ms.ToString(CultureInfo.InvariantCulture);

    private static bool TryNumber(string text, out long ms) =>
        long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ms);
}
