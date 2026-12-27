// Tests for ProjectFile: round trip, relative song path resolution, missing song.
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace LrcEditor.Core.Tests;

public sealed class ProjectFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lrcproj").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    private (string project, string song, LyricDocument doc) Setup(string folder)
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(Path.Combine(dir, "music"));
        var song = Path.Combine(dir, "music", "a.flac");
        File.WriteAllText(song, "x");
        var doc = new LyricDocument
        {
            Tags =
            {
                ["ti"] = "Title"
            }
        };
        doc.Add(1000, "one");
        doc.Add(2000, "two");
        var project = Path.Combine(dir, "a.lyricproj");
        ProjectFile.Save(project, song, doc);
        return (project, song, doc);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var (project, song, doc) = Setup("one");
        var loaded = ProjectFile.Load(project);
        Assert.Equal(song, loaded.SongPath);
        Assert.Equal(doc.Lines, loaded.Document.Lines);
        Assert.Equal("Title", loaded.Document.Tags["ti"]);
    }

    [Fact]
    public void Load_ResolvesRelativePathAfterMove()
    {
        Setup("before");
        var moved = Path.Combine(_root, "after");
        Directory.Move(Path.Combine(_root, "before"), moved);
        var loaded = ProjectFile.Load(Path.Combine(moved, "a.lyricproj"));
        Assert.Equal(Path.Combine(moved, "music", "a.flac"), loaded.SongPath);
    }

    [Fact]
    public void Load_MissingSong_GivesNullAndStoredPath()
    {
        var (project, song, _) = Setup("gone");
        File.Delete(song);
        var loaded = ProjectFile.Load(project);
        Assert.Null(loaded.SongPath);
        Assert.Equal(song, loaded.StoredSongPath);
    }

    private static string ReadGzipText(string path)
    {
        using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var reader = new StreamReader(gz);
        return reader.ReadToEnd();
    }

    [Fact]
    public void Save_WritesGzip()
    {
        var (project, _, _) = Setup("gz");
        var bytes = File.ReadAllBytes(project);
        Assert.Equal(0x1F, bytes[0]);
        Assert.Equal(0x8B, bytes[1]);
    }

    [Fact]
    public void Save_WritesVersion1()
    {
        var (project, _, _) = Setup("ver");
        Assert.Contains("\"version\": 1", ReadGzipText(project));
    }

    [Fact]
    public void Load_AcceptsPlainJson()
    {
        var (project, song, doc) = Setup("plain");
        File.WriteAllText(project, ReadGzipText(project));
        var loaded = ProjectFile.Load(project);
        Assert.Equal(song, loaded.SongPath);
        Assert.Equal(doc.Lines, loaded.Document.Lines);
    }

    [Fact]
    public void Save_Load_RoundTripsGrid()
    {
        var (project, song, doc) = Setup("grid");
        var grid = new GridSettings(128.5, 312.25, 0.25);
        ProjectFile.Save(project, song, doc, grid);
        Assert.Equal(grid, ProjectFile.Load(project).Grid);
    }

    [Fact]
    public void Save_Load_RoundTripsAutoGrid()
    {
        var (project, song, doc) = Setup("autogrid");
        var grid = new GridSettings(120, 0, GridSettings.AUTO_DIVISION);
        ProjectFile.Save(project, song, doc, grid);
        Assert.Equal(grid, ProjectFile.Load(project).Grid);
    }

    [Fact]
    public void Save_Load_RoundTripsTimeSignature()
    {
        var (project, song, doc) = Setup("sig");
        var grid = new GridSettings(128.5, 312.25, 0.25, new TimeSignature(6, 8));
        ProjectFile.Save(project, song, doc, grid);
        Assert.Equal(new TimeSignature(6, 8), ProjectFile.Load(project).Grid!.Signature);
    }

    [Fact]
    public void Save_WritesFourFour()
    {
        var (project, song, doc) = Setup("foursig");
        ProjectFile.Save(project, song, doc, new GridSettings(120, 0, 1));
        var text = ReadGzipText(project);
        Assert.Contains("\"beatsPerBar\": 4", text);
        Assert.Contains("\"beatUnit\": 4", text);
    }

    [Fact]
    public void Save_Load_RoundTripsLargestTimeSignature()
    {
        var (project, song, doc) = Setup("maxsig");
        var grid = new GridSettings(120, 0, 1, new TimeSignature(24, 24));
        ProjectFile.Save(project, song, doc, grid);
        Assert.Equal(new TimeSignature(24, 24), ProjectFile.Load(project).Grid!.Signature);
    }

    [Fact]
    public void Load_GridWithoutTimeSignature_IsFourFour()
    {
        var (project, song, doc) = Setup("oldsig");
        ProjectFile.Save(project, song, doc, new GridSettings(120, 0, 1, new TimeSignature(3, 4)));
        // A file from before time signatures has no beatsPerBar or beatUnit.
        var json = System.Text.Json.Nodes.JsonNode.Parse(ReadGzipText(project))!;
        var beatGrid = json["beatGrid"]!.AsObject();
        Assert.True(beatGrid.Remove("beatsPerBar"));
        Assert.True(beatGrid.Remove("beatUnit"));
        File.WriteAllText(project, json.ToJsonString());
        Assert.Equal(TimeSignature.DEFAULT, ProjectFile.Load(project).Grid!.Signature);
    }

    [Fact]
    public void Load_WithoutGrid_GridIsNull()
    {
        var (project, _, _) = Setup("nogrid");
        Assert.DoesNotContain("beatGrid", ReadGzipText(project));
        Assert.Null(ProjectFile.Load(project).Grid);
    }

    [Theory]
    [InlineData("{ \"bpm\": 0, \"offsetMs\": 0, \"division\": 1, \"snap\": false }")]
    [InlineData("{ \"bpm\": 120, \"offsetMs\": 0, \"division\": 0.3, \"snap\": false }")]
    [InlineData("{ \"bpm\": 500, \"offsetMs\": 0, \"division\": 1, \"snap\": false }")]
    [InlineData("{ \"bpm\": 20, \"offsetMs\": 0, \"division\": 1, \"snap\": false }")]
    public void Load_BadGrid_GridIsNull(string gridJson)
    {
        var (project, _, _) = Setup("badgrid");
        var json = ReadGzipText(project).Replace("\"version\": 1,", $"\"version\": 1, \"beatGrid\": {gridJson},");
        File.WriteAllText(project, json);
        var loaded = ProjectFile.Load(project);
        Assert.Null(loaded.Grid);
        Assert.Equal(2, loaded.Document.Lines.Count);
    }

    [Theory]
    [InlineData(0.125, true)]
    [InlineData(0.0625, true)]
    [InlineData(0.03125, false)]
    [InlineData(GridSettings.AUTO_DIVISION, true)]
    [InlineData(-1.0, false)]
    public void GridSettings_Division_ThirtySecondAndSixtyFourthAreValid(double division, bool valid) =>
        Assert.Equal(valid, new GridSettings(120, 0, division).IsValid);

    [Fact]
    public void Save_DoesNotWriteSnap()
    {
        var (project, song, doc) = Setup("gridkeys");
        ProjectFile.Save(project, song, doc, new GridSettings(120, 0, 1));
        Assert.DoesNotContain("\"snap\"", ReadGzipText(project), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_OldFileWithSnap_KeepsGrid()
    {
        var (project, song, doc) = Setup("oldsnap");
        ProjectFile.Save(project, song, doc, new GridSettings(128, 10, 0.5));
        File.WriteAllText(project, ReadGzipText(project).Replace("\"bpm\"", "\"snap\": true, \"bpm\""));
        Assert.Equal(128, ProjectFile.Load(project).Grid!.Bpm);
    }

    [Fact]
    public void Save_WithoutMedia_WritesVersion1()
    {
        var (project, _, _) = Setup("v1");
        Assert.Contains("\"version\": 1", ReadGzipText(project));
        Assert.Null(ProjectFile.Load(project).Media);
    }

    [Fact]
    public void Save_WithSong_WritesTarWithJsonFirst()
    {
        var (project, song, doc) = Setup("tarorder");
        ProjectFile.Save(project, song, doc, null,
            new ProjectMedia(new EmbeddedSong("a.flac", [1, 2, 3]), new EmbeddedVocals(16000, [0.1f])));
        var entries = ReadTarEntries(project);
        Assert.Equal(["project.json", "song/a.flac", "vocals.wav"], entries.Select(e => e.Name));
        Assert.Contains("\"version\": 2", Encoding.UTF8.GetString(entries[0].Data));
        Assert.Equal([1, 2, 3], entries[1].Data);
    }

    [Fact]
    public void Save_WithSong_RoundTripsBytes()
    {
        var (project, song, doc) = Setup("embedsong");
        byte[] data = [0x66, 0x4C, 0x61, 0x43, 0x00, 0xFF];
        ProjectFile.Save(project, song, doc, null, new ProjectMedia(new EmbeddedSong("a.flac", data)));
        var loaded = ProjectFile.Load(project);
        Assert.Equal(doc.Lines, loaded.Document.Lines);
        Assert.Equal("a.flac", loaded.Media!.Song!.FileName);
        Assert.Equal(data, loaded.Media.Song.Data);
        Assert.Null(loaded.Media.Vocals);
    }

    [Fact]
    public void Save_WithVocals_RoundTripsSamplesWithin16BitStep()
    {
        var (project, song, doc) = Setup("embedvocals");
        float[] samples = [0f, 0.5f, -0.5f, 1f, -1f, 0.123f];
        ProjectFile.Save(project, song, doc, null, new ProjectMedia(Vocals: new EmbeddedVocals(16000, samples)));
        var vocals = ProjectFile.Load(project).Media!.Vocals!;
        Assert.Equal(16000, vocals.Rate);
        Assert.Equal(samples.Length, vocals.Samples.Length);
        for (var i = 0; i < samples.Length; i++) Assert.InRange(vocals.Samples[i] - samples[i], -1e-4f, 1e-4f);
    }

    [Fact]
    public void Load_Version2_MissingExternalSong_KeepsEmbeddedSong()
    {
        var (project, song, doc) = Setup("embedgone");
        ProjectFile.Save(project, song, doc, null, new ProjectMedia(new EmbeddedSong("a.flac", [1, 2, 3])));
        File.Delete(song);
        var loaded = ProjectFile.Load(project);
        Assert.Null(loaded.SongPath);
        Assert.Equal([1, 2, 3], loaded.Media!.Song!.Data);
    }

    [Fact]
    public void Load_UnknownVersion_Throws()
    {
        var (project, _, _) = Setup("v3");
        File.WriteAllText(project, ReadGzipText(project).Replace("\"version\": 1", "\"version\": 3"));
        Assert.Throws<InvalidDataException>(() => ProjectFile.Load(project));
    }

    [Fact]
    public void Load_TarWithoutJsonFirst_Throws()
    {
        var (project, _, _) = Setup("nojsonfirst");
        WriteTarGz(project, ("song/a.flac", [1]), ("project.json", Encoding.UTF8.GetBytes("{\"version\": 2}")));
        Assert.Throws<InvalidDataException>(() => ProjectFile.Load(project));
    }

    [Fact]
    public void Load_TarMissingSongEntry_Throws()
    {
        var (project, song, doc) = Setup("noentry");
        ProjectFile.Save(project, song, doc, null, new ProjectMedia(new EmbeddedSong("a.flac", [1, 2, 3])));
        var json = ReadTarEntries(project)[0];
        WriteTarGz(project, (json.Name, json.Data));
        Assert.Throws<InvalidDataException>(() => ProjectFile.Load(project));
    }

    [Fact]
    public void Load_TarWithBadVocals_Throws()
    {
        var (project, song, doc) = Setup("badwav");
        ProjectFile.Save(project, song, doc, null, new ProjectMedia(Vocals: new EmbeddedVocals(16000, [0.1f])));
        var json = ReadTarEntries(project)[0];
        WriteTarGz(project, (json.Name, json.Data), ("vocals.wav", [1, 2, 3]));
        Assert.Throws<InvalidDataException>(() => ProjectFile.Load(project));
    }

    [Fact]
    public void Load_PlainJsonVersion2_Throws()
    {
        var (project, _, _) = Setup("plainv2");
        File.WriteAllText(project, ReadGzipText(project).Replace("\"version\": 1", "\"version\": 2"));
        Assert.Throws<InvalidDataException>(() => ProjectFile.Load(project));
    }

    [Fact]
    public void Load_JsonWithUstarAtTarOffset_LoadsAsJson()
    {
        var (project, _, _) = Setup("ustar");
        const string head = "{\"version\": 1, \"lines\": [{\"timeMs\": 0, \"text\": \"";
        var text = new string('a', 257 - head.Length) + "ustar" + new string('b', 300);
        File.WriteAllText(project, head + text + "\"}]}");
        Assert.Equal(text, ProjectFile.Load(project).Document.Lines[0].Text);
    }

    [Fact]
    public void EmbeddedSong_RejectsEmptyName() =>
        Assert.Throws<ArgumentException>(() => new EmbeddedSong("", [1]));

    private static List<(string Name, byte[] Data)> ReadTarEntries(string path)
    {
        using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var reader = new TarReader(gz);
        var entries = new List<(string, byte[])>();
        while (reader.GetNextEntry() is { } entry)
        {
            using var data = new MemoryStream();
            entry.DataStream?.CopyTo(data);
            entries.Add((entry.Name, data.ToArray()));
        }
        return entries;
    }

    private static void WriteTarGz(string path, params (string Name, byte[] Data)[] entries)
    {
        using var gz = new GZipStream(File.Create(path), CompressionLevel.Fastest);
        using var writer = new TarWriter(gz);
        foreach (var (name, data) in entries)
            writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(data) });
    }
}
