// Writes the lyrics into the tags of the song file. ID3v2 (.mp3, .wav, .aiff) has a frame for each kind: SYLT for
// synced and USLT for unsynced lyrics. The Vorbis comment specification (.flac, .ogg, .opus) defines no lyrics field,
// so the names are the usual ones: LYRICS holds LRC text, and UNSYNCEDLYRICS holds plain text.
using System.Security.Cryptography;
using System.Text;
using TagLib.Id3v2;
using TagLib.Ogg;
using File = System.IO.File;

namespace LrcEditor.Core;

public enum LyricTagKind
{
    Synced,
    Unsynced,
}

public static class LyricTagWriter
{
    public const string SYNCED_FIELD = "LYRICS";
    public const string UNSYNCED_FIELD = "UNSYNCEDLYRICS";

    /// <summary>The ID3v2 language code for an unknown language.</summary>
    private const string UNKNOWN_LANGUAGE = "XXX";

    /// <summary>TagLib# adds these tags to .mp3 and .wav files. A file without them must not get them.</summary>
    private const TagLib.TagTypes EXTRA_TAGS =
        TagLib.TagTypes.Id3v1 | TagLib.TagTypes.DivX | TagLib.TagTypes.MovieId | TagLib.TagTypes.RiffInfo;

    private const int ERROR_SHARING_VIOLATION = unchecked((int)0x80070020);

    private static readonly string[] EXTENSIONS =
        [".mp3", ".wav", ".aif", ".aiff", ".flac", ".ogg", ".opus"];

    /// <summary>True if the file type has ID3v2 tags or Vorbis comments.</summary>
    public static bool Supports(string songPath) =>
        EXTENSIONS.Contains(Path.GetExtension(songPath), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The lines for the synced tag, in time order. ID3v2 has no place for the LRC "offset" tag, so the times include
    /// it. A positive offset makes the lines earlier.
    /// </summary>
    public static IReadOnlyList<LyricLine> SyncedLines(LyricDocument document)
    {
        var offset = 0L;
        if (document.Tags.TryGetValue("offset", out var offsetText))
            long.TryParse(offsetText.Trim(), out offset);
        return [.. document.Lines.Select(Shifted)];

        LyricLine Shifted(LyricLine line)
        {
            var time = Math.Max(0, line.TimeMs - offset);
            var text = line.Text.Trim();
            // The words keep their song times, also if the line start stops at 0.
            var marks = WordTimes.Parts(line with { Text = text });
            var position = 0;
            return new LyricLine(time, text, line.Words is null ? null : WordTimes.FromMarks(text, time,
                [.. marks.Select(m => ((position += m.Text.Length) - m.Text.Length, m.Ms - offset))]));
        }
    }

    /// <summary>True if the file already has lyrics that a write of this kind replaces.</summary>
    /// <exception cref="IOException">The file or its tags cannot be read.</exception>
    public static bool HasLyrics(string songPath, LyricTagKind kind) => Guard(songPath, () =>
    {
        using var file = OpenTags(songPath, songPath);
        return Read(file, kind) is not null;
    });

    /// <summary>
    /// Writes the lyrics tag of one kind. The other kind and all other tags stay. The write goes to a copy next to the
    /// song. The copy replaces the song only if its audio data and its other tags are the same as before, so a failure
    /// leaves the song as it was.
    /// </summary>
    /// <exception cref="IOException">
    /// The write failed, or another reader holds the file. The song has no change.
    /// </exception>
    public static void Write(string songPath, LyricTagKind kind, IReadOnlyList<LyricLine> lines) => Guard(songPath, () =>
    {
        if (!Supports(songPath)) throw new IOException("This file type has no ID3 tags or Vorbis comments.");
        // The name has no audio extension, so that a library scan does not take the copy for a song.
        var folder = Path.GetDirectoryName(Path.GetFullPath(songPath))!;
        var copy = Path.Combine(folder, $".{Guid.NewGuid():N}.lrceditor.tmp");
        try
        {
            File.Copy(songPath, copy);
            if (File.GetAttributes(copy).HasFlag(FileAttributes.ReadOnly))
                throw new UnauthorizedAccessException("The song file is read-only.");
            string expected;
            using (var file = OpenTags(copy, songPath))
            {
                file.RemoveTags(EXTRA_TAGS & ~file.TagTypesOnDisk);
                expected = Apply(file, kind, lines);
                file.Save();
            }
            Verify(songPath, copy, kind, expected);
            File.Replace(copy, songPath, null);
        }
        finally
        {
            if (File.Exists(copy))
            {
                File.SetAttributes(copy, FileAttributes.Normal);
                File.Delete(copy);
            }
        }
        return true;
    });

    /// <summary>
    /// The lyrics of a file: synced lyrics as LRC text if there are any, else the unsynced text, else null.
    /// </summary>
    internal static string? ReadAny(TagLib.File file)
    {
        if (Read(file, LyricTagKind.Synced) is { } synced) return synced;
        // Other programs use other places for synced lyrics, and many put LRC text into the places for plain text.
        var texts = OtherTexts(file).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => LyricText.Normalize(t!))
            .ToList();
        return texts.FirstOrDefault(LyricText.HasTimestamps) ?? Read(file, LyricTagKind.Unsynced)
            ?? texts.FirstOrDefault();
    }

