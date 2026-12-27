// Optional user settings from a JSON file. Today the file can override the speech model URL, its file name and its
// alignment heads; a missing file or a missing key keeps the default.
using System.Text.Json;
using Whisper.net;

namespace LrcEditor.Core;

/// <summary>
/// ModelHeads names the Whisper model size for the word times (DTW). It must match the model that ModelUrl gives.
/// </summary>
public sealed record AppSettings(Uri ModelUrl, string ModelFileName,
    WhisperAlignmentHeadsPreset ModelHeads = WhisperAlignmentHeadsPreset.Small)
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
            foreach (var property in doc.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("modelUrl", StringComparison.OrdinalIgnoreCase))
                    url = ParseUrl(property.Value);
                else if (property.Name.Equals("modelFileName", StringComparison.OrdinalIgnoreCase))
                    fileName = ParseFileName(property.Value);
                else if (property.Name.Equals("modelHeads", StringComparison.OrdinalIgnoreCase))
                    heads = ParseHeads(property.Value);
            }
            return new AppSettings(url, fileName, heads);
        }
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
