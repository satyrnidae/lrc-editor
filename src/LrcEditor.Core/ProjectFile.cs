// Saves and loads .lyricproj. Lyrics are embedded; the song is referenced by path. Version 1 is gzip-compressed JSON
// with no audio. Version 2 is a gzip-compressed tar archive: project.json first, then the song file and the
// extracted vocals as their own entries.
using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;

namespace LrcEditor.Core;

public sealed record LoadedProject(string? SongPath, LyricDocument Document, string StoredSongPath,
    GridSettings? Grid = null, ProjectMedia? Media = null);

/// <summary>A copy of the song file in a project: its file name and its bytes, unchanged.</summary>
public sealed record EmbeddedSong
{
    public EmbeddedSong(string fileName, byte[] data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        FileName = fileName;
        Data = data;
    }

    public string FileName { get; }

    public byte[] Data { get; }
}

/// <summary>Extracted vocals in a project: mono samples at Rate. The file stores them as 16-bit PCM.</summary>
public sealed record EmbeddedVocals(int Rate, float[] Samples);

/// <summary>Audio stored in a version 2 project. Either part can be missing.</summary>
public sealed record ProjectMedia(EmbeddedSong? Song = null, EmbeddedVocals? Vocals = null)
{
    public bool IsEmpty => Song is null && Vocals is null;
}