    /// <summary>All other lyrics texts of the file, also the empty ones.</summary>
    private static IEnumerable<string?> OtherTexts(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2) is Tag tag)
        {
            foreach (var frame in tag.GetFrames<SynchronisedLyricsFrame>()
                         .Where(f => f.Type is SynchedTextType.TextTranscription or SynchedTextType.Other))
                yield return FrameText(file, frame);
            foreach (var frame in tag.GetFrames<UnsynchronisedLyricsFrame>()) yield return frame.Text;
            foreach (var frame in tag.GetFrames<UserTextInformationFrame>()
                         .Where(f => f.Description?.Contains("lyrics", StringComparison.OrdinalIgnoreCase) == true))
                yield return string.Join('\n', frame.Text);
        }
        if (file.GetTag(TagLib.TagTypes.Xiph) is XiphComment comment)
        {
            foreach (var name in new[] { "SYNCEDLYRICS", SYNCED_FIELD, UNSYNCED_FIELD })
                foreach (var text in comment.GetField(name))
                    yield return text;
        }
        yield return file.Tag.Lyrics;
    }

    /// <summary>The LRC text of a synced frame, or null if the unit of its times is not known.</summary>
    private static string? FrameText(TagLib.File file, SynchronisedLyricsFrame? frame)
    {
        var unit = frame?.Format switch
        {
            TimestampFormat.AbsoluteMilliseconds => 1,
            TimestampFormat.AbsoluteMpegFrames => MpegFrameMs(file),
            _ => null,
        };
        return unit is { } ms
            ? ToLrc(SyncedText.Lines(frame!.Text.Select(t => new LyricLine((long)Math.Round(t.Time * ms), t.Text))))
            : null;
    }

    /// <summary>The length of one MPEG audio frame in ms, or null if the file has no MPEG audio.</summary>
    private static double? MpegFrameMs(TagLib.File file)
    {
        if (file.Properties?.Codecs.OfType<TagLib.Mpeg.AudioHeader>().Cast<TagLib.Mpeg.AudioHeader?>()
                .FirstOrDefault() is not { AudioSampleRate: > 0 } header) return null;
        // The samples in one frame, from the MPEG audio specification. Layer III has half of them in MPEG 2 and 2.5.
        var samples = header.AudioLayer switch
        {
            1 => 384,
            3 when header.Version != TagLib.Mpeg.Version.Version1 => 576,
            _ => 1152,
        };
        return samples * 1000.0 / header.AudioSampleRate;
    }

    private static string? Read(TagLib.File file, LyricTagKind kind)
    {
        string? text;
        if (file.GetTag(TagLib.TagTypes.Xiph) is XiphComment comment)
        {
            var main = comment.GetFirstField(SYNCED_FIELD);
            // Many programs put plain text into LYRICS. That text counts as unsynced lyrics.
            var synced = main is not null && LyricText.HasTimestamps(main);
            text = kind == LyricTagKind.Synced ? synced ? main : null
                : comment.GetFirstField(UNSYNCED_FIELD) ?? (synced ? null : main);
        }
        else if (file.GetTag(TagLib.TagTypes.Id3v2) is Tag tag)
        {
            text = kind == LyricTagKind.Unsynced ? PlainFrame(tag)?.Text
                : FrameText(file, SyncedFrame(tag));
        }
        else
        {
            return null;
        }
        return string.IsNullOrWhiteSpace(text) ? null : LyricText.Normalize(text);
    }

    /// <summary>Changes the tag in memory. Returns the text that a read of the saved file must give.</summary>
    private static string Apply(TagLib.File file, LyricTagKind kind, IReadOnlyList<LyricLine> lines)
    {
        var plain = string.Join('\n', lines.Select(l => l.Text.Trim()));
        if (file.GetTag(TagLib.TagTypes.Xiph, true) is XiphComment comment)
        {
            if (kind == LyricTagKind.Synced)
            {
                comment.SetField(SYNCED_FIELD, ToLrc(lines));
            }
            else
            {
                // Plain text in LYRICS is an older version of the same lyrics.
                if (comment.GetFirstField(SYNCED_FIELD) is { } old && !LyricText.HasTimestamps(old))
                    comment.RemoveField(SYNCED_FIELD);
                comment.SetField(UNSYNCED_FIELD, plain);
            }
        }
        else if (file.GetTag(TagLib.TagTypes.Id3v2, true) is Tag tag)
        {
            if (kind == LyricTagKind.Synced)
            {
                var frame = SyncedFrame(tag);
                if (frame is null)
                {
                    frame = new SynchronisedLyricsFrame("", UNKNOWN_LANGUAGE, SynchedTextType.Lyrics,
                        TagLib.StringType.UTF8);
                    tag.AddFrame(frame);
                }
                frame.TextEncoding = TagLib.StringType.UTF8;
                frame.Format = TimestampFormat.AbsoluteMilliseconds;
                // The specification puts the newline in front of the text that starts a new line. A single line with
                // word times also gets it. Without any newline, each word would be a line. A blank first line gets it,
                // because a read drops an entry without text there. An end time is an entry without text.
                var first = lines is [{ Words: not null }] || lines is [{ Text: var text }, ..]
                    && string.IsNullOrWhiteSpace(text);
                SynchedText[] entries = [.. lines.SelectMany((l, i) => WordTimes.Parts(l with { Text = l.Text.Trim() })
                    .Select((p, part) => new SynchedText(p.Ms, (part == 0 && (i > 0 || first) ? "\n" : "") + p.Text)))];
                // TagLib# does not read a last entry without text.
                if (entries is [.., { Text: "" } last]) entries[^1] = new SynchedText(last.Time, " ");
                frame.Text = entries;
            }
            else
            {
                var frame = PlainFrame(tag);
                if (frame is null)
                {
                    frame = new UnsynchronisedLyricsFrame("", UNKNOWN_LANGUAGE, TagLib.StringType.UTF8);
                    tag.AddFrame(frame);
                }
                frame.TextEncoding = TagLib.StringType.UTF8;
                frame.Text = plain;
            }
        }
        else
        {
            throw new IOException("This file has no ID3 tags or Vorbis comments.");
        }
        return kind == LyricTagKind.Synced ? ToLrc(lines) : plain;
    }

    // A file can have frames in several languages. The first one is the one that this app shows and replaces.
    private static UnsynchronisedLyricsFrame? PlainFrame(Tag tag) =>
        tag.GetFrames<UnsynchronisedLyricsFrame>().FirstOrDefault();

    private static SynchronisedLyricsFrame? SyncedFrame(Tag tag) =>
        tag.GetFrames<SynchronisedLyricsFrame>().FirstOrDefault(f => f.Type == SynchedTextType.Lyrics);

    private static string ToLrc(IEnumerable<LyricLine> lines) =>
        string.Join('\n', lines.Select(l =>
            $"[{TimeFormat.Format(l.TimeMs)}]{LrcFormat.TextWithMarks(l, TimeFormat.Format)}"));

    /// <summary>Compares the changed copy with the song: the new lyrics, the audio data and the other tags.</summary>
    private static void Verify(string songPath, string copy, LyricTagKind kind, string expected)
    {
        using (var before = OpenTags(songPath, songPath))
        using (var after = OpenTags(copy, songPath))
        {
            var written = Read(after, kind);
            if ((written ?? "") != LyricText.Normalize(expected).Trim('\n') && (written ?? "") != expected)
                throw new IOException("The lyrics in the new file are not the same as the lyrics in the table.");
            if (!OtherTags(before).SequenceEqual(OtherTags(after)))
                throw new IOException("The other tags would change.");
        }
        if (!AudioHash(songPath, songPath).AsSpan().SequenceEqual(AudioHash(copy, songPath)))
            throw new IOException("The audio data would change.");
    }

    private static IEnumerable<string> OtherTags(TagLib.File file)
    {
        var tag = file.Tag;
        string?[] values =
        [
            tag.Title, tag.Album, string.Join('\0', tag.Performers), string.Join('\0', tag.AlbumArtists),
            string.Join('\0', tag.Composers), string.Join('\0', tag.Genres), tag.Comment, tag.Copyright, tag.Conductor,
            tag.Grouping, tag.MusicBrainzTrackId, tag.MusicBrainzReleaseId, tag.ISRC, $"{tag.Year}",
            $"{tag.Track}/{tag.TrackCount}", $"{tag.Disc}/{tag.DiscCount}", $"{tag.BeatsPerMinute}",
            $"{tag.ReplayGainTrackGain}", $"{tag.ReplayGainAlbumGain}",
        ];
        return values.Select(v => v ?? "")
            .Concat(tag.Pictures.Select(p => $"{p.Type} {Convert.ToHexString(SHA256.HashData(p.Data.Data))}"));
    }

    private static byte[] AudioHash(string path, string songPath)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        switch (Path.GetExtension(songPath).ToLowerInvariant())
        {
            case ".ogg" or ".opus":
                HashOggPackets(stream, hash);
                break;
            case ".wav" or ".aif" or ".aiff":
                HashChunks(stream, hash);
                break;
            case ".flac":
                HashFlac(stream, hash);
                break;
            default:
                using (var file = OpenTags(path, songPath))
                {
                    var length = file.InvariantEndPosition - file.InvariantStartPosition;
                    if (length <= 0) throw new IOException("The audio data was not found.");
                    stream.Position = file.InvariantStartPosition;
                    HashBytes(stream, hash, length);
                }
                break;
        }
        return hash.GetHashAndReset();
    }

    /// <summary>
    /// Hashes the packets of an Ogg file, except for the second one, which holds the comments. A longer comment moves
    /// the pages and changes their headers, but not the packets.
    /// </summary>
    private static void HashOggPackets(Stream stream, IncrementalHash hash)
    {
        const int PAGE_HEADER = 27;
        const int COMMENT_PACKET = 1;
        const int FULL_SEGMENT = 255;
        var header = new byte[PAGE_HEADER];
        var packet = 0;
        while (stream.Position < stream.Length)
        {
            stream.ReadExactly(header);
            if (!header.AsSpan(0, 4).SequenceEqual("OggS"u8)) throw new IOException("The Ogg data is not valid.");
            var segments = new byte[header[^1]];
            stream.ReadExactly(segments);
            var data = new byte[segments.Sum(s => s)];
            stream.ReadExactly(data);
            var position = 0;
            foreach (var size in segments)
            {
                if (packet != COMMENT_PACKET) hash.AppendData(data, position, size);
                position += size;
                if (size == FULL_SEGMENT) continue;
                hash.AppendData(BitConverter.GetBytes(packet));
                packet++;
            }
        }
        if (packet <= COMMENT_PACKET) throw new IOException("The audio data was not found.");
    }

    /// <summary>
    /// Hashes a FLAC file from the first frame to the end, and the metadata blocks that no tag write may change, such
    /// as the stream info, the seek table and the cue sheet.
    /// </summary>
    private static void HashFlac(Stream stream, IncrementalHash hash)
    {
        const int PADDING = 1;
        const int COMMENT = 4;
        const int PICTURE = 6;
        const int LAST_BLOCK = 0x80;
        var header = new byte[10];
        stream.ReadExactly(header);
        // Some programs put an ID3v2 tag in front. Each byte of its size has 7 bits.
        var start = header.AsSpan(0, 3).SequenceEqual("ID3"u8)
            ? 10 + (header[6] << 21 | header[7] << 14 | header[8] << 7 | header[9])
            : 0;
        stream.Position = start;
        stream.ReadExactly(header, 0, 4);
        if (!header.AsSpan(0, 4).SequenceEqual("fLaC"u8)) throw new IOException("The audio data was not found.");
        bool last;
        do
        {
            stream.ReadExactly(header, 0, 4);
            last = (header[0] & LAST_BLOCK) != 0;
            var type = header[0] & ~LAST_BLOCK;
            var size = header[1] << 16 | header[2] << 8 | header[3];
            if (type is PADDING or COMMENT or PICTURE)
            {
                stream.Position += size;
                continue;
            }
            hash.AppendData([(byte)type]);
            HashBytes(stream, hash, size);
        }
        while (!last);
        if (stream.Position >= stream.Length) throw new IOException("The audio data was not found.");
        HashBytes(stream, hash, stream.Length - stream.Position);
    }

    /// <summary>Hashes all chunks of a WAV or AIFF file, except for the chunks that hold tags.</summary>
    private static void HashChunks(Stream stream, IncrementalHash hash)
    {
        var header = new byte[12];
        stream.ReadExactly(header);
        var bigEndian = Encoding.ASCII.GetString(header, 0, 4) == "FORM";
        var found = false;
        while (stream.Position + 8 <= stream.Length)
        {
            stream.ReadExactly(header, 0, 8);
            var sizeBytes = header.AsSpan(4, 4);
            long size = bigEndian ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(sizeBytes)
                : System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(sizeBytes);
            var name = Encoding.ASCII.GetString(header, 0, 4);
            var end = Math.Min(stream.Length, stream.Position + size + size % 2);
            found |= name is "data" or "SSND";
            if (name is not ("ID3 " or "id3 " or "LIST" or "JUNK"))
            {
                hash.AppendData(header, 0, 8);
                HashBytes(stream, hash, Math.Min(size, stream.Length - stream.Position));
            }
            stream.Position = end;
        }
        if (!found) throw new IOException("The audio data was not found.");
    }

    private static void HashBytes(Stream stream, IncrementalHash hash, long length)
    {
        var buffer = new byte[1 << 20];
        while (length > 0)
        {
            var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
            if (read == 0) throw new EndOfStreamException("The song file ends too early.");
            hash.AppendData(buffer, 0, read);
            length -= read;
        }
    }

    /// <summary>Opens a file with the type of the song, because the copy has another extension.</summary>
    private static TagLib.File OpenTags(string path, string songPath) => TagLib.File.Create(path,
        "taglib/" + Path.GetExtension(songPath).TrimStart('.').ToLowerInvariant(), TagLib.ReadStyle.Average);

    /// <summary>Gives every expected failure as an IOException with a text for the user.</summary>
    private static T Guard<T>(string songPath, Func<T> work)
    {
        try
        {
            return work();
        }
        catch (Exception ex) when (ex is TagLib.CorruptFileException or TagLib.UnsupportedFormatException
                                       or UnauthorizedAccessException)
        {
            throw new IOException(ex.Message, ex);
        }
        catch (IOException ex) when (ex.HResult == ERROR_SHARING_VIOLATION)
        {
            throw new IOException($"{Path.GetFileName(songPath)} is in use. Wait until the background work for the " +
                                  "song ends, or close the other program that uses it. Then try again.", ex);
        }
    }
}
