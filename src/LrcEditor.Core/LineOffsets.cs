// The time offsets of a group of lines from its first line, and their clipboard text.
using System.Globalization;

namespace LrcEditor.Core;

public static class LineOffsets
{
    /// <summary>The start of the clipboard text. Other clipboard text is not offsets.</summary>
    public const string MARKER = "lrc-editor-offsets:";

    /// <summary>Each time minus the first time. The times are in line order, so the offsets do not go down.</summary>
    public static long[] FromTimes(IReadOnlyList<long> times) =>
        times.Count == 0 ? [] : [.. times.Select(t => t - times[0])];

    /// <summary>The marker, then the offsets in milliseconds, separated by commas.</summary>
    public static string Format(IReadOnlyList<long> offsets) =>
        MARKER + string.Join(",", offsets.Select(o => o.ToString(CultureInfo.InvariantCulture)));

    /// <summary>
    /// Reads text from Format. The text must have at least one offset, start at 0, and never go down. Other text
    /// returns false.
    /// </summary>
    public static bool TryParse(string? text, out long[] offsets)
    {
        offsets = [];
        var trimmed = text?.Trim();
        if (trimmed is null || !trimmed.StartsWith(MARKER, StringComparison.Ordinal)) return false;
        var parts = trimmed[MARKER.Length..].Split(',');
        var values = new long[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!long.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i])) return false;
            if (i == 0 ? values[i] != 0 : values[i] < values[i - 1]) return false;
        }
        offsets = values;
        return true;
    }
}
