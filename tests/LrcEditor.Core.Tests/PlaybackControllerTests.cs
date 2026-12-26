// Device tests for PlaybackController position after end-of-track and seek during playback. Uses silent WAVs.

using NAudio.Wave;

namespace LrcEditor.Core.Tests;

public sealed class PlaybackControllerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("playback").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string SilentWav(double seconds)
    {
        var path = Path.Combine(_dir, $"silence{seconds}.wav");
        using var writer = new WaveFileWriter(path, new WaveFormat(44100, 16, 2));
        var bytes = new byte[(int)(44100 * 4 * seconds)];
        writer.Write(bytes, 0, bytes.Length);
        return path;
    }

    private static void WaitUntil(Func<bool> condition, int timeoutMs = 4000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs) Thread.Sleep(20);
    }

    [Fact]
    public void FreshOpen_PositionIsZero()
    {
        using var p = new PlaybackController();
        p.Open(SilentWav(2.0));
        Assert.Equal(0, p.PositionMs);
        p.Seek(500);
        Assert.Equal(500, p.PositionMs);
    }

    [Fact]
    public void AfterEnd_SeekToStart_PositionIsZero()
    {
        using var p = new PlaybackController();
        p.Open(SilentWav(0.3));
        var ended = false;
        p.PlaybackEnded += () => ended = true;
        p.Play();
        WaitUntil(() => ended);
        Assert.True(ended);
        p.Seek(0);
        Assert.InRange(p.PositionMs, 0, 50);
    }

    [Fact]
    public void AfterEnd_PlayAgain_StartsFromBeginning()
    {
        using var p = new PlaybackController();
        p.Open(SilentWav(1.0));
        var ended = false;
        p.PlaybackEnded += () => ended = true;
        p.Play();
        WaitUntil(() => ended);
        ended = false;
        p.Play();
        Thread.Sleep(200);
        Assert.InRange(p.PositionMs, 0, 600);
    }

    [Fact]
    public void SeekWhilePlaying_KeepsPlayingFromTarget()
    {
        using var p = new PlaybackController();
        p.Open(SilentWav(3.0));
        p.Play();
        Thread.Sleep(150);
        p.Seek(1500);
        Thread.Sleep(400);
        Assert.True(p.IsPlaying);
        Assert.InRange(p.PositionMs, 1500, 2300);
        for (var i = 0; i < 5; i++) p.Seek(500);
        Thread.Sleep(300);
        Assert.True(p.IsPlaying);
        Assert.InRange(p.PositionMs, 500, 1300);
    }
}
