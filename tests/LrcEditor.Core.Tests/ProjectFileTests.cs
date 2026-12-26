// Tests for ProjectFile: round trip, relative song path resolution, missing song.
using System.IO.Compression;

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
        var grid = new GridSettings(128.5, 312.25, 0.25, true);
        ProjectFile.Save(project, song, doc, grid);
        Assert.Equal(grid, ProjectFile.Load(project).Grid);
    }

    [Fact]
    public void Save_Load_RoundTripsAutoGrid()
    {
        var (project, song, doc) = Setup("autogrid");
        var grid = new GridSettings(120, 0, GridSettings.AUTO_DIVISION, false);
        ProjectFile.Save(project, song, doc, grid);
        Assert.Equal(grid, ProjectFile.Load(project).Grid);
    }

    [Fact]
    public void Save_Load_RoundTripsTimeSignature()
    {
        var (project, song, doc) = Setup("sig");
        var grid = new GridSettings(128.5, 312.25, 0.25, true, new TimeSignature(6, 8));
        ProjectFile.Save(project, song, doc, grid);
        Assert.Equal(new TimeSignature(6, 8), ProjectFile.Load(project).Grid!.Signature);
    }

    [Fact]
    public void Load_GridWithoutTimeSignature_IsFourFour()
    {
        var (project, song, doc) = Setup("oldsig");
        ProjectFile.Save(project, song, doc, new GridSettings(120, 0, 1, false));
        var text = ReadGzipText(project);
        Assert.DoesNotContain("beatsPerBar", text);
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
        Assert.Equal(valid, new GridSettings(120, 0, division, false).IsValid);
}
