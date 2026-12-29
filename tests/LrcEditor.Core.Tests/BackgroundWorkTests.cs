// Tests for BackgroundWork: a canceled job ends without an exception, and other errors still reach the caller.

namespace LrcEditor.Core.Tests;

public sealed class BackgroundWorkTests
{
    [Fact]
    public async Task Run_ReturnsTheResult() =>
        Assert.Equal(7, await BackgroundWork.Run(() => 7, CancellationToken.None));

    [Fact]
    public async Task Run_CanceledExtraction_EndsWithoutAnException()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var samples = new float[16000];
        var token = cts.Token;

        var task = BackgroundWork.Run(
            () => VocalExtractor.Extract(new ArraySampleProvider(samples), null, token), token);

        Assert.Null(await task);
        Assert.Equal(TaskStatus.RanToCompletion, task.Status);
    }

    [Fact]
    public async Task Run_OtherError_ReachesTheCaller() =>
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            BackgroundWork.Run<int>(() => throw new InvalidDataException(), CancellationToken.None));

    [Fact]
    public async Task Run_CancelOfAnotherToken_ReachesTheCaller() =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BackgroundWork.Run<int>(() => throw new OperationCanceledException(), CancellationToken.None));
}
