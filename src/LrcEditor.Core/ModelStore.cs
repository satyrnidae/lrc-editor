// Stores the Whisper speech model under the user's local app data folder and downloads it on request.
namespace LrcEditor.Core;

public sealed class ModelStore(string directory, HttpClient http)
{
    public const string FileName = "ggml-small-q5_1.bin";
    public const string Url = "https://huggingface.co/sandrohanea/whisper.net/resolve/v5/q5_1/ggml-small.bin";
    public const long ApproxBytes = 190_100_000;
    private const int ChunkBytes = 81920;

    /// <summary>
    /// A download without a length that is smaller than this is not a model, for example an error page.
    /// </summary>
    private const long MinBytesWithoutLength = 10_000_000;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LrcEditor", "models");

    public string ModelPath => Path.Combine(directory, FileName);

    public bool Exists => File.Exists(ModelPath);

    /// <summary>
    /// Downloads to a ".part" file and moves it to <see cref="ModelPath"/> when complete. On an error or a cancel the
    /// ".part" file is deleted and the exception is rethrown.
    /// </summary>
    public async Task DownloadAsync(IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        Directory.CreateDirectory(directory);
        var part = ModelPath + ".part";
        try
        {
            var expected = response.Content.Headers.ContentLength;
            var total = expected is > 0 and var length ? length : ApproxBytes;
            await using (var source = await response.Content.ReadAsStreamAsync(ct))
            await using (var target = File.Create(part))
            {
                var buffer = new byte[ChunkBytes];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    progress?.Report(Math.Min(1, (double)done / total));
                }
            }
            var size = new FileInfo(part).Length;
            if (expected is { } want && size != want)
                throw new IOException($"The download ended early ({size} of {want} bytes).");
            if (expected is null && size < MinBytesWithoutLength)
                throw new InvalidDataException($"The download is not a speech model ({size} bytes).");
            File.Move(part, ModelPath, overwrite: true);
            progress?.Report(1);
        }
        catch
        {
            File.Delete(part);
            throw;
        }
    }
}
