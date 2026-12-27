// Tests for ModelStore: the model download writes a .part file and moves it into place only when complete.
using System.Net;
using System.Runtime.CompilerServices;

namespace LrcEditor.Core.Tests;

public sealed class ModelStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lrc-model-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private ModelStore Store(HttpMessageHandler handler) => new(_dir, new HttpClient(handler));

    private string[] Files() => Directory.Exists(_dir) ? Directory.GetFiles(_dir) : [];

    [Fact]
    public async Task Download_UsesSettingsUrlAndFileName()
    {
        Uri? requested = null;
        var handler = new FakeHandler(() => new ByteArrayContent(new byte[1000]), onRequest: r => requested = r);
        var settings = new AppSettings(new Uri("https://example.test/m/ggml-medium.bin"), "ggml-medium.bin");
        var store = new ModelStore(_dir, new HttpClient(handler), settings);
        await store.DownloadAsync(null, CancellationToken.None);
        Assert.Equal(settings.ModelUrl, requested);
        Assert.Equal(Path.Combine(_dir, "ggml-medium.bin"), store.ModelPath);
        Assert.True(store.Exists);
    }

    [Fact]
    public async Task CheckForUpdate_NotInstalled_ReturnsNotInstalled()
    {
        var handler = new FakeHandler(() => new ByteArrayContent(new byte[1000]));
        Assert.Equal(ModelUpdate.NotInstalled, await Store(handler).CheckForUpdateAsync(CancellationToken.None));
        Assert.Empty(handler.Methods);
    }

    [Fact]
    public async Task CheckForUpdate_SameEtag_UpToDate()
    {
        var handler = new FakeHandler(() => new ByteArrayContent(new byte[1000]), etag: () => "\"v1\"");
        var store = Store(handler);
        await store.DownloadAsync(null, CancellationToken.None);
        Assert.Equal(ModelUpdate.UpToDate, await store.CheckForUpdateAsync(CancellationToken.None));
        Assert.Equal(HttpMethod.Head, handler.Methods[^1]);
    }

    [Fact]
    public async Task CheckForUpdate_NewEtag_UpdateAvailable()
    {
        // The server tag changes after the download.
        var tag = new StrongBox<string>("\"v1\"");
        var store = Store(new FakeHandler(() => new ByteArrayContent(new byte[1000]), etag: () => tag.Value));
        await store.DownloadAsync(null, CancellationToken.None);
        tag.Value = "\"v2\"";
        Assert.Equal(ModelUpdate.UpdateAvailable, await store.CheckForUpdateAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(1000, ModelUpdate.UpToDate)]
    [InlineData(2000, ModelUpdate.UpdateAvailable)]
    public async Task CheckForUpdate_NoEtag_ComparesLength(int remoteBytes, ModelUpdate expected)
    {
        // The server length changes after the download.
        var bytes = new StrongBox<int>(1000);
        var store = Store(new FakeHandler(() => new ByteArrayContent(new byte[bytes.Value])));
        await store.DownloadAsync(null, CancellationToken.None);
        bytes.Value = remoteBytes;
        Assert.Equal(expected, await store.CheckForUpdateAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CheckForUpdate_NoEtagNoLength_Unknown()
    {
        // The server stops sending a length after the download.
        var withLength = new StrongBox<bool>(true);
        var store = Store(new FakeHandler(() => withLength.Value
            ? new ByteArrayContent(new byte[1000])
            : new StreamContent(new FailingStream(int.MaxValue, new IOException()))));
        await store.DownloadAsync(null, CancellationToken.None);
        withLength.Value = false;
        Assert.Equal(ModelUpdate.Unknown, await store.CheckForUpdateAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CheckForUpdate_ServerError_Throws()
    {
        await Store(new FakeHandler(() => new ByteArrayContent(new byte[1000]))).DownloadAsync(null,
            CancellationToken.None);
        var failing = Store(new FakeHandler(() => new ByteArrayContent([]), HttpStatusCode.NotFound));
        await Assert.ThrowsAsync<HttpRequestException>(() => failing.CheckForUpdateAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Download_DeletesStaleTempFilesOfEarlierRuns()
    {
        var store = Store(new FakeHandler(() => new ByteArrayContent(new byte[1000])));
        Directory.CreateDirectory(_dir);
        var stale = $"{store.ModelPath}.{Guid.NewGuid():N}.part";
        await File.WriteAllBytesAsync(stale, new byte[10]);
        var other = Path.Combine(_dir, "other-model.bin.0123.part");
        await File.WriteAllBytesAsync(other, new byte[10]);

        await store.DownloadAsync(null, CancellationToken.None);

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(other), "Temp files of another model name stay.");
    }

    [Fact]
    public async Task Download_WritesModelAndReportsProgress()
    {
        var store = Store(new FakeHandler(() => new ByteArrayContent(new byte[1000])));
        var reports = new List<double>();
        await store.DownloadAsync(new SyncProgress(reports.Add), CancellationToken.None);
        Assert.True(store.Exists);
        Assert.Equal(1000, new FileInfo(store.ModelPath).Length);
        Assert.Equal(1.0, reports[^1], 3);
        Assert.Single(Files());
    }

    [Fact]
    public async Task Download_Canceled_LeavesNoFiles()
    {
        var store = Store(new FakeHandler(() =>
        {
            var content = new StreamContent(new FailingStream(500, new OperationCanceledException()));
            content.Headers.ContentLength = 1000;
            return content;
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.DownloadAsync(null, CancellationToken.None));
        Assert.False(store.Exists);
        Assert.Empty(Files());
    }

    [Fact]
    public async Task Download_HttpError_LeavesNoFiles()
    {
        var store = Store(new FakeHandler(() => new StringContent("missing"), HttpStatusCode.NotFound));
        await Assert.ThrowsAsync<HttpRequestException>(() => store.DownloadAsync(null, CancellationToken.None));
        Assert.Empty(Files());
    }

    [Fact]
    public async Task Download_ShorterThanContentLength_LeavesNoFiles()
    {
        var store = Store(new FakeHandler(() =>
        {
            var content = new StreamContent(new MemoryStream(new byte[500]));
            content.Headers.ContentLength = 1000;
            return content;
        }));
        await Assert.ThrowsAsync<IOException>(() => store.DownloadAsync(null, CancellationToken.None));
        Assert.Empty(Files());
    }

    [Fact]
    public async Task Download_SmallWithoutContentLength_LeavesNoFiles()
    {
        // A proxy or error page sent with status 200 and no length.
        var store = Store(new FakeHandler(() =>
        {
            var content = new StreamContent(new MemoryStream(new byte[1000]));
            content.Headers.ContentLength = null;
            return content;
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.DownloadAsync(null, CancellationToken.None));
        Assert.Empty(Files());
    }

    [Fact]
    public async Task Download_WhileAnotherIsCanceled_Succeeds()
    {
        // Run 1 holds its temp file open and waits; run 2 must complete, then run 1 is canceled.
        var started = new TaskCompletionSource();
        var calls = 0;
        var store = Store(new FakeHandler(() => Interlocked.Increment(ref calls) == 1
            ? new StreamContent(new WaitingStream(started))
            : new ByteArrayContent(new byte[1000])));
        using var cancel1 = new CancellationTokenSource();
        var run1 = store.DownloadAsync(null, cancel1.Token);
        await started.Task;
        await store.DownloadAsync(null, CancellationToken.None);
        await cancel1.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run1);
        Assert.Equal(1000, new FileInfo(store.ModelPath).Length);
        Assert.Single(Files());
    }

    [Fact]
    public void DefaultDirectory_UnderLocalAppData() =>
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LrcEditor", "models"), ModelStore.DefaultDirectory);

    private sealed class FakeHandler(Func<HttpContent> content, HttpStatusCode status = HttpStatusCode.OK,
        Action<Uri?>? onRequest = null, Func<string?>? etag = null) : HttpMessageHandler
    {
        public List<HttpMethod> Methods { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            onRequest?.Invoke(request.RequestUri);
            Methods.Add(request.Method);
            var response = new HttpResponseMessage(status) { Content = content() };
            if (etag?.Invoke() is { } tag) response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(tag);
            return Task.FromResult(response);
        }
    }

    /// <summary>Returns zero bytes until <paramref name="failAfter"/> bytes were read, then throws.</summary>
    private sealed class FailingStream(int failAfter, Exception error) : Stream
    {
        private int _read;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_read >= failAfter) throw error;
            var n = Math.Min(count, failAfter - _read);
            Array.Clear(buffer, offset, n);
            _read += n;
            return n;
        }
    }

    /// <summary>Returns 10 bytes, signals <paramref name="started"/>, then waits until the read is canceled.</summary>
    private sealed class WaitingStream(TaskCompletionSource started) : Stream
    {
        private bool _first = true;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_first)
            {
                _first = false;
                buffer.Span[..10].Clear();
                return 10;
            }
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
