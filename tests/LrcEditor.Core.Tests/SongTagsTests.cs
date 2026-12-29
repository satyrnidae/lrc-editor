// Tests for SongTags: reading LRC ID tags (ti, ar, al, au, length) from a song file's metadata.

using NAudio.Wave;

namespace LrcEditor.Core.Tests;

public sealed class SongTagsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tags").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string MakeWav(string name, double seconds)
    {
        var path = Path.Combine(_dir, name);
        using var writer = new WaveFileWriter(path, new WaveFormat(44100, 16, 1));
        var bytes = new byte[(int)(44100 * 2 * seconds)];
        writer.Write(bytes, 0, bytes.Length);
        return path;
    }

    [Fact]
    public void TaggedFile_GivesTagsInOrder()
    {
        var path = MakeWav("tagged.wav", 2.0);
        using (var f = TagLib.File.Create(path))
        {
            f.Tag.Title = "Song";
            f.Tag.Performers = ["Wolfgun", "Tim Bonvallet"];
            f.Tag.Album = "Album";
            f.Tag.Composers = ["Writer"];
            f.Save();
        }
        var tags = SongTags.Read(path);
        Assert.Equal(["ti", "ar", "al", "au", "length"], tags.Keys);
        Assert.Equal("Song", tags["ti"]);
        Assert.Equal("Wolfgun, Tim Bonvallet", tags["ar"]);
        Assert.Equal("Album", tags["al"]);
        Assert.Equal("Writer", tags["au"]);
        Assert.Equal("00:02", tags["length"]);
    }

    [Fact]
    public void ForEnhancedLrc_AddsTheEnhancedTags()
    {
        var path = MakeWav("enhanced.wav", 1.0);
        using (var f = TagLib.File.Create(path))
        {
            f.Tag.Title = "Song";
            f.Tag.Genres = ["Electronic", "House"];
            f.Tag.Year = 2024;
            f.Tag.BeatsPerMinute = 90;
            f.Tag.InitialKey = "Am";
            var id3 = (TagLib.Id3v2.Tag)f.GetTag(TagLib.TagTypes.Id3v2, true);
            TagLib.Id3v2.TextInformationFrame.Get(id3, "TMOO", true).Text = ["Calm"];
            f.Save();
        }
        var doc = new LyricDocument();
        doc.Add(1000, "the night and the day is what you love");
        var tags = SongTags.ForEnhancedLrc(path, doc, null);
        Assert.Equal(("Electronic, House", "2024", "90"), (tags["genre"], tags["year"], tags["bpm"]));
        Assert.Equal(("Am", "Calm", "en", "Hyperion LRC Editor"), (tags["key"], tags["mood"], tags["la"], tags["re"]));
        Assert.Equal(["ti", "length"], SongTags.Read(path).Keys);

        doc.Tags["la"] = "de";
        tags = SongTags.ForEnhancedLrc(path, doc, new TempoMap(128.5, 0));
        Assert.Equal("128.5", tags["bpm"]);
        Assert.Contains("[la:de]", LrcFormat.Write(doc, tags));
    }

    [Fact]
    public void ForLrc_AddsTheEditorAndKeepsImportedTags()
    {
        var doc = new LyricDocument();
        doc.Tags["by"] = "Someone";
        doc.Tags["offset"] = "+100";
        doc.Tags["re"] = "Other editor";
        doc.Add(1000, "one");
        var tags = SongTags.ForLrc(MakeWav("standard.wav", 1.0));
        Assert.Equal(["length", "re", "ve"], tags.Keys);
        var text = LrcFormat.Write(doc, tags);
        Assert.Contains("[re:Hyperion LRC Editor]", text);
        Assert.DoesNotContain("Other editor", text);
        Assert.Contains("[by:Someone]", text);
        Assert.Contains("[offset:+100]", text);
        Assert.Equal(["re", "ve"], SongTags.ForLrc(null).Keys);
    }

    [Fact]
    public void ForEnhancedLrc_NoSongAndNoText_GivesOnlyTheEditor() =>
        Assert.Equal(["re", "ve"], SongTags.ForEnhancedLrc(null, new LyricDocument(), null).Keys);

    [Fact]
    public void UntaggedFile_GivesOnlyLength()
    {
        var tags = SongTags.Read(MakeWav("plain.wav", 61.0));
        Assert.Equal(["length"], tags.Keys);
        Assert.Equal("01:01", tags["length"]);
    }

    [Fact]
    public void UnreadableFile_GivesEmpty()
    {
        var path = Path.Combine(_dir, "x.mp3");
        File.WriteAllText(path, "not audio");
        Assert.Empty(SongTags.Read(path));
    }
}
