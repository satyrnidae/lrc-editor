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
