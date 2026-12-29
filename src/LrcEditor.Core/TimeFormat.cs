// Formats milliseconds as LRC mm:ss.xx or as exact mm:ss.fff, and parses mm:ss[.f{1,3}] text back to milliseconds.
using System.Globalization;
using System.Text.RegularExpressions;

namespace LrcEditor.Core;

public static partial class TimeFormat
{
    [GeneratedRegex("^([0-9]+):([0-9]{1,2})(?:[.]([0-9]{1,3}))?$")]
    private static partial Regex Pattern();

    /// <summary>Formats as mm:ss.xx, rounding half up to the nearest centisecond. Minutes may exceed 99.</summary>
    public static string Format(long ms)
    {
        if (ms < 0) ms = 0;
        var cs = (ms + 5) / 10;
        var minutes = cs / 6000;
        var seconds = cs / 100 % 60;
        var hundredths = cs % 100;
        return string.Create(CultureInfo.InvariantCulture, $"{minutes:00}:{seconds:00}.{hundredths:00}");
    }

    /// <summary>Formats as mm:ss.fff without rounding, for the time display and the clipboard.</summary>
    public static string FormatExact(long ms)
    {
        if (ms < 0) ms = 0;
        return string.Create(CultureInfo.InvariantCulture, $"{ms / 60000:00}:{ms / 1000 % 60:00}.{ms % 1000:000}");
    }

    public static bool TryParse(string text, out long ms)
    {
        ms = 0;
        var m = Pattern().Match(text.Trim());
        if (!m.Success) return false;
        if (!long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
            return false;
        var seconds = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        if (seconds >= 60) return false;
        var fraction = m.Groups[3].Success ? int.Parse(m.Groups[3].Value.PadRight(3, '0'), CultureInfo.InvariantCulture) : 0;
        ms = minutes * 60_000 + seconds * 1000L + fraction;
        return true;
    }
}
