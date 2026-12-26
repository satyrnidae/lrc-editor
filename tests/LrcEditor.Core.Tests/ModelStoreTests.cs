// Tests for ModelStore: the model download writes a .part file and moves it into place only when complete.
using System.Net;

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
    public void DefaultDirectory_UnderLocalAppData() =>
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LrcEditor", "models"), ModelStore.DefaultDirectory);

    private sealed class FakeHandler(Func<HttpContent> content, HttpStatusCode status = HttpStatusCode.OK)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = content() });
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

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
