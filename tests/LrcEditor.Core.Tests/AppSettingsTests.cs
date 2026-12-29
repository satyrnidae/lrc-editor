// Tests for AppSettings: the optional settings file overrides the model URL, file name and alignment heads, and bad
// values are refused.

using Whisper.net;

namespace LrcEditor.Core.Tests;

public sealed class AppSettingsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "lrc-settings-" + Guid.NewGuid().ToString("N") +
                                                                    ".json");

    public void Dispose() => File.Delete(_path);

    private AppSettings LoadText(string json)
    {
        File.WriteAllText(_path, json);
        return AppSettings.Load(_path);
    }

    [Fact]
    public void Load_MissingFile_Defaults()
    {
        var s = AppSettings.Load(_path);
        Assert.Equal(new Uri(AppSettings.DEFAULT_MODEL_URL), s.ModelUrl);
        Assert.Equal(AppSettings.DEFAULT_MODEL_FILE_NAME, s.ModelFileName);
    }

    [Fact]
    public void Load_ModelUrl_Overrides()
    {
        var s = LoadText("""{ "modelUrl": "https://example.test/models/ggml-medium.bin" }""");
        Assert.Equal(new Uri("https://example.test/models/ggml-medium.bin"), s.ModelUrl);
        Assert.Equal(AppSettings.DEFAULT_MODEL_FILE_NAME, s.ModelFileName);
    }

    [Fact]
    public void Load_ModelFileName_Overrides() =>
        Assert.Equal("ggml-medium.bin", LoadText("""{ "ModelFileName": "ggml-medium.bin" }""").ModelFileName);

    [Fact]
    public void Load_ModelHeads_DefaultsToSmall() =>
        Assert.Equal(WhisperAlignmentHeadsPreset.Small, LoadText("{}").ModelHeads);

    [Theory]
    [InlineData("medium", WhisperAlignmentHeadsPreset.Medium)]
    [InlineData("BaseEn", WhisperAlignmentHeadsPreset.BaseEn)]
    [InlineData("largeV3Turbo", WhisperAlignmentHeadsPreset.LargeV3Turbo)]
    public void Load_ModelHeads_Overrides(string name, WhisperAlignmentHeadsPreset expected) =>
        Assert.Equal(expected, LoadText($$"""{ "modelHeads": "{{name}}" }""").ModelHeads);

    [Fact]
    public void Load_EmptyObject_Defaults() =>
        Assert.Equal(AppSettings.DEFAULT_MODEL_FILE_NAME, LoadText("{}").ModelFileName);

    [Fact]
    public void Load_MusixmatchApiKey_IsTrimmed() =>
        Assert.Equal("abc123", LoadText("""{ "musixmatchApiKey": "  abc123  " }""").MusixmatchApiKey);

    [Fact]
    public void Load_NoMusixmatchApiKey_IsNull() =>
        Assert.Null(LoadText("{}").MusixmatchApiKey);

    [Fact]
    public void SaveMusixmatchApiKey_KeepsOtherKeys()
    {
        File.WriteAllText(_path, """{ "modelHeads": "Base" }""");

        AppSettings.SaveMusixmatchApiKey(_path, " abc123 ");
        var s = AppSettings.Load(_path);

        Assert.Equal("abc123", s.MusixmatchApiKey);
        Assert.Equal(WhisperAlignmentHeadsPreset.Base, s.ModelHeads);
    }

    [Fact]
    public void Save_FileWithAKeyTwice_KeepsTheLastValue()
    {
        File.WriteAllText(_path, """{ "modelHeads": "Small", "modelHeads": "Base", "other": null }""");

        AppSettings.SaveMusixmatchApiKey(_path, "abc123");
        AppSettings.SaveLyricSource(_path, LyricProvider.Musixmatch);
        var s = AppSettings.Load(_path);

        Assert.Equal(WhisperAlignmentHeadsPreset.Base, s.ModelHeads);
        Assert.Equal("abc123", s.MusixmatchApiKey);
        Assert.Contains("\"other\": null", File.ReadAllText(_path));
    }

    [Fact]
    public void SaveMusixmatchApiKey_BlankKey_RemovesKey()
    {
        AppSettings.SaveMusixmatchApiKey(_path, "abc123");

        AppSettings.SaveMusixmatchApiKey(_path, "  ");

        Assert.Null(AppSettings.Load(_path).MusixmatchApiKey);
    }

    [Fact]
    public void SaveMusixmatchApiKey_BadExistingFile_Throws()
    {
        File.WriteAllText(_path, "[1, 2]");

        Assert.Throws<InvalidDataException>(() => AppSettings.SaveMusixmatchApiKey(_path, "abc123"));
    }

    [Fact]
    public void SaveFfmpegFolder_KeepsOtherKeys_AndBlankRemovesIt()
    {
        AppSettings.SaveMusixmatchApiKey(_path, "abc123");
        AppSettings.SaveFfmpegFolder(_path, " C:/Tools/ffmpeg ");
        Assert.Equal("C:/Tools/ffmpeg", AppSettings.Load(_path).FfmpegFolder);
        Assert.Equal("abc123", AppSettings.Load(_path).MusixmatchApiKey);

        AppSettings.SaveFfmpegFolder(_path, "");
        Assert.Null(AppSettings.Load(_path).FfmpegFolder);
        Assert.Equal("abc123", AppSettings.Load(_path).MusixmatchApiKey);
    }

    [Theory]
    [InlineData("\"tools\"")]
    [InlineData("\"\"")]
    [InlineData("5")]
    public void Load_FfmpegFolderNotAFullPath_Throws(string value)
    {
        File.WriteAllText(_path, $"{{ \"ffmpegFolder\": {value} }}");
        Assert.Throws<InvalidDataException>(() => AppSettings.Load(_path));
    }

    [Fact]
    public void Load_LyricSource_DefaultsToLrclib() =>
        Assert.Equal(LyricProvider.Lrclib, LoadText("{}").LyricSource);

    [Fact]
    public void Load_LyricSource_IgnoresCase()
    {
        Assert.Equal(LyricProvider.Musixmatch, LoadText("""{ "lyricSource": "musixmatch" }""").LyricSource);
    }

    [Fact]
    public void SaveLyricSource_KeepsKeyAndOtherKeys()
    {
        File.WriteAllText(_path, """{ "modelHeads": "Base", "musixmatchApiKey": "abc123" }""");

        AppSettings.SaveLyricSource(_path, LyricProvider.Musixmatch);
        var s = AppSettings.Load(_path);

        Assert.Equal(LyricProvider.Musixmatch, s.LyricSource);
        Assert.Equal("abc123", s.MusixmatchApiKey);
        Assert.Equal(WhisperAlignmentHeadsPreset.Base, s.ModelHeads);
    }

    [Fact]
    public void HighlightColor_RoundTripsAndKeepsOtherKeys()
    {
        File.WriteAllText(_path, """{ "musixmatchApiKey": "abc123" }""");
        Assert.Null(AppSettings.Load(_path).HighlightColor);

        AppSettings.SaveHighlightColor(_path, System.Drawing.Color.FromArgb(200, 5, 255));
        Assert.Contains("#C805FF", File.ReadAllText(_path));
        var s = AppSettings.Load(_path);
        Assert.Equal(System.Drawing.Color.FromArgb(200, 5, 255), s.HighlightColor);
        Assert.Equal("abc123", s.MusixmatchApiKey);

        AppSettings.SaveHighlightColor(_path, null);
        Assert.Null(AppSettings.Load(_path).HighlightColor);
    }

    [Fact]
    public void Load_BadJson_Throws() =>
        Assert.Throws<InvalidDataException>(() => LoadText("{ modelUrl: "));

    [Theory]
    [InlineData("""{ "modelUrl": "not a url" }""")]
    [InlineData("""{ "modelUrl": "file:///C:/model.bin" }""")]
    [InlineData("""{ "modelUrl": 5 }""")]
    [InlineData("""{ "modelFileName": "..\\model.bin" }""")]
    [InlineData("""{ "modelFileName": "" }""")]
    [InlineData("""{ "modelHeads": "huge" }""")]
    [InlineData("""{ "modelHeads": "3" }""")]
    [InlineData("""{ "modelHeads": "None" }""")]
    [InlineData("""{ "modelHeads": "Custom" }""")]
    [InlineData("""{ "modelHeads": "NTopMost" }""")]
    [InlineData("""{ "modelHeads": 2 }""")]
    [InlineData("""{ "musixmatchApiKey": "   " }""")]
    [InlineData("""{ "musixmatchApiKey": 7 }""")]
    [InlineData("""{ "lyricSource": "spotify" }""")]
    [InlineData("""{ "lyricSource": 1 }""")]
    [InlineData("""{ "highlightColor": "red" }""")]
    [InlineData("""{ "highlightColor": "#12345" }""")]
    [InlineData("""{ "highlightColor": "#GG0000" }""")]
    [InlineData("""{ "highlightColor": 255 }""")]
    public void Load_BadValue_Throws(string json) =>
        Assert.Throws<InvalidDataException>(() => LoadText(json));
}
