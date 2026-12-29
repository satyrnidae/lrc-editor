// Optional user settings from a JSON file. The file can override the speech model URL, its file name and its
// alignment heads, and it holds the Musixmatch API key for lyric lookup, the FFmpeg folder and the highlight
// color; a missing file or a missing key keeps the default.
using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Whisper.net;

namespace LrcEditor.Core;

/// <summary>
/// ModelHeads names the Whisper model size for the word times (DTW). It must match the model that ModelUrl gives.
/// </summary>
public sealed record AppSettings(Uri ModelUrl, string ModelFileName,
    WhisperAlignmentHeadsPreset ModelHeads = WhisperAlignmentHeadsPreset.Small, string? MusixmatchApiKey = null,
    LyricProvider LyricSource = LyricProvider.Lrclib, string? FfmpegFolder = null,
    Color? HighlightColor = null)
{
    public const string DEFAULT_MODEL_URL =
        "https://huggingface.co/sandrohanea/whisper.net/resolve/v5/q5_1/ggml-small.bin";

    public const string DEFAULT_MODEL_FILE_NAME = "ggml-small-q5_1.bin";

    public static AppSettings Default { get; } = new(new Uri(DEFAULT_MODEL_URL), DEFAULT_MODEL_FILE_NAME);

    /// <summary>The settings file: settings.json in the user's local app data folder for LrcEditor.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LrcEditor",
            "settings.json");

    /// <summary>
    /// Reads the settings file. Keys are "modelUrl" (an absolute http or https URL), "modelFileName" (a file name
    /// without a folder) and "modelHeads" (the model size, such as "Base", "SmallEn" or "LargeV3"). Key names and the
    /// model size ignore case. A changed model URL needs the matching model size; the default is "Small".
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not valid JSON, or a value is not valid.</exception>
    public static AppSettings Load(string path)
    {
        if (!File.Exists(path)) return Default;
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is not valid JSON: {ex.Message}", ex);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{Path.GetFileName(path)} must hold a JSON object.");
            var url = Default.ModelUrl;
            var fileName = Default.ModelFileName;
            var heads = Default.ModelHeads;
            string? musixmatchKey = null;
            string? ffmpegFolder = null;
            Color? highlight = null;
            var source = Default.LyricSource;
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("lyricSource", StringComparison.OrdinalIgnoreCase))
                    source = ParseLyricSource(property.Value);
                else
                if (property.Name.Equals("modelUrl", StringComparison.OrdinalIgnoreCase))
                    url = ParseUrl(property.Value);
                else if (property.Name.Equals("modelFileName", StringComparison.OrdinalIgnoreCase))
                    fileName = ParseFileName(property.Value);
                else if (property.Name.Equals("modelHeads", StringComparison.OrdinalIgnoreCase))
                    heads = ParseHeads(property.Value);
                else if (property.Name.Equals("musixmatchApiKey", StringComparison.OrdinalIgnoreCase))
                    musixmatchKey = ParseApiKey(property.Value);
                else if (property.Name.Equals("ffmpegFolder", StringComparison.OrdinalIgnoreCase))
                    ffmpegFolder = ParseFolder(property.Value);
                else if (property.Name.Equals("highlightColor", StringComparison.OrdinalIgnoreCase))
                    highlight = ParseColor(property.Value);
            }
            return new AppSettings(url, fileName, heads, musixmatchKey, source, ffmpegFolder, highlight);
        }
    }

    /// <summary>
    /// Sets the "lyricSource" key in the settings file ("Musixmatch" or "Lrclib") and keeps every other key. A missing
    /// file is created.
    /// </summary>
    /// <exception cref="InvalidDataException">The existing file is not a JSON object.</exception>
    public static void SaveLyricSource(string path, LyricProvider source)
    {
        var root = ReadSettingsObject(path);
        foreach (var name in root.Select(p => p.Key)
                     .Where(n => n.Equals("lyricSource", StringComparison.OrdinalIgnoreCase)).ToList())
            root.Remove(name);
        root["lyricSource"] = source.ToString();
        WriteSettingsObject(path, root);
    }

    private static LyricProvider ParseLyricSource(JsonElement value)
    {
        var name = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var match = Enum.GetNames<LyricProvider>()
            .Where(n => n.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (match.Count == 1) return Enum.Parse<LyricProvider>(match[0]);
        throw new InvalidDataException("lyricSource must be Musixmatch or Lrclib.");
    }

    private static string ParseApiKey(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
            return value.GetString()!.Trim();
        throw new InvalidDataException("musixmatchApiKey must be a non-empty string.");
    }

    /// <summary>
    /// Sets or removes the "musixmatchApiKey" key in the settings file and keeps every other key. A null or blank key
    /// removes the key. A missing file is created.
    /// </summary>
    /// <exception cref="InvalidDataException">The existing file is not a JSON object.</exception>
    public static void SaveMusixmatchApiKey(string path, string? key) => SaveText(path, "musixmatchApiKey", key);

    /// <summary>
    /// Sets or removes the "ffmpegFolder" key in the settings file and keeps every other key. A null or blank folder
    /// removes the key. A missing file is created.
    /// </summary>
    /// <exception cref="InvalidDataException">The existing file is not a JSON object.</exception>
    public static void SaveFfmpegFolder(string path, string? folder) => SaveText(path, "ffmpegFolder", folder);

    /// <summary>
    /// Sets the "highlightColor" key in the settings file, as #RRGGBB, and keeps every other key. Null removes the key,
    /// and the app then uses the Windows color. A missing file is created.
    /// </summary>
    /// <exception cref="InvalidDataException">The existing file is not a JSON object.</exception>
    public static void SaveHighlightColor(string path, Color? color) =>
        SaveText(path, "highlightColor", color is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : null);

    private static Color ParseColor(JsonElement value)
    {
        var text = value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
        if (text.Length == 7 && text[0] == '#' && int.TryParse(text.AsSpan(1), NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out var rgb))
            return Color.FromArgb(rgb >> 16, (rgb >> 8) & 0xFF, rgb & 0xFF);
        throw new InvalidDataException("highlightColor must be a color in the form #RRGGBB.");
    }

    private static void SaveText(string path, string key, string? value)
    {
        var root = ReadSettingsObject(path);
        foreach (var name in root.Select(p => p.Key)
                     .Where(n => n.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList())
            root.Remove(name);
        if (!string.IsNullOrWhiteSpace(value)) root[key] = value.Trim();
        WriteSettingsObject(path, root);
    }

    private static string ParseFolder(JsonElement value)
    {
        var folder = value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
        if (Path.IsPathFullyQualified(folder)) return folder;
        throw new InvalidDataException("ffmpegFolder must be a full folder path.");
    }

    /// <summary>
    /// Reads the settings file as a JSON object. A missing file gives an empty object. If the file has a key twice, the
    /// last value counts, as in Load.
    /// </summary>
    private static JsonObject ReadSettingsObject(string path)
    {
        if (!File.Exists(path)) return new JsonObject();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"{Path.GetFileName(path)} must hold a JSON object.");
            // JsonNode.Parse gives an object that throws on a key that is there twice.
            var root = new JsonObject();
            foreach (var property in doc.RootElement.EnumerateObject())
                root[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            return root;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is not valid JSON: {ex.Message}", ex);
        }
    }

    private static void WriteSettingsObject(string path, JsonObject root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static Uri ParseUrl(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String
            && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
            return uri;
        throw new InvalidDataException("modelUrl must be an absolute http or https URL.");
    }

    /// <summary>
    /// The presets that do not name a model size. None, Custom and NTopMost need more options, so they are refused.
    /// </summary>
    private static readonly WhisperAlignmentHeadsPreset[] NOT_A_MODEL_SIZE =
        [WhisperAlignmentHeadsPreset.None, WhisperAlignmentHeadsPreset.Custom, WhisperAlignmentHeadsPreset.NTopMost];

    private static WhisperAlignmentHeadsPreset ParseHeads(JsonElement value)
    {
        var name = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        // A name only: Enum.TryParse alone also accepts numbers.
        var match = Enum.GetValues<WhisperAlignmentHeadsPreset>().Except(NOT_A_MODEL_SIZE)
            .Where(p => p.ToString().Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (match.Count == 1) return match[0];
        throw new InvalidDataException("modelHeads must be a Whisper model size, such as Base, SmallEn or LargeV3.");
    }

    private static string ParseFileName(JsonElement value)
    {
        var name = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (!string.IsNullOrWhiteSpace(name) && Path.GetFileName(name) == name
            && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name is not ("." or ".."))
            return name;
        throw new InvalidDataException("modelFileName must be a file name without a folder.");
    }
}
