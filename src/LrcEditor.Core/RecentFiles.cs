// The recently opened projects and songs, newest first, kept in a JSON file in the user's local app data folder.
using System.Text.Json;

namespace LrcEditor.Core;

public sealed class RecentFiles
{
    public const int MAX_ENTRIES = 10;

    private static readonly JsonSerializerOptions OPTIONS = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly List<string> _projects = [];
    private readonly List<string> _songs = [];

    /// <summary>The recent file: recent.json next to settings.json.</summary>
    public static string DefaultPath =>
        Path.Combine(Path.GetDirectoryName(AppSettings.DefaultPath)!, "recent.json");

    public IReadOnlyList<string> Projects => _projects;

    public IReadOnlyList<string> Songs => _songs;

    public void AddProject(string path) => Push(_projects, path);

    public void AddSong(string path) => Push(_songs, path);

    /// <summary>Takes the path out of both lists. Paths ignore case, as Windows paths do.</summary>
    public void Remove(string path)
    {
        _projects.RemoveAll(p => Same(p, path));
        _songs.RemoveAll(p => Same(p, path));
    }

    /// <summary>
    /// Reads the recent file. A missing or unreadable file, or content that is not the expected shape, gives empty
    /// lists, so that a bad file never stops the app.
    /// </summary>
    public static RecentFiles Load(string path)
    {
        var recent = new RecentFiles();
        try
        {
            if (!File.Exists(path)) return recent;
            var dto = JsonSerializer.Deserialize<RecentDto>(File.ReadAllText(path), OPTIONS);
            // The file lists newest first; adding in reverse keeps that order and drops duplicates.
            foreach (var p in Enumerable.Reverse(dto?.Projects ?? [])) recent.AddLoaded(recent._projects, p);
            foreach (var s in Enumerable.Reverse(dto?.Songs ?? [])) recent.AddLoaded(recent._songs, s);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new RecentFiles();
        }
        return recent;
    }

    /// <summary>Writes the recent file and makes its folder if needed.</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(new RecentDto { Projects = _projects, Songs = _songs }, OPTIONS));
    }

    private void AddLoaded(List<string> list, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) Push(list, path);
    }

    private static void Push(List<string> list, string path)
    {
        list.RemoveAll(p => Same(p, path));
        list.Insert(0, path);
        if (list.Count > MAX_ENTRIES) list.RemoveRange(MAX_ENTRIES, list.Count - MAX_ENTRIES);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private sealed class RecentDto
    {
        public List<string>? Projects { get; init; }
        public List<string>? Songs { get; init; }
    }
}
