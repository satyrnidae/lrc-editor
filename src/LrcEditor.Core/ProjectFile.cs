// Saves and loads .lyricproj. Lyrics are embedded; the song is referenced by path. Version 1 is gzip-compressed JSON
// with no audio. Version 2 is a gzip-compressed tar archive: project.json first, then the song file, the
// extracted vocals and the karaoke version as their own entries.
using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;

namespace LrcEditor.Core;

public sealed record LoadedProject(string? SongPath, LyricDocument Document, string StoredSongPath,
    GridSettings? Grid = null, ProjectMedia? Media = null)
{
    /// <summary>The playback speed, always one of PlaybackSpeed.Steps.</summary>
    public double Speed { get; init; } = 1;

    /// <summary>The decoder that the times fit. Null for a file from before the app stored it.</summary>
    public SongDecoder? Decoder { get; init; }
}

/// <summary>A copy of the song in a project: its file name and its bytes. SongEmbedder makes it.</summary>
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

/// <summary>
/// Audio stored in a version 2 project. Each part can be missing. Karaoke is the song without its vocals, in stereo.
/// </summary>
public sealed record ProjectMedia(EmbeddedSong? Song = null, EmbeddedVocals? Vocals = null,
    PcmMemoryStream? Karaoke = null)
{
    public bool IsEmpty => Song is null && Vocals is null && Karaoke is null;
}

/// <summary>
/// Beat grid state stored in a project. Division is in beats, a value of DIVISIONS, or AUTO_DIVISION for
/// a size that follows the waveform zoom. A missing time signature is 4/4. Toggle snapping is an app preference
/// (AppPreferences), not part of a project; Load ignores the "snap" key of older files.
/// </summary>
public sealed record GridSettings(double Bpm, double OffsetMs, double Division, TimeSignature? Signature = null)
{
    /// <summary>
    /// The second and later tempo sections. Bpm and OffsetMs hold the first one. Null for a song with one tempo.
    /// </summary>
    public IReadOnlyList<TempoSection>? LaterSections { get; init; }

    /// <summary>The settings for a tempo map.</summary>
    public static GridSettings From(TempoMap map, double division, TimeSignature signature) =>
        new(map.Sections[0].Bpm, map.Sections[0].OffsetMs, division, signature)
        {
            LaterSections = map.Sections.Count > 1 ? [.. map.Sections.Skip(1)] : null,
        };

    /// <summary>The tempo map of valid settings.</summary>
    public TempoMap ToMap() =>
        new([new TempoSection(0, Bpm, OffsetMs), .. LaterSections ?? []], Signature.Beats);

    public TimeSignature Signature { get; init; } = Signature ?? TimeSignature.DEFAULT;

    public const double MIN_BPM = 30;
    public const double MAX_BPM = 300;

    public static readonly double[] DIVISIONS = [1, 0.5, 0.25, 0.125, 0.0625, 0.03125];

    /// <summary>The stored division of the Auto entry. AdaptiveGrid picks the size from the zoom.</summary>
    public const double AUTO_DIVISION = 0;

    /// <summary>True for the Auto entry, a division of exactly 0. A negative division is not Auto.</summary>
    public static bool IsAuto(double division) => division is AUTO_DIVISION;

    /// <summary>The BPM range matches the BPM field in the main window.</summary>
    public bool IsValid => IsValidTempo(Bpm, OffsetMs) && (DIVISIONS.Contains(Division) || IsAuto(Division))
        && AreValid(LaterSections ?? []);

    private static bool IsValidTempo(double bpm, double offsetMs) =>
        bpm is >= MIN_BPM and <= MAX_BPM && double.IsFinite(offsetMs);

    /// <summary>True if each tempo is valid and the starts ascend from above 0.</summary>
    private static bool AreValid(IReadOnlyList<TempoSection> later)
    {
        long previous = 0;
        foreach (var section in later)
        {
            if (section.StartMs <= previous || !IsValidTempo(section.Bpm, section.OffsetMs)) return false;
            previous = section.StartMs;
        }
        return true;
    }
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
    private const string VOCALS_ENTRY = "vocals.wav";
    private const string KARAOKE_ENTRY = "karaoke.wav";
    private const string FFMPEG_DECODER = "ffmpeg";
    private const string WINDOWS_DECODER = "windows";

