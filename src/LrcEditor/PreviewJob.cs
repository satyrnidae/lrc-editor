// Makes the audio of a preview (the vocals, or the karaoke version) of the open song in the background, and keeps it
// until another song opens. A modal window can wait for the end of the job.
using LrcEditor.Core;

namespace LrcEditor;

/// <summary>
/// message is the text of the wait window. make gets the song path and the FFmpeg programs of the open song, and runs
/// on a background thread. All members run on the UI thread.
/// </summary>
public sealed class PreviewJob<T>(string message,
    Func<string, FfmpegTools?, IProgress<double>, CancellationToken, T> make)
    where T : class
{
    private CancellationTokenSource? _cts;
    private double _progress;
    private ProgressSplash? _splash;

    /// <summary>The audio, or null before the job ends.</summary>
    public T? Result { get; private set; }

    /// <summary>The text of the failure of the last job, or null.</summary>
    public string? Error { get; private set; }

    public bool IsRunning => _cts is not null;

    /// <summary>True while the wait window shows.</summary>
    public bool IsWaiting => _splash is not null;

    /// <summary>The job ended with a result or an error. A canceled job does not raise it.</summary>
    public event Action? Ended;

    /// <summary>Starts the job for a song. A running job for another song stops.</summary>
    public void Start(string song, FfmpegTools? ffmpeg)
    {
        Reset();
        var cts = new CancellationTokenSource();
        _cts = cts;
        var progress = new Progress<double>(p =>
        {
            if (_cts != cts) return;
            _progress = p;
            _splash?.SetProgress(p);
        });
        _ = RunAsync(song, ffmpeg, cts, progress);
    }

    /// <summary>Uses audio from elsewhere, for example from a project. A running job stops.</summary>
    public void Use(T result)
    {
        Reset();
        Result = result;
    }

    /// <summary>Stops a running job and drops the audio.</summary>
    public void Reset()
    {
        _cts?.Cancel();
        _cts = null;
        _progress = 0;
        Result = null;
        Error = null;
    }

    /// <summary>
    /// Shows the progress until the job ends. The window closes by itself. Cancel closes only the window, and the job
    /// goes on.
    /// </summary>
    public void Wait(IWin32Window owner, string title)
    {
        if (_cts is null || _splash is not null) return;
        using var splash = new ProgressSplash(title, message);
        splash.SetProgress(_progress);
        // The job can end before the window shows. Then it closes at once.
        // The handler uses the sender, not the local, so that no closure holds the disposed window.
        splash.Shown += (sender, _) =>
        {
            if (_cts is null && sender is ProgressSplash shown) shown.Finish();
        };
        _splash = splash;
        try
        {
            splash.ShowDialog(owner);
        }
        finally
        {
            _splash = null;
        }
    }

    private async Task RunAsync(string song, FfmpegTools? ffmpeg, CancellationTokenSource cts,
        IProgress<double> progress)
    {
        try
        {
            var result = await BackgroundWork.Run(() => make(song, ffmpeg, progress, cts.Token), cts.Token);
            // Reset or a new start canceled it. Each of them already cleaned up.
            if (_cts != cts || cts.IsCancellationRequested) return;
            Result = result;
        }
        catch (Exception ex)
        {
            if (_cts != cts) return;
            Error = ex.Message;
        }
        _cts = null;
        _splash?.Finish();
        Ended?.Invoke();
    }
}
