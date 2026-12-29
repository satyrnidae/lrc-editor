// App-level choices that the app keeps between runs, such as Toggle snapping, the volume, the layout and the
// window size. They do not go into a project.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LrcEditor.Core;

public sealed class AppPreferences
{
    private static readonly JsonSerializerOptions OPTIONS = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) },
    };

    /// <summary>True while Toggle snapping is on.</summary>
    public bool Snap { get; set; }

    /// <summary>The volume in percent. Null means full volume.</summary>
    public int? Volume { get; set; }

    /// <summary>The metronome volume in percent. Null means MetronomeClicks.NORMAL_VOLUME.</summary>
    public int? MetronomeVolume { get; set; }

    /// <summary>The dock place of the main toolbar.</summary>
    public ToolbarDock ToolbarDock { get; set; }

    /// <summary>The panels from top to bottom. Null means the default order. See PanelOrder.OrDefault.</summary>
    public IReadOnlyList<LayoutPanel>? Panels { get; set; }

    /// <summary>The height of the waveform row in pixels. Null means the starting height.</summary>
    public int? WaveformHeight { get; set; }

    /// <summary>The size of the main window in pixels while it is not maximized. Null means the default size.</summary>
    public int? WindowWidth { get; set; }

    public int? WindowHeight { get; set; }

    public bool WindowMaximized { get; set; }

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