    /// <summary>
    /// Writes version 1, or version 2 if media holds audio. The song stays referenced by path either way. The content
    /// goes to a temporary file first, so a failure leaves an existing project as it was.
    /// </summary>
    public static void Save(string projectPath, string songPath, LyricDocument doc, GridSettings? grid = null,
        ProjectMedia? media = null, double speed = 1, SongDecoder? decoder = null)
    {
        var embed = media is { IsEmpty: false } ? media : null;
        var projectDir = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var absolute = Path.GetFullPath(songPath);
        var dto = new ProjectDto
        {
            Version = embed is null ? 1 : 2,
            Song = new SongDto { RelativePath = Path.GetRelativePath(projectDir, absolute), AbsolutePath = absolute },
            Tags = new Dictionary<string, string>(doc.Tags),
            Lines = [.. doc.Lines.Select(l => new LineDto
            {
                TimeMs = l.TimeMs, Text = l.Text, WordOffsets = l.Words is { } words ? [.. words.Offsets] : null,
                WordsEnd = l.Words?.End,
            })],
            Speed = PlaybackSpeed.Same(speed, 1) ? null : speed,
            Decoder = decoder switch
            {
                SongDecoder.Ffmpeg => FFMPEG_DECODER,
                SongDecoder.Windows => WINDOWS_DECODER,
                _ => null,
            },
            BeatGrid = grid is null ? null
                : new GridDto
                {
                    Bpm = grid.Bpm, OffsetMs = grid.OffsetMs, Division = grid.Division,
                    // Always written, 4/4 too. A file from before time signatures has neither, and opens as 4/4.
                    BeatsPerBar = grid.Signature.Beats,
                    BeatUnit = grid.Signature.Unit,
                    Sections = grid.LaterSections is { Count: > 0 } later
                        ? [.. later.Select(section => new SectionDto
                        {
                            StartMs = section.StartMs, Bpm = section.Bpm, OffsetMs = section.OffsetMs,
                            RestartsBar = section.RestartsBar ? true : null,
                        })]
                        : null,
                },
            EmbeddedSong = embed?.Song is { } s
                ? new EmbeddedSongDto { FileName = s.FileName, Entry = SongEntry(s.FileName) }
                : null,
            EmbeddedVocals = embed?.Vocals is not null ? new EmbeddedAudioDto { Entry = VOCALS_ENTRY } : null,
            EmbeddedKaraoke = embed?.Karaoke is not null ? new EmbeddedAudioDto { Entry = KARAOKE_ENTRY } : null,
        };
        var temporary = Path.Combine(projectDir, $".{Guid.NewGuid():N}.lrceditor.tmp");
        try
        {
            Write(temporary, dto, embed);
            if (File.Exists(projectPath)) File.Replace(temporary, projectPath, null);
            else File.Move(temporary, projectPath);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void Write(string path, ProjectDto dto, ProjectMedia? embed)
    {
        using var file = File.Create(path);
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
        if (embed.Vocals is { } vocals) WriteEntry(tar, VOCALS_ENTRY, WavFile.ToBytes(PcmMemoryStream.FromMono(vocals.Samples, vocals.Rate)));
        if (embed.Karaoke is { } karaoke) WriteEntry(tar, KARAOKE_ENTRY, WavFile.ToBytes(karaoke));
    }

    /// <summary>
    /// The song entry is in the root of the archive. A name that another entry uses gets a prefix. Case does not count,
    /// because the archive can be unpacked on Windows. Older files have the song in a song folder, and the JSON
    /// names it.
    /// </summary>
    private static string SongEntry(string fileName) =>
        fileName.Equals(JSON_ENTRY, StringComparison.OrdinalIgnoreCase)
        || fileName.Equals(VOCALS_ENTRY, StringComparison.OrdinalIgnoreCase)
        || fileName.Equals(KARAOKE_ENTRY, StringComparison.OrdinalIgnoreCase)
            ? "song-" + fileName
            : fileName;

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
        foreach (var l in dto.Lines ?? [])
        {
            var text = l.Text ?? "";
            doc.Add(new LyricLine(l.TimeMs, text, WordTimes.Create(text, l.WordOffsets ?? [], l.WordsEnd)));
        }

        var projectDir = Path.GetDirectoryName(Path.GetFullPath(projectPath))!;
        var stored = dto.Song?.AbsolutePath ?? "";
        var resolved = FindSong(projectDir, dto.Song?.RelativePath) ?? FindSong(projectDir, stored);
        GridSettings? grid = dto.BeatGrid is { } g
            ? new GridSettings(g.Bpm, g.OffsetMs, g.Division, Signature(g.BeatsPerBar, g.BeatUnit))
            {
                LaterSections = g.Sections is { Count: > 0 } later
                    ? [.. later.Select(s => new TempoSection(s.StartMs, s.Bpm, s.OffsetMs, s.RestartsBar ?? false))]
                    : null,
            }
            : null;
        if (grid is { IsValid: false }) grid = null;
        var media = entries is null ? null : ReadMedia(dto, entries);
        return new LoadedProject(resolved, doc, stored, grid, media)
        {
            Speed = PlaybackSpeed.Steps[PlaybackSpeed.IndexOf(dto.Speed ?? 1)],
            Decoder = dto.Decoder switch
            {
                FFMPEG_DECODER => SongDecoder.Ffmpeg,
                WINDOWS_DECODER => SongDecoder.Windows,
                _ => null,
            },
        };
    }

    /// <summary>
    /// The full path of an existing song, or null. A network path counts only on the share of the project. Otherwise, a
    /// project from another person could make Windows send sign-in data to a foreign server.
    /// </summary>
    private static string? FindSong(string projectDir, string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\0')) return null;
        var full = Path.GetFullPath(Path.Combine(projectDir, path));
        // The second form is another prefix for device and network paths.
        var isNetwork = full.StartsWith(@"\\", StringComparison.Ordinal)
                        || full.StartsWith(@"\??\", StringComparison.Ordinal);
        if (isNetwork && !string.Equals(Path.GetPathRoot(full), Path.GetPathRoot(projectDir),
                StringComparison.OrdinalIgnoreCase)) return null;
        return File.Exists(full) ? full : null;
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

    /// <summary>The audio of a version 2 file. A missing entry or a bad WAV file throws.</summary>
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
            var mono = WavFile.Parse(Entry(v, "vocals"), "embedded vocals", 1);
            vocals = new EmbeddedVocals(mono.WaveFormat.SampleRate, Samples(mono));
        }
        var karaoke = dto.EmbeddedKaraoke is { } k ? WavFile.Parse(Entry(k, "karaoke"), "embedded karaoke", 2) : null;
        var media = new ProjectMedia(song, vocals, karaoke);
        return media.IsEmpty ? null : media;

        byte[] Entry(EmbeddedAudioDto audio, string name) =>
            audio.Entry is not null && entries.TryGetValue(audio.Entry, out var wav)
                ? wav
                : throw new InvalidDataException($"The embedded {name} audio has no entry.");
    }

    private static float[] Samples(PcmMemoryStream audio)
    {
        var pcm = new byte[audio.Length];
        audio.ReadExactly(pcm, 0, pcm.Length);
        var samples = new float[pcm.Length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var value = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(i * 2));
            samples[i] = value < 0 ? value / 32768f : value / 32767f;
        }
        return samples;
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

        // Written only if it is not 1.
        public double? Speed { get; init; }

        // The decoder that the times fit. Older files do not have it.
        public string? Decoder { get; init; }

        public GridDto? BeatGrid { get; init; }

        // Version 2 only. Each names its tar entry.
        public EmbeddedSongDto? EmbeddedSong { get; init; }
        public EmbeddedAudioDto? EmbeddedVocals { get; init; }
        public EmbeddedAudioDto? EmbeddedKaraoke { get; init; }
    }

    private sealed class EmbeddedSongDto
    {
        public string? FileName { get; init; }
        public string? Entry { get; init; }
    }

    private sealed class EmbeddedAudioDto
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

        // The second and later tempo sections. A file without it has one tempo.
        public List<SectionDto>? Sections { get; init; }
    }

    private sealed class SectionDto
    {
        public long StartMs { get; init; }
        public double Bpm { get; init; }
        public double OffsetMs { get; init; }

        // Written only for a bar restart.
        public bool? RestartsBar { get; init; }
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

        // One entry for each word, in ms from the line start. Null is a word without a time.
        public List<long?>? WordOffsets { get; init; }

        // The end of the last word, in ms from the line start.
        public long? WordsEnd { get; init; }
    }
}
