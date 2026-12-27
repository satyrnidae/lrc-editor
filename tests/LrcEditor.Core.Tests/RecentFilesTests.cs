// Tests for RecentFiles: newest first, no duplicates, a size limit, and a file that survives bad content.
namespace LrcEditor.Core.Tests;

public sealed class RecentFilesTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "lrc-recent-" + Guid.NewGuid().ToString("N"),
        "recent.json");

    public void Dispose()
    {
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    [Fact]
    public void Add_PutsNewestFirst()
    {
        var recent = new RecentFiles();
        recent.AddProject(@"C:\a.lyricproj");
        recent.AddProject(@"C:\b.lyricproj");
        Assert.Equal([@"C:\b.lyricproj", @"C:\a.lyricproj"], recent.Projects);
    }

    [Fact]
    public void Add_SamePathIgnoringCase_MovesItToTop()
    {
        var recent = new RecentFiles();
        recent.AddSong(@"C:\a.flac");
        recent.AddSong(@"C:\b.flac");
        recent.AddSong(@"c:\A.FLAC");
        Assert.Equal([@"c:\A.FLAC", @"C:\b.flac"], recent.Songs);
    }

    [Fact]
    public void Add_KeepsProjectsAndSongsApart()
    {
        var recent = new RecentFiles();
        recent.AddProject(@"C:\a.lyricproj");
        recent.AddSong(@"C:\a.flac");
        Assert.Equal([@"C:\a.lyricproj"], recent.Projects);
        Assert.Equal([@"C:\a.flac"], recent.Songs);
    }

    [Fact]
    public void Add_PastLimit_DropsOldest()
    {
        var recent = new RecentFiles();
        for (var i = 0; i <= RecentFiles.MAX_ENTRIES; i++) recent.AddSong($@"C:\{i}.flac");
        Assert.Equal(RecentFiles.MAX_ENTRIES, recent.Songs.Count);
        Assert.Equal($@"C:\{RecentFiles.MAX_ENTRIES}.flac", recent.Songs[0]);
        Assert.DoesNotContain(@"C:\0.flac", recent.Songs);
    }

    [Fact]
    public void Remove_TakesPathOutOfBothLists()
    {
        var recent = new RecentFiles();
        recent.AddProject(@"C:\a.lyricproj");
        recent.AddSong(@"C:\a.flac");
        recent.Remove(@"C:\A.lyricproj");
        recent.Remove(@"C:\a.flac");
        Assert.Empty(recent.Projects);
        Assert.Empty(recent.Songs);
    }

    [Fact]
    public void Save_Load_RoundTrips()
    {
        var recent = new RecentFiles();
        recent.AddProject(@"C:\a.lyricproj");
        recent.AddSong(@"C:\a.flac");
        recent.AddSong(@"C:\b.flac");
        recent.Save(_path);
        var loaded = RecentFiles.Load(_path);
        Assert.Equal(recent.Projects, loaded.Projects);
        Assert.Equal(recent.Songs, loaded.Songs);
    }

    [Fact]
    public void Load_MissingFile_IsEmpty()
    {
        var loaded = RecentFiles.Load(_path);
        Assert.Empty(loaded.Projects);
        Assert.Empty(loaded.Songs);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("{\"projects\": \"x\"}")]
    public void Load_BadContent_IsEmpty(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, text);
        Assert.Empty(RecentFiles.Load(_path).Projects);
    }

    [Fact]
    public void Load_DropsBlankAndDuplicateEntriesAndKeepsLimit()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var many = string.Join(",", Enumerable.Range(0, 20).Select(i => $"\"C:\\\\{i}.flac\""));
        File.WriteAllText(_path, $"{{\"projects\": [\"\", \"C:\\\\a\", \"c:\\\\A\"], \"songs\": [{many}]}}");
        var loaded = RecentFiles.Load(_path);
        Assert.Equal([@"C:\a"], loaded.Projects);
        Assert.Equal(RecentFiles.MAX_ENTRIES, loaded.Songs.Count);
    }
}
