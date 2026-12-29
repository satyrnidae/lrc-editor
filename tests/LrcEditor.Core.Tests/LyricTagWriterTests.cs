// Tests for LyricTagWriter: the ID3v2 frames, the Vorbis comments, the other tags, the audio data and the failures.
// FFmpeg makes the sample files, so most tests are skipped if it is not installed.
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using TagLib.Id3v2;

namespace LrcEditor.Core.Tests;

public sealed class LyricTagWriterTests : IDisposable
{
    private static readonly LyricLine[] LINES =
        [new(0, "First"), new(1250, "Zweite Zeile äöü"), new(1250, ""), new(2990, "三行目 [x]")];

    private const string LRC = "[00:00.00]First\n[00:01.25]Zweite Zeile äöü\n[00:01.25]\n[00:02.99]三行目 [x]";
    private const string PLAIN = "First\nZweite Zeile äöü\n\n三行目 [x]";

    private readonly string _dir = Directory.CreateTempSubdirectory("lyrictags").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Song(string name, params string[] options)
    {
        var path = Path.Combine(_dir, name);
        using var process = Process.Start(new ProcessStartInfo(FfmpegTools.Find()!.Ffmpeg,
        [
            "-v", "error", "-nostdin", "-f", "lavfi", "-i", "sine=frequency=440:duration=3", "-metadata", "title=Title",
            "-metadata", "artist=Artist", "-metadata", "album=Album", "-metadata", "date=1999", "-metadata",
            "custom=Kept", .. options, path,
        ]) { CreateNoWindow = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return path;
    }

    /// <summary>The decoded audio, from a program that is independent of the writer.</summary>
    private static string Decoded(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(FfmpegTools.Find()!.Ffmpeg,
            ["-v", "error", "-nostdin", "-i", path, "-map", "0:a", "-f", "md5", "-"])
            { CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync();
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal("", error.Result);
        return text;
    }

    public static TheoryData<string> Names => ["a.mp3", "a.flac", "a.ogg", "a.opus", "a.wav", "a.aiff"];

    [FfmpegTheory]
    [MemberData(nameof(Names))]
    public void Write_BothKinds_KeepsAudioAndTags(string name)
    {
        var path = Song(name, name.EndsWith("aiff") ? ["-write_id3v2", "1"] : []);
        var audio = Decoded(path);
        var tags = SongTags.Read(path);
        Assert.False(LyricTagWriter.HasLyrics(path, LyricTagKind.Synced));
        Assert.False(LyricTagWriter.HasLyrics(path, LyricTagKind.Unsynced));

        LyricTagWriter.Write(path, LyricTagKind.Unsynced, LINES);
        Assert.False(LyricTagWriter.HasLyrics(path, LyricTagKind.Synced));
        Assert.Equal(PLAIN, SongTags.ReadLyrics(path));

        LyricTagWriter.Write(path, LyricTagKind.Synced, LINES);
        Assert.True(LyricTagWriter.HasLyrics(path, LyricTagKind.Unsynced));
        Assert.Equal(LRC, SongTags.ReadLyrics(path));

        Assert.Equal(audio, Decoded(path));
        Assert.Equal(tags, SongTags.Read(path));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [FfmpegTheory]
    [InlineData("3")]
    [InlineData("4")]
    public void Mp3_GetsTheFramesOfTheSpecification(string version)
    {
        var path = Song("a.mp3", "-id3v2_version", version, "-write_id3v1", "0");
        LyricTagWriter.Write(path, LyricTagKind.Synced, LINES);
        LyricTagWriter.Write(path, LyricTagKind.Unsynced, LINES);

        // The raw bytes: the frame header, encoding, language, time stamp format 2 (ms) and content type 1 (lyrics).
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(int.Parse(version), bytes[3]);
        var frame = bytes.AsSpan(bytes.AsSpan().IndexOf("SYLT"u8) + 10);
        var wide = version == "3";
        Assert.Equal(wide ? 1 : 3, frame[0]);
        Assert.Equal("XXX", Encoding.ASCII.GetString(frame[1..4]));
        Assert.Equal([2, 1], frame[4..6].ToArray());
        Assert.True(bytes.AsSpan().IndexOf("USLT"u8) > 0);
        if (!wide)
        {
            byte[] start = [0, .. "First"u8, 0, 0, 0, 0, 0, (byte)'\n', .. "Zweite Zeile äöü"u8, 0, 0, 0, 0x04, 0xE2];
            Assert.Equal(start, frame.Slice(6, start.Length).ToArray());
        }
        Assert.NotEqual("TAG", Encoding.ASCII.GetString(bytes, bytes.Length - 128, 3));
        using var file = TagLib.File.Create(path);
        var tag = (Tag)file.GetTag(TagLib.TagTypes.Id3v2);
        Assert.Contains(tag.GetFrames<UserTextInformationFrame>(), f => f.Description == "custom");
    }

    [FfmpegTheory]
    [MemberData(nameof(Names))]
    public void Write_BlankFirstLineAndEndTimeOfTheLast_ReadBack(string name)
    {
        var path = Song(name);
        LyricLine last = new(1000, "a b", WordTimes.Create("a b", [0, 100], 200));
        LyricTagWriter.Write(path, LyricTagKind.Synced, [new(0, ""), last]);
        Assert.Equal("[00:00.00]\n[00:01.00]<00:01.00>a <00:01.10>b<00:01.20>", SongTags.ReadLyrics(path));
        LyricTagWriter.Write(path, LyricTagKind.Synced, [last]);
        Assert.Equal("[00:01.00]<00:01.00>a <00:01.10>b<00:01.20>", SongTags.ReadLyrics(path));
    }

    [FfmpegFact]
    public void Mp3_SecondWrite_ReplacesAndKeepsTheOtherLanguage()
    {
        var path = Song("a.mp3");
        using (var file = TagLib.File.Create(path))
        {
            var tag = (Tag)file.GetTag(TagLib.TagTypes.Id3v2);
            tag.AddFrame(new UnsynchronisedLyricsFrame("", "deu") { Text = "alt" });
            tag.AddFrame(new UnsynchronisedLyricsFrame("", "eng") { Text = "translation" });
            file.Save();
        }
        LyricTagWriter.Write(path, LyricTagKind.Unsynced, LINES);
        LyricTagWriter.Write(path, LyricTagKind.Synced, LINES);
        LyricTagWriter.Write(path, LyricTagKind.Synced, [new(500, "Only")]);
        using var after = TagLib.File.Create(path);
        var result = (Tag)after.GetTag(TagLib.TagTypes.Id3v2);
        Assert.Equal([("deu", PLAIN), ("eng", "translation")],
            result.GetFrames<UnsynchronisedLyricsFrame>().Select(f => (f.Language, f.Text)));
        Assert.Equal("Only", result.GetFrames<SynchronisedLyricsFrame>().Single().Text.Single().Text);
    }

    [FfmpegFact]
    public void Flac_FieldNames_AndPlainTextInLyrics()
    {
        var path = Song("a.flac", "-metadata", "LYRICS=old plain text");
        Assert.True(LyricTagWriter.HasLyrics(path, LyricTagKind.Unsynced));
        Assert.False(LyricTagWriter.HasLyrics(path, LyricTagKind.Synced));
        LyricTagWriter.Write(path, LyricTagKind.Unsynced, LINES);
        LyricTagWriter.Write(path, LyricTagKind.Synced, LINES);
        using var file = TagLib.File.Create(path);
        var comment = (TagLib.Ogg.XiphComment)file.GetTag(TagLib.TagTypes.Xiph);
        Assert.Equal([LRC], comment.GetField("LYRICS"));
        Assert.Equal([PLAIN], comment.GetField("UNSYNCEDLYRICS"));
        Assert.Equal(["Kept"], comment.GetField("CUSTOM"));
    }

    [FfmpegTheory]
    [InlineData("a.flac", "SYNCEDLYRICS")]
    [InlineData("a.opus", "UNSYNCEDLYRICS")]
    [InlineData("a.ogg", "LYRICS")]
    [InlineData("a.mp3", "SYNCEDLYRICS")]
    [InlineData("a.mp3", "lyrics-eng")]
    [InlineData("a.m4a", "lyrics")]
    public void ReadLyrics_FindsLrcTextOfOtherPrograms(string name, string field) =>
        Assert.Equal(LRC, SongTags.ReadLyrics(Song(name, "-metadata", $"{field}={LRC}")));

    [FfmpegFact]
    public void ReadLyrics_PrefersSyncedTextOverPlainText()
    {
        var path = Song("a.flac", "-metadata", "LYRICS=plain", "-metadata", $"SYNCEDLYRICS={LRC}");
        Assert.Equal(LRC, SongTags.ReadLyrics(path));
    }

    // 100 frames: 1152 samples each at 44.1 and 48 kHz (MPEG 1), and 576 samples each at 24 and 11.025 kHz.
    [FfmpegTheory]
    [InlineData("44100", "[00:02.61]")]
    [InlineData("48000", "[00:02.40]")]
    [InlineData("24000", "[00:02.40]")]
    [InlineData("11025", "[00:05.22]")]
    public void ReadLyrics_TimesInMpegFrames_BecomeMilliseconds(string rate, string expected)
    {
        var path = Song("a.mp3", "-ar", rate);
        using (var file = TagLib.File.Create(path))
        {
            var tag = (Tag)file.GetTag(TagLib.TagTypes.Id3v2);
            tag.AddFrame(new SynchronisedLyricsFrame("", "eng", SynchedTextType.Lyrics, TagLib.StringType.UTF8)
            {
                Format = TimestampFormat.AbsoluteMpegFrames, Text = [new(0, "one"), new(100, "two")],
            });
            file.Save();
        }
        Assert.Equal($"[00:00.00]one\n{expected}two", SongTags.ReadLyrics(path));
        LyricTagWriter.Write(path, LyricTagKind.Synced, LINES);
        Assert.Equal(LRC, SongTags.ReadLyrics(path));
    }

    [FfmpegFact]
    public void ReadLyrics_LrcTextInTheSecondUnsyncedFrame_ComesFirst()
    {
        var path = Song("a.mp3");
        using (var file = TagLib.File.Create(path))
        {
            var tag = (Tag)file.GetTag(TagLib.TagTypes.Id3v2);
            tag.AddFrame(new UnsynchronisedLyricsFrame("", "deu") { Text = "plain" });
            tag.AddFrame(new UnsynchronisedLyricsFrame("", "eng") { Text = LRC });
            file.Save();
        }
        Assert.Equal(LRC, SongTags.ReadLyrics(path));
    }

    [FfmpegTheory]
    [InlineData(SynchedTextType.Lyrics)]
    [InlineData(SynchedTextType.TextTranscription)]
    [InlineData(SynchedTextType.Other)]
    public void ReadLyrics_WordFrame_GivesLines(SynchedTextType type)
    {
        var path = Song("a.mp3");
        using (var file = TagLib.File.Create(path))
        {
            var tag = (Tag)file.GetTag(TagLib.TagTypes.Id3v2);
            tag.AddFrame(new UnsynchronisedLyricsFrame("", "eng") { Text = "plain" });
            tag.AddFrame(new SynchronisedLyricsFrame("", "eng", type, TagLib.StringType.UTF8)
            {
                Format = TimestampFormat.AbsoluteMilliseconds,
                Text = [new(100, "one"), new(300, " two"), new(2000, "\nthree")],
            });
            file.Save();
        }
        Assert.Equal("[00:00.10]<00:00.10>one <00:00.30>two\n[00:02.00]three", SongTags.ReadLyrics(path));
    }

    [FfmpegTheory]
    [MemberData(nameof(Names))]
    public void Write_WordTimes_ReadBack(string name)
    {
        var path = Song(name, name.EndsWith("aiff") ? ["-write_id3v2", "1"] : []);
        var words = new LyricLine(500, "one two  three four", WordTimes.Create("one two  three four", [0, 200, null, 900]));
        const string MARKED = "[00:00.50]<00:00.50>one <00:00.70>two  three <00:01.40>four";
        LyricTagWriter.Write(path, LyricTagKind.Synced, [new(100, "plain line"), words, new(2000, ""), new(2500, "end")]);
        Assert.Equal($"[00:00.10]plain line\n{MARKED}\n[00:02.00]\n[00:02.50]end", SongTags.ReadLyrics(path));
        LyricTagWriter.Write(path, LyricTagKind.Synced, [words]);
        Assert.Equal(MARKED, SongTags.ReadLyrics(path));
        Assert.Equal([words], LrcFormat.Parse(SongTags.ReadLyrics(path)!).Lines);
        var ended = new LyricLine(500, "one two", WordTimes.Create("one two", [0, null], 900));
        LyricTagWriter.Write(path, LyricTagKind.Synced, [ended, new(2000, "end")]);
        Assert.Equal("[00:00.50]<00:00.50>one two<00:01.40>\n[00:02.00]end", SongTags.ReadLyrics(path));
        LyricTagWriter.Write(path, LyricTagKind.Synced, [words]);
        LyricTagWriter.Write(path, LyricTagKind.Unsynced, [words]);
        using var file = TagLib.File.Create(path);
        Assert.DoesNotContain("<", file.Tag.Lyrics?.Replace(MARKED, "") ?? "");
    }

    [Fact]
    public void SyncedLines_Offset_MovesTheWords()
    {
        var document = LrcFormat.Parse("[offset:200]\n[00:00.10]<00:00.10>a <00:00.15>b <00:00.90>c\n[00:01.00]<00:01.00>d <00:01.50>e<00:01.70>");
        Assert.Equal([new(0, "a b c", WordTimes.Create("a b c", [0, null, 700])),
            new(800, "d e", WordTimes.Create("d e", [0, 500], 700))], LyricTagWriter.SyncedLines(document));
    }

    [FfmpegFact]
    public void Write_FileInUse_ChangesNothing()
    {
        var path = Song("a.flac");
        var before = SHA256.HashData(File.ReadAllBytes(path));
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Assert.Throws<IOException>(() => LyricTagWriter.Write(path, LyricTagKind.Synced, LINES));
            Assert.Contains("in use", error.Message);
        }
        Assert.Equal(before, SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [FfmpegFact]
    public void Write_ReadOnlyFile_ChangesNothing()
    {
        var path = Song("a.mp3");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.Throws<IOException>(() => LyricTagWriter.Write(path, LyricTagKind.Synced, LINES));
        File.SetAttributes(path, FileAttributes.Normal);
        Assert.Single(Directory.GetFiles(_dir));
        Assert.False(LyricTagWriter.HasLyrics(path, LyricTagKind.Synced));
    }

    [Theory]
    [InlineData("x.mp3")]
    [InlineData("x.flac")]
    [InlineData("x.m4a")]
    public void Write_NoSong_ChangesNothing(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "not audio");
        Assert.Throws<IOException>(() => LyricTagWriter.Write(path, LyricTagKind.Synced, LINES));
        Assert.Equal("not audio", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void SyncedLines_IncludeTheOffset()
    {
        var document = LrcFormat.Parse("[offset:200]\n[00:00.10]a\n[00:01.00]b");
        Assert.Equal([0L, 800L], LyricTagWriter.SyncedLines(document).Select(l => l.TimeMs));
    }

    [Theory]
    [InlineData("a.MP3", true)]
    [InlineData("a.opus", true)]
    [InlineData("a.m4a", false)]
    [InlineData("a.wv", false)]
    public void Supports_Id3AndVorbisFiles(string name, bool expected) =>
        Assert.Equal(expected, LyricTagWriter.Supports(name));
}

/// <summary>A theory that needs ffmpeg.exe and ffprobe.exe on the PATH.</summary>
public sealed class FfmpegTheoryAttribute : TheoryAttribute
{
    public FfmpegTheoryAttribute()
    {
        if (FfmpegTools.Find() is null) Skip = "FFmpeg is not installed.";
    }
}
