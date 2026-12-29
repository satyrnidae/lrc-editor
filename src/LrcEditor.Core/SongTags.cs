// Reads LRC ID tags (ti, ar, al, au, length) from a song file's metadata with TagLib#. An enhanced LRC file (.elrc) has
// more tags: la, genre, year, bpm, key and mood. Each export also names the app (re) and its version (ve).
using System.Globalization;

namespace LrcEditor.Core;

public static class SongTags
{
    /// <summary>
    /// Returns tags in the order ti, ar, al, au, length. Empty fields are left out.
    /// An unreadable file gives an empty result. If enhanced is true, genre, year, bpm, key and mood follow.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Read(string songPath, bool enhanced = false)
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
            if (enhanced)
            {
                AddIfPresent(result, "genre", Join(tag.Genres));
                if (tag.Year > 0) result["year"] = tag.Year.ToString(CultureInfo.InvariantCulture);
                if (tag.BeatsPerMinute > 0) result["bpm"] = tag.BeatsPerMinute.ToString(CultureInfo.InvariantCulture);
                AddIfPresent(result, "key", tag.InitialKey);
                AddIfPresent(result, "mood", Mood(file));
            }
        }
        catch (Exception ex) when (ex is TagLib.CorruptFileException or TagLib.UnsupportedFormatException
                                       or IOException or UnauthorizedAccessException)
        {
            result.Clear();
        }
        return result;
    }

    /// <summary>
    /// The tags for an .lrc file: those of the song file, then the name and the version of the app (re, ve). songPath
    /// is null if no song is open.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ForLrc(string? songPath) =>
        WithEditor(songPath is null ? [] : new(Read(songPath), StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The tags for an .elrc file: those for an .lrc file and the enhanced ones. The tempo of the beat grid replaces
    /// the bpm of the song, unless the grid has several tempos. The language is a guess from the text, so an la tag of
    /// the document goes before it.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ForEnhancedLrc(string? songPath, LyricDocument doc,
        TempoMap? grid)
    {
        var result = songPath is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(Read(songPath, true), StringComparer.OrdinalIgnoreCase);
        if (grid is { Sections: [var only] })
            result["bpm"] = only.Bpm.ToString("0.##", CultureInfo.InvariantCulture);
        var language = LyricLanguage.Guess([.. doc.Lines.Select(l => l.Text)]);
        if (language != LyricLanguage.AUTO && !doc.Tags.ContainsKey("la")) result["la"] = language;
        return WithEditor(result);
    }

    private static Dictionary<string, string> WithEditor(Dictionary<string, string> tags)
    {
        tags["re"] = AppInfo.NAME;
        if (typeof(SongTags).Assembly.GetName().Version is { } version) tags["ve"] = version.ToString(3);
        return tags;
    }

    /// <summary>
    /// TagLib# has no property for the mood. ID3v2.4 has the TMOO frame, and Vorbis comments use MOOD.
    /// </summary>
    private static string? Mood(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
            return Join(TagLib.Id3v2.TextInformationFrame.Get(id3, "TMOO", false)?.Text);
        return file.GetTag(TagLib.TagTypes.Xiph) is TagLib.Ogg.XiphComment comment
            ? Join(comment.GetField("MOOD"))
            : null;
    }

    /// <summary>
    /// Returns the lyrics of the tags, or null if there are none or the file cannot be read. Synced lyrics come first,
    /// as LRC text.
    /// </summary>
    public static string? ReadLyrics(string songPath)
    {
        try
        {
            using var file = TagLib.File.Create(songPath);
            return LyricTagWriter.ReadAny(file);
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