/// <summary>
/// Beat grid state stored in a project. Division is in beats: 1, 0.5, 0.25, 0.125 or 0.0625, or AUTO_DIVISION for
/// a size that follows the waveform zoom. A missing time signature is 4/4. Toggle snapping is an app preference
/// (AppPreferences), not part of a project; Load ignores the "snap" key of older files.
/// </summary>
public sealed record GridSettings(double Bpm, double OffsetMs, double Division, TimeSignature? Signature = null)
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

    private const string JSON_ENTRY = "project.json";
    private const string SONG_FOLDER = "song/";
    private const string VOCALS_ENTRY = "vocals.wav";

    /// <summary>
    /// Writes version 1, or version 2 if media holds a song or vocals. The song stays referenced by path either way.
    /// </summary>
    public static void Save(string projectPath, string songPath, LyricDocument doc, GridSettings? grid = null,
        ProjectMedia? media = null)
    {
        var embed = media is { IsEmpty: false } ? media : null;
        var projectDir = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var absolute = Path.GetFullPath(songPath);
        var dto = new ProjectDto
        {
            Version = embed is null ? 1 : 2,
            Song = new SongDto { RelativePath = Path.GetRelativePath(projectDir, absolute), AbsolutePath = absolute },
            Tags = new Dictionary<string, string>(doc.Tags),
            Lines = [.. doc.Lines.Select(l => new LineDto { TimeMs = l.TimeMs, Text = l.Text })],
            BeatGrid = grid is null ? null
                : new GridDto
                {
                    Bpm = grid.Bpm, OffsetMs = grid.OffsetMs, Division = grid.Division,
                    // Always written, 4/4 too. A file from before time signatures has neither, and opens as 4/4.
                    BeatsPerBar = grid.Signature.Beats,
                    BeatUnit = grid.Signature.Unit,
                },
            EmbeddedSong = embed?.Song is { } s
                ? new EmbeddedSongDto { FileName = s.FileName, Entry = SONG_FOLDER + s.FileName }
                : null,
            EmbeddedVocals = embed?.Vocals is not null ? new EmbeddedVocalsDto { Entry = VOCALS_ENTRY } : null,
        };
        using var file = File.Create(projectPath);
        using var gz = new GZipStream(file, CompressionLevel.Optimal);
        if (embed is null)
        {
            JsonSerializer.Serialize(gz, dto, OPTIONS);
            return;
        }
        using var tar = new TarWriter(gz);
        // The JSON comes first, so that a reader learns the layout before the large audio entries.
        WriteEntry(tar, JSON_ENTRY, JsonSerializer.SerializeToUtf8Bytes(dto, OPTIONS));
        if (embed.Song is { } song) WriteEntry(tar, dto.EmbeddedSong!.Entry!, song.Data);
        if (embed.Vocals is { } vocals) WriteEntry(tar, VOCALS_ENTRY, ToWav(vocals));
    }

    private static void WriteEntry(TarWriter tar, string name, byte[] data)
    {
        using var stream = new MemoryStream(data, false);
        tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = stream });
    }

    /// <summary>
    /// Loads version 1 JSON or a version 2 tar archive, each gzip-compressed. A file without the gzip signature
    /// (1F 8B) loads without decompression.
    /// </summary>
    public static LoadedProject Load(string projectPath)
    {
        var content = File.ReadAllBytes(projectPath);
        if (content is [0x1F, 0x8B, ..])
        {
            using var gz = new GZipStream(new MemoryStream(content), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            gz.CopyTo(plain);
            content = plain.ToArray();
        }
        Dictionary<string, byte[]>? entries = null;
        ProjectDto? parsed;
        if (IsTar(content))
        {
            entries = ReadTar(content);
            parsed = JsonSerializer.Deserialize<ProjectDto>(entries[JSON_ENTRY], OPTIONS);
        }
        else
        {
            parsed = JsonSerializer.Deserialize<ProjectDto>(content, OPTIONS);
        }
        var dto = parsed ?? throw new InvalidDataException("Project file is empty.");
        if (dto.Version is not (1 or 2))
            throw new InvalidDataException($"Unsupported project version {dto.Version}.");
        if (dto.Version == 2 != entries is not null)
            throw new InvalidDataException("Only a version 2 project is a tar archive, and it must be one.");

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
            ? new GridSettings(g.Bpm, g.OffsetMs, g.Division, Signature(g.BeatsPerBar, g.BeatUnit))
            : null;
        if (grid is { IsValid: false }) grid = null;
        var media = entries is null ? null : ReadMedia(dto, entries);
        return new LoadedProject(resolved, doc, stored, grid, media);
    }

    /// <summary>
    /// True if the bytes start with a tar header: "ustar" at offset 257. JSON starts with "{" or white space, and a
    /// tar header starts with the entry name, so lyric text at offset 257 does not count.
    /// </summary>
    private static bool IsTar(byte[] content) =>
        content.Length >= 512 && content[0] is not ((byte)'{' or (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'
            or 0xEF) && content.AsSpan(257, 5).SequenceEqual("ustar"u8);

    /// <summary>Reads every file entry. The first entry must be project.json.</summary>
    private static Dictionary<string, byte[]> ReadTar(byte[] content)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var reader = new TarReader(new MemoryStream(content));
        while (reader.GetNextEntry() is { } entry)
        {
            if (entries.Count == 0 && entry.Name != JSON_ENTRY)
                throw new InvalidDataException($"The first entry of the project is {entry.Name}, not {JSON_ENTRY}.");
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
            using var data = new MemoryStream();
            entry.DataStream?.CopyTo(data);
            entries[entry.Name] = data.ToArray();
        }
        if (entries.Count == 0) throw new InvalidDataException("The project archive is empty.");
        return entries;
    }

    /// <summary>The audio of a version 2 file. A missing entry or a bad vocal file throws.</summary>
    private static ProjectMedia? ReadMedia(ProjectDto dto, Dictionary<string, byte[]> entries)
    {
        EmbeddedSong? song = null;
        if (dto.EmbeddedSong is { } s)
        {
            if (string.IsNullOrWhiteSpace(s.FileName) || s.Entry is null || !entries.TryGetValue(s.Entry, out var data))
                throw new InvalidDataException("The embedded song has no file name or no entry.");
            song = new EmbeddedSong(Path.GetFileName(s.FileName), data);
        }
        EmbeddedVocals? vocals = null;
        if (dto.EmbeddedVocals is { } v)
        {
            if (v.Entry is null || !entries.TryGetValue(v.Entry, out var wav))
                throw new InvalidDataException("The embedded vocals have no entry.");
            vocals = FromWav(wav);
        }
        var media = new ProjectMedia(song, vocals);
        return media.IsEmpty ? null : media;
    }

    /// <summary>A 16-bit mono PCM WAV file of the samples.</summary>
    private static byte[] ToWav(EmbeddedVocals vocals)
    {
        var dataBytes = vocals.Samples.Length * 2;
        var wav = new byte[44 + dataBytes];
        var span = wav.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], 36 + dataBytes);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], vocals.Rate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], vocals.Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], dataBytes);
        for (var i = 0; i < vocals.Samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(span[(44 + i * 2)..], PcmRecorder.ToShort(vocals.Samples[i]));
        return wav;
    }

    /// <summary>
    /// Reads a 16-bit mono PCM WAV file. Chunks other than "fmt " and "data" are skipped. Any other layout throws.
    /// </summary>
    private static EmbeddedVocals FromWav(byte[] wav)
    {
        var span = wav.AsSpan();
        if (span.Length < 12 || !span[..4].SequenceEqual("RIFF"u8) || !span[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException("The embedded vocals are not a WAV file.");
        var rate = 0;
        var at = 12;
        while (at + 8 <= span.Length)
        {
            var id = span.Slice(at, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(span[(at + 4)..]);
            var body = at + 8;
            if (size < 0 || body + size > span.Length)
                throw new InvalidDataException("The embedded vocals have a chunk past the end of the file.");
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || BinaryPrimitives.ReadInt16LittleEndian(span[body..]) != 1
                    || BinaryPrimitives.ReadInt16LittleEndian(span[(body + 2)..]) != 1
                    || BinaryPrimitives.ReadInt16LittleEndian(span[(body + 14)..]) != 16)
                    throw new InvalidDataException("The embedded vocals are not 16-bit mono PCM.");
                rate = BinaryPrimitives.ReadInt32LittleEndian(span[(body + 4)..]);
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (rate <= 0) throw new InvalidDataException("The embedded vocals have no valid format chunk.");
                var samples = new float[size / 2];
                for (var i = 0; i < samples.Length; i++)
                {
                    var value = BinaryPrimitives.ReadInt16LittleEndian(span[(body + i * 2)..]);
                    samples[i] = value < 0 ? value / 32768f : value / 32767f;
                }
                return new EmbeddedVocals(rate, samples);
            }
            // RIFF chunks are padded to an even length.
            at = body + size + (size & 1);
        }
        throw new InvalidDataException("The embedded vocals have no data chunk.");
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

        // Version 2 only. Each names its tar entry.
        public EmbeddedSongDto? EmbeddedSong { get; init; }
        public EmbeddedVocalsDto? EmbeddedVocals { get; init; }
    }

    private sealed class EmbeddedSongDto
    {
        public string? FileName { get; init; }
        public string? Entry { get; init; }
    }

    private sealed class EmbeddedVocalsDto
    {
        public string? Entry { get; init; }
    }

    private sealed class GridDto
    {
        public double Bpm { get; init; }
        public double OffsetMs { get; init; }
        public double Division { get; init; }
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
