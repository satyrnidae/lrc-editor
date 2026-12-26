// Saves and loads .lyricproj as gzip-compressed JSON (version 1).
// Lyrics are embedded; the song is referenced by path.
using System.IO.Compression;
using System.Text.Json;

namespace LrcEditor.Core;

public sealed record LoadedProject(string? SongPath, LyricDocument Document, string StoredSongPath,
    GridSettings? Grid = null);

/// <summary>
/// Beat grid state stored in a project. Division is in beats: 1, 0.5, 0.25, 0.125 or 0.0625, or AUTO_DIVISION for
/// a size that follows the waveform zoom. A missing time signature is 4/4.
/// </summary>
public sealed record GridSettings(double Bpm, double OffsetMs, double Division, bool Snap,
    TimeSignature? Signature = null)
{
    public TimeSignature Signature { get; init; } = Signature ?? TimeSignature.DEFAULT;

    public const double MIN_BPM = 30;
    public const double MAX_BPM = 300;

    public static readonly double[] DIVISIONS = [1, 0.5, 0.25, 0.125, 0.0625];

    /// <summary>The stored division of the Auto entry. AdaptiveGrid picks the size from the zoom.</summary>
    public const double AUTO_DIVISION = 0;

    /// <summary>True for the Auto entry, a division of exactly 0. A negative division is not Auto.</summary>
    public static bool IsAuto(double division) => division is AUTO_DIVISION;

    /// <summary>The BPM range matches the BPM field in the main window.</summary>
    public bool IsValid => Bpm is >= MIN_BPM and <= MAX_BPM && double.IsFinite(OffsetMs)
        && (DIVISIONS.Contains(Division) || IsAuto(Division));
}

public static class ProjectFile
{
    private static readonly JsonSerializerOptions OPTIONS = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static void Save(string projectPath, string songPath, LyricDocument doc, GridSettings? grid = null)
    {
        var projectDir = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var absolute = Path.GetFullPath(songPath);
        var dto = new ProjectDto
        {
            Version = 1,
            Song = new SongDto { RelativePath = Path.GetRelativePath(projectDir, absolute), AbsolutePath = absolute },
            Tags = new Dictionary<string, string>(doc.Tags),
            Lines = [.. doc.Lines.Select(l => new LineDto { TimeMs = l.TimeMs, Text = l.Text })],
            BeatGrid = grid is null ? null
                : new GridDto
                {
                    Bpm = grid.Bpm, OffsetMs = grid.OffsetMs, Division = grid.Division, Snap = grid.Snap,
                    // 4/4 is not written, so that files from before time signatures stay the same.
                    BeatsPerBar = grid.Signature == TimeSignature.DEFAULT ? null : grid.Signature.Beats,
                    BeatUnit = grid.Signature == TimeSignature.DEFAULT ? null : grid.Signature.Unit,
                },
        };
        using var file = File.Create(projectPath);
        using var gz = new GZipStream(file, CompressionLevel.Optimal);
        JsonSerializer.Serialize(gz, dto, OPTIONS);
    }

    /// <summary>Loads gzip JSON. A file without the gzip signature (1F 8B) loads as plain JSON.</summary>
    public static LoadedProject Load(string projectPath)
    {
        var bytes = File.ReadAllBytes(projectPath);
        Stream stream = new MemoryStream(bytes);
        if (bytes is [0x1F, 0x8B, ..])
            stream = new GZipStream(stream, CompressionMode.Decompress);
        ProjectDto? parsed;
        using (stream) parsed = JsonSerializer.Deserialize<ProjectDto>(stream, OPTIONS);
        var dto = parsed ?? throw new InvalidDataException("Project file is empty.");
        if (dto.Version != 1) throw new InvalidDataException($"Unsupported project version {dto.Version}.");

        var doc = new LyricDocument();
        foreach (var (k, v) in dto.Tags ?? []) doc.Tags[k] = v;
        foreach (var l in dto.Lines ?? []) doc.Add(l.TimeMs, l.Text ?? "");

        var projectDir = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var stored = dto.Song?.AbsolutePath ?? "";
        string? resolved = null;
        if (!string.IsNullOrEmpty(dto.Song?.RelativePath))
        {
            var candidate = Path.GetFullPath(Path.Combine(projectDir, dto.Song.RelativePath));
            if (File.Exists(candidate)) resolved = candidate;
        }
        if (resolved is null && stored.Length > 0 && File.Exists(stored)) resolved = stored;
        GridSettings? grid = dto.BeatGrid is { } g
            ? new GridSettings(g.Bpm, g.OffsetMs, g.Division, g.Snap, Signature(g.BeatsPerBar, g.BeatUnit))
            : null;
        if (grid is { IsValid: false }) grid = null;
        return new LoadedProject(resolved, doc, stored, grid);
    }

    /// <summary>A stored time signature, or 4/4 if it is missing or out of range.</summary>
    private static TimeSignature Signature(int? beats, int? unit) =>
        beats is { } b && unit is { } u && TimeSignature.IsValid(b, u) ? new TimeSignature(b, u) : TimeSignature.DEFAULT;

    private sealed class ProjectDto
    {
        public int Version { get; init; }
        public SongDto? Song { get; init; }
        public Dictionary<string, string>? Tags { get; init; }
        public List<LineDto>? Lines { get; init; }

        public GridDto? BeatGrid { get; init; }
    }

    private sealed class GridDto
    {
        public double Bpm { get; init; }
        public double OffsetMs { get; init; }
        public double Division { get; init; }
        public bool Snap { get; init; }
        public int? BeatsPerBar { get; init; }
        public int? BeatUnit { get; init; }
    }

    private sealed class SongDto
    {
        public string? RelativePath { get; init; }
        public string? AbsolutePath { get; init; }
    }

    private sealed class LineDto
    {
        public long TimeMs { get; init; }
        public string? Text { get; init; }
    }
}
