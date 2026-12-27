// Tests for AppPreferences: the app-level choices kept between runs, and a file that survives bad content.
namespace LrcEditor.Core.Tests;

public sealed class AppPreferencesTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "lrc-prefs-" + Guid.NewGuid().ToString("N"),
        "preferences.json");

    public void Dispose()
    {
        var dir = Path.GetDirectoryName(_path)!;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    [Fact]
    public void Load_MissingFile_SnapIsOff() => Assert.False(AppPreferences.Load(_path).Snap);

    [Fact]
    public void Save_Load_RoundTripsSnap()
    {
        new AppPreferences { Snap = true }.Save(_path);
        Assert.True(AppPreferences.Load(_path).Snap);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[true]")]
    [InlineData("{\"snap\": \"yes\"}")]
    public void Load_BadContent_UsesDefaults(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, text);
        Assert.False(AppPreferences.Load(_path).Snap);
    }

    [Fact]
    public void DefaultPath_IsNextToSettings() =>
        Assert.Equal(Path.GetDirectoryName(AppSettings.DefaultPath), Path.GetDirectoryName(AppPreferences.DefaultPath));
}
