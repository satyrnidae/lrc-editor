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

    [Fact]
    public void Step_WhilePaused_MovesAndPlayStartsFromThere()
    {
        using var p = new PlaybackController();
        p.Open(SilentWav(4.0));
        p.Step(1000);
        p.Step(1500);
        Thread.Sleep(150);
        Assert.False(p.IsPlaying);
        Assert.Equal(1500, p.PositionMs);
        p.Play();
        Thread.Sleep(400);
        Assert.True(p.IsPlaying);
        Assert.InRange(p.PositionMs, 1550, 2300);
        p.Step(3000);
        Assert.True(p.IsPlaying);
        p.Pause();
        Assert.InRange(p.PositionMs, 3000, 3300);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Jog_MovesThePlayhead_ThenKeepsThePlayState(bool playing)
    {
        using var p = new PlaybackController();
        p.Open(SilentWav(4.0));
        if (playing) p.Play();
        Thread.Sleep(100);
        for (long ms = 1000; ms <= 2000; ms += 100)
        {
            p.Jog(ms);
            Assert.Equal(ms, p.PositionMs);
            Thread.Sleep(10);
        }
        Thread.Sleep(150);
        // The playhead rests with the pointer, and the play state shows what comes after the jog.
        Assert.Equal(2000, p.PositionMs);
        Assert.Equal(playing, p.IsPlaying);
        p.EndJog();
        // The seek starts FFmpeg again, and that takes longer on a busy computer.
        // ReSharper disable once AccessToDisposedClosure
        if (playing) WaitUntil(() => p.PositionMs >= 2050);
        else Thread.Sleep(300);
        Assert.Equal(playing, p.IsPlaying);
        if (playing) Assert.InRange(p.PositionMs, 2050, 2800);
        else Assert.Equal(2000, p.PositionMs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExactCopyDuringAPreview_WaitsAndKeepsPositionAndPlayState(bool playing)
    {
        using var p = new PlaybackController();
        var song = SilentWav(4.0);
        p.Open(song);
        p.Seek(1000);
        if (playing) p.Play();

        Assert.True(p.UsePreview(PcmMemoryStream.FromMono(new float[16000 * 4], 16000)));
        AssertState(1000);
        Assert.True(p.PlaysPreview);

        // The copy waits for the end of the preview, but the song file is free at once.
        p.UseExactCopy(PcmMemoryStream.FromMono(new float[44100 * 4], 44100));
        Assert.True(p.PlaysPreview);
        File.Delete(song);
        AssertState(1000);

        Assert.True(p.UsePreview(null));
        Assert.False(p.PlaysPreview);
        AssertState(1000);
        p.Seek(2000);
        AssertState(2000);

        void AssertState(long ms)
        {
            Assert.Equal(playing, p.IsPlaying);
            Assert.InRange(p.PositionMs, ms, playing ? ms + 1500 : ms);
        }
    }

    [Fact]
    public void UseExactCopy_KeepsPositionAndPlayState()
    {
        using var p = new PlaybackController();
        p.Open(SilentWav(4.0));
        p.Seek(1000);
        p.UseExactCopy(PcmMemoryStream.FromMono(new float[44100 * 4], 44100));
        Assert.False(p.IsPlaying);
        Assert.Equal(1000, p.PositionMs);
        p.Play();
        // ReSharper disable once AccessToDisposedClosure
        WaitUntil(() => p.PositionMs > 1000);
        Assert.True(p.IsPlaying);
        Assert.InRange(p.PositionMs, 1001, 2500);
    }

    [Fact]
    public void Jog_OtherCommandsEndItOrSetThePlayState()
    {
        using var p = new PlaybackController();
        p.Jog(100);
        p.Open(SilentWav(4.0));
        p.Jog(1000);
        p.Play();
        p.Pause();
        p.EndJog();
        Assert.False(p.IsPlaying);
        p.Jog(9000);
        Assert.Equal(p.DurationMs, p.PositionMs);
        p.Speed = 0.5;
        Assert.Equal(p.DurationMs, p.PositionMs);
        p.Jog(1500);
        p.Seek(500);
        Assert.Equal(500, p.PositionMs);
        p.Jog(1500);
        p.Stop();
        Assert.Equal(0, p.PositionMs);
        p.Jog(1500);
        p.Unload();
        Assert.Equal(0, p.PositionMs);
    }
}
