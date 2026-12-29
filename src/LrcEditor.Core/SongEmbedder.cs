// Makes the copy of a song for a version 2 project. With FFmpeg, the copy is a PCM WAV file, so that every computer can
// play it at exactly the same times. Without FFmpeg, it is the song file itself.
using System.Text;

namespace LrcEditor.Core;

public static class SongEmbedder
{
    /// <summary>A longer PCM copy needs too much memory in a save and in a load. The song file is then used.</summary>
    public const long MAX_PCM_BYTES = 512L << 20;

    private const string WAV = ".wav";
    private const int HEADER_BYTES = 44;
    private const int BUFFER_SAMPLES = 1 << 16;

    /// <summary>
    /// Reads the song at path. FileName is the name to store. A PCM copy gets the extension .wav. Else the name gets
    /// the extension of path, because path can be a copy in another format. A WAV file stays as it is. If the song
    /// cannot be converted, the result is the song file.
    /// </summary>
    /// <exception cref="IOException">The song file cannot be read.</exception>
    public static EmbeddedSong Read(string path, string fileName, FfmpegTools? tools, long maxBytes = MAX_PCM_BYTES)
    {
        if (tools is not null && !HasWavName(path))
        {
            try
            {
                if (ToPcm(path, tools, maxBytes) is { } wav)
                    return new EmbeddedSong(Path.ChangeExtension(fileName, WAV), wav);
            }
            catch (Exception)
            {
                // The song file is a full replacement for the PCM copy.
            }
        }
        return new EmbeddedSong(Path.ChangeExtension(fileName, Path.GetExtension(path)), File.ReadAllBytes(path));
    }

    /// <summary>True if the file name has the extension .wav.</summary>
    public static bool HasWavName(string path) =>
        Path.GetExtension(path).Equals(WAV, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A WAV file with the samples that playback uses, and with the tags of the song. It has 24 bits if the song has
    /// more than 16, else 16 bits. Null if it is longer than maxBytes.
    /// </summary>
    private static byte[]? ToPcm(string path, FfmpegTools tools, long maxBytes)
    {
        var bytes = tools.Probe(path).Bits > 16 ? 3 : 2;
        using var reader = AudioReader.Open(path, () => tools);
        var format = reader.Samples.WaveFormat;
        var expected = HEADER_BYTES + reader.TotalFrames * format.Channels * bytes;
        if (expected > maxBytes) return null;

        // The tags can make the file a little longer.
        using var file = new MemoryStream((int)expected + BUFFER_SAMPLES);
        file.SetLength(HEADER_BYTES);
        file.Position = HEADER_BYTES;
        var samples = new float[BUFFER_SAMPLES - BUFFER_SAMPLES % format.Channels];
        var pcm = new byte[samples.Length * bytes];
        int read;
        while ((read = reader.Samples.Read(samples)) > 0)
        {
            ToBytes(samples.AsSpan(0, read), pcm, bytes);
            file.Write(pcm, 0, read * bytes);
            if (file.Length > maxBytes) return null;
        }
        var dataBytes = (int)file.Length - HEADER_BYTES;
        if (dataBytes == 0) throw new InvalidDataException("The song has no sound.");
        // RIFF chunks are padded to an even length.
        if (dataBytes % 2 != 0) file.WriteByte(0);
        WriteHeader(file, format.SampleRate, format.Channels, bytes, dataBytes);
        CopyTags(path, file);
        return file.ToArray();
    }

    /// <summary>Full scale is a power of 2, as in FFmpeg, so that lossless songs keep their exact samples.</summary>
    private static void ToBytes(ReadOnlySpan<float> samples, Span<byte> pcm, int bytes)
    {
        var scale = 1 << (bytes * 8 - 1);
        for (var i = 0; i < samples.Length; i++)
        {
            var sample = float.IsFinite(samples[i]) ? samples[i] : 0;
            var value = (int)Math.Clamp(Math.Round((double)sample * scale), -scale, scale - 1);
            for (var b = 0; b < bytes; b++) pcm[i * bytes + b] = (byte)(value >> (8 * b));
        }
    }

    private static void WriteHeader(MemoryStream file, int rate, int channels, int bytes, int dataBytes)
    {
        file.Position = 0;
        using var writer = new BinaryWriter(file, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write((int)file.Length - 8);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(rate);
        writer.Write(rate * channels * bytes);
        writer.Write((short)(channels * bytes));
        writer.Write((short)(bytes * 8));
        writer.Write("data"u8);
        writer.Write(dataBytes);
    }

    /// <summary>
    /// Copies the text tags and the lyrics, because the export and the lyrics lookup read them from the song. Synced
    /// lyrics become LRC text. A song without readable tags gives a copy without tags.
    /// </summary>
    private static void CopyTags(string path, MemoryStream wav)
    {
        TagLib.File song;
        try
        {
            song = TagLib.File.Create(path);
        }
        catch (Exception ex) when (ex is TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
        {
            return;
        }
        using (song)
        {
            using var copy = TagLib.File.Create(new MemoryFile(wav));
            song.Tag.CopyTo(copy.Tag, true);
            copy.Tag.Lyrics = LyricTagWriter.ReadAny(song);
            copy.Save();
        }
    }

    /// <summary>Lets TagLib# change a WAV file in memory. The stream stays open.</summary>
    private sealed class MemoryFile(MemoryStream stream) : TagLib.File.IFileAbstraction
    {
        public string Name => "song" + WAV;

        public Stream ReadStream => stream;

        public Stream WriteStream => stream;

        public void CloseStream(Stream closed)
        {
        }
    }
}
