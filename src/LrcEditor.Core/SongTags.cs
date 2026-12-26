// Reads LRC ID tags (ti, ar, al, au, length) from a song file's metadata with TagLib#.
using System.Globalization;

namespace LrcEditor.Core;

public static class SongTags
{
    /// <summary>
    /// Returns tags in the order ti, ar, al, au, length. Empty fields are left out.
    /// An unreadable file gives an empty result.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Read(string songPath)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var file = TagLib.File.Create(songPath);
            var tag = file.Tag;
            AddIfPresent(result, "ti", tag.Title);
            AddIfPresent(result, "ar", Join(tag.Performers));
            AddIfPresent(result, "al", tag.Album);
            AddIfPresent(result, "au", Join(tag.Composers));
            var duration = file.Properties?.Duration ?? TimeSpan.Zero;
            if (duration > TimeSpan.Zero)
            {
                var seconds = (long)duration.TotalSeconds;
                result["length"] = string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:00}:{seconds % 60:00}");
            }
        }
        catch (Exception ex) when (ex is TagLib.CorruptFileException or TagLib.UnsupportedFormatException
                                       or IOException or UnauthorizedAccessException)
        {
            result.Clear();
        }
        return result;
    }

    /// <summary>Returns the unsynced lyrics tag text, or null when it is empty or the file cannot be read.</summary>
    public static string? ReadLyrics(string songPath)
    {
        try
        {
            using var file = TagLib.File.Create(songPath);
            var lyrics = file.Tag.Lyrics;
            return string.IsNullOrWhiteSpace(lyrics) ? null : LyricText.Normalize(lyrics);
        }
        catch (Exception ex) when (ex is TagLib.CorruptFileException or TagLib.UnsupportedFormatException
                                       or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Join(string[]? names) =>
        string.Join(", ", (names ?? []).Select(n => n.Trim()).Where(n => n.Length > 0));

    private static void AddIfPresent(Dictionary<string, string> tags, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) tags[key] = value.Trim();
    }
}
