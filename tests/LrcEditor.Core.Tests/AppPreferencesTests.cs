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
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(35)]
    public void Save_Load_RoundTripsVolume(int? volume)
    {
        new AppPreferences { Volume = volume, MetronomeVolume = volume }.Save(_path);
        Assert.Equal(volume, AppPreferences.Load(_path).Volume);
        Assert.Equal(volume, AppPreferences.Load(_path).MetronomeVolume);
    }

    [Fact]
    public void Save_Load_RoundTripsPanels()
    {
        Assert.Null(AppPreferences.Load(_path).Panels);
        LayoutPanel[] order = [LayoutPanel.Transport, LayoutPanel.Waveform, LayoutPanel.Table];
        new AppPreferences { Panels = order }.Save(_path);
        Assert.Equal(order, AppPreferences.Load(_path).Panels);
    }

    [Fact]
    public void Save_Load_RoundTripsWindow()
    {
        Assert.Null(AppPreferences.Load(_path).WindowWidth);
        new AppPreferences { WindowWidth = 1300, WindowHeight = 700, WindowMaximized = true }.Save(_path);
        var loaded = AppPreferences.Load(_path);
        Assert.Equal((1300, 700, true), (loaded.WindowWidth, loaded.WindowHeight, loaded.WindowMaximized));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(230)]
    public void Save_Load_RoundTripsWaveformHeight(int? height)
    {
        new AppPreferences { WaveformHeight = height }.Save(_path);
        Assert.Equal(height, AppPreferences.Load(_path).WaveformHeight);
    }

    [Theory]
    [InlineData(ToolbarDock.Top)]
    [InlineData(ToolbarDock.BelowTransport)]
    public void Save_Load_RoundTripsToolbarDock(ToolbarDock dock)
    {
        new AppPreferences { Snap = true, ToolbarDock = dock }.Save(_path);
        var loaded = AppPreferences.Load(_path);
        Assert.Equal(dock, loaded.ToolbarDock);
        Assert.True(loaded.Snap);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"toolbarDock\": \"middle\"}")]
    [InlineData("{\"toolbarDock\": 9}")]
    [InlineData("[true]")]
    [InlineData("{\"snap\": \"yes\"}")]
    public void Load_BadContent_UsesDefaults(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, text);
        Assert.False(AppPreferences.Load(_path).Snap);
        Assert.Equal(ToolbarDock.Top, AppPreferences.Load(_path).ToolbarDock);
    }

    [Fact]
    public void DefaultPath_IsNextToSettings() =>
        Assert.Equal(Path.GetDirectoryName(AppSettings.DefaultPath), Path.GetDirectoryName(AppPreferences.DefaultPath));
}
