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
    public void Load_BadValue_Throws(string json) =>
        Assert.Throws<InvalidDataException>(() => LoadText(json));
}
