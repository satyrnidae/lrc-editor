// App-level choices that the app keeps between runs, such as Toggle snapping. They do not go into a project.
using System.Text.Json;

namespace LrcEditor.Core;

public sealed class AppPreferences
{
    private static readonly JsonSerializerOptions OPTIONS = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>True while Toggle snapping is on.</summary>
    public bool Snap { get; set; }

    /// <summary>The preferences file: preferences.json next to settings.json.</summary>
    public static string DefaultPath =>
        Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "preferences.json");

    /// <summary>
    /// Reads the preferences file. A missing or unreadable file, or content of the wrong shape, gives the defaults,
    /// so that a bad file never stops the app.
    /// </summary>
    public static AppPreferences Load(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(path), OPTIONS) ?? new AppPreferences()
                : new AppPreferences();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppPreferences();
        }
    }

    /// <summary>Writes the preferences file and makes its folder if needed.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, OPTIONS));
    }
}
