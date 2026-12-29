// Writes and reads 16-bit PCM WAV files, for the audio entries of a project and for the audio exports.
using System.Buffers.Binary;
using NAudio.Wave;

namespace LrcEditor.Core;

public static class WavFile
{
    private const int HEADER_BYTES = 44;
    private const int RIFF_BYTES = 8;
    private const int BUFFER_BYTES = 1 << 16;

    /// <summary>Writes the audio from its start. The position of the given stream does not change.</summary>
    /// <exception cref="IOException">The audio is too long, or the file cannot be written.</exception>
    public static void Save(string path, PcmMemoryStream audio)
    {
        // The check comes first, so that an existing file stays as it is.
        if (audio.Length > uint.MaxValue - (HEADER_BYTES - RIFF_BYTES))
            throw new IOException("The audio is too long for a WAV file. The limit is 4 GB.");
        using var file = File.Create(path);
        Write(file, audio);
    }

    /// <summary>The WAV file as bytes.</summary>
    public static byte[] ToBytes(PcmMemoryStream audio)
    {
        var wav = new byte[checked(HEADER_BYTES + (int)audio.Length)];
        using var stream = new MemoryStream(wav);
        Write(stream, audio);
        return wav;
    }

    /// <summary>
    /// Reads a file with the given channel count. Chunks other than "fmt " and "data" are skipped. Any other layout
    /// throws. The name goes into the error text.
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes are not such a file.</exception>
    public static PcmMemoryStream Parse(ReadOnlySpan<byte> wav, string name, int channels)
    {
        if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException($"The {name} audio is not a WAV file.");
        var rate = 0;
        var at = 12;
        while (at + RIFF_BYTES <= wav.Length)
        {
            var id = wav.Slice(at, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(wav[(at + 4)..]);
            var body = at + RIFF_BYTES;
            if (size < 0 || size > wav.Length - body)
                throw new InvalidDataException($"The {name} audio has a chunk past the end of the file.");
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || BinaryPrimitives.ReadInt16LittleEndian(wav[body..]) != 1
                    || BinaryPrimitives.ReadInt16LittleEndian(wav[(body + 2)..]) != channels
                    || BinaryPrimitives.ReadInt16LittleEndian(wav[(body + 14)..]) != 16)
                    throw new InvalidDataException($"The {name} audio is not 16-bit PCM with {channels} channel(s).");
                rate = BinaryPrimitives.ReadInt32LittleEndian(wav[(body + 4)..]);
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (rate <= 0) throw new InvalidDataException($"The {name} audio has no valid format chunk.");
                return PcmMemoryStream.FromPcm16(wav.Slice(body, size - size % 2), rate, channels);
            }
            // RIFF chunks are padded to an even length.
            at = body + size + (size & 1);
        }
        throw new InvalidDataException($"The {name} audio has no data chunk.");
    }

    private static void Write(Stream target, PcmMemoryStream audio)
    {
        WaveFormat format = audio.WaveFormat;
        var dataBytes = checked((uint)audio.Length);
        Span<byte> header = stackalloc byte[HEADER_BYTES];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], checked(HEADER_BYTES - RIFF_BYTES + dataBytes));
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], (short)format.Channels);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], format.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], format.SampleRate * format.BlockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], (short)format.BlockAlign);
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[40..], dataBytes);
        target.Write(header);
        audio.Share().CopyTo(target, BUFFER_BYTES);
    }
}
