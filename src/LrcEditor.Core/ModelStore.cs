// Stores the Whisper speech model under the user's local app data folder and downloads it on request. The URL, the
// file name and the model size come from AppSettings.
using Whisper.net;

namespace LrcEditor.Core;

public enum ModelUpdate
{
    NotInstalled,
    UpToDate,
    UpdateAvailable,

    /// <summary>The server gives neither an ETag nor a length to compare.</summary>
    Unknown,
}

public sealed class ModelStore(string directory, HttpClient http, AppSettings? settings = null)
{
    private readonly AppSettings _settings = settings ?? AppSettings.Default;

    public const long APPROX_BYTES = 190_100_000;
    private const int CHUNK_BYTES = 81920;

    /// <summary>
    /// A download without a length that is smaller than this is not a model, for example an error page.
    /// </summary>
    private const long MIN_BYTES_WITHOUT_LENGTH = 10_000_000;

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LrcEditor", "models");

    public Uri Url => _settings.ModelUrl;

    public string ModelPath => Path.Combine(directory, _settings.ModelFileName);

    /// <summary>The model size for the word times, from the settings.</summary>
    public WhisperAlignmentHeadsPreset Heads => _settings.ModelHeads;

    public bool Exists => File.Exists(ModelPath);

    /// <summary>The ETag of the downloaded model, kept next to it, so that an update check can compare it.</summary>
    private string EtagPath => ModelPath + ".etag";

    /// <summary>
    /// Asks the server for the model headers (HEAD). If the download stored an ETag and the server sends one, the
    /// ETags are compared. Otherwise the server length is compared with the file length.
    /// </summary>
    /// <exception cref="HttpRequestException">The server answers with an error status.</exception>
    public async Task<ModelUpdate> CheckForUpdateAsync(CancellationToken ct)
    {
        if (!Exists) return ModelUpdate.NotInstalled;
        using var request = new HttpRequestMessage(HttpMethod.Head, Url);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var remoteTag = response.Headers.ETag?.ToString();
        if (remoteTag is not null && File.Exists(EtagPath))
        {
            var localTag = (await File.ReadAllTextAsync(EtagPath, ct)).Trim();
            return localTag == remoteTag ? ModelUpdate.UpToDate : ModelUpdate.UpdateAvailable;
        }
        if (response.Content.Headers.ContentLength is not { } length) return ModelUpdate.Unknown;
        return length == new FileInfo(ModelPath).Length ? ModelUpdate.UpToDate : ModelUpdate.UpdateAvailable;
    }

    /// <summary>
    /// Downloads to a temp file of its own and moves it to <see cref="ModelPath"/> when complete. On an error or a
    /// cancel the temp file is deleted and the exception is rethrown.
    /// </summary>
    public async Task DownloadAsync(IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        Directory.CreateDirectory(directory);
        DeleteStaleTempFiles();
        // Each download has its own temp file, so that a canceled run never touches the file of a newer run.
        var part = $"{ModelPath}.{Guid.NewGuid():N}.part";
        try
        {
            var expected = response.Content.Headers.ContentLength;
            var total = expected is > 0 and var length ? length : APPROX_BYTES;
            await using (var source = await response.Content.ReadAsStreamAsync(ct))
            await using (var target = File.Create(part))
            {
                var buffer = new byte[CHUNK_BYTES];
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
            if (expected is null && size < MIN_BYTES_WITHOUT_LENGTH)
                throw new InvalidDataException($"The download is not a speech model ({size} bytes).");
            // The old ETag goes before the move, and the new one is written without the cancel token after it. So a
            // cancel or a crash never leaves the old ETag next to the new model.
            File.Delete(EtagPath);
            File.Move(part, ModelPath, overwrite: true);
            if (response.Headers.ETag is { } tag)
                await File.WriteAllTextAsync(EtagPath, tag.ToString(), CancellationToken.None);
            progress?.Report(1);
        }
        catch
        {
            File.Delete(part);
            throw;
        }
    }

    /// <summary>
    /// Deletes temp files of this model that earlier downloads left, for example after the app was killed. A file that
    /// is in use belongs to a running download and stays.
    /// </summary>
    private void DeleteStaleTempFiles()
    {
        foreach (var file in Directory.EnumerateFiles(directory, Path.GetFileName(ModelPath) + ".*.part"))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A running download holds it open.
            }
        }
    }
}
