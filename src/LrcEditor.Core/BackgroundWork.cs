// Runs a cancelable job on the thread pool, as Task.Run does, but a canceled job ends without an exception.
namespace LrcEditor.Core;

public static class BackgroundWork
{
    /// <summary>
    /// Returns the result of <paramref name="work"/>, or the default value if <paramref name="ct"/> stopped it. The
    /// caller examines the token after the await. The job catches its own cancellation, because a debugger reports an
    /// exception that leaves the job as unhandled. Every other exception reaches the caller.
    /// </summary>
    public static Task<T?> Run<T>(Func<T> work, CancellationToken ct) => Task.Run(() =>
    {
        try
        {
            return work();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return default(T?);
        }
    }, CancellationToken.None);
}
