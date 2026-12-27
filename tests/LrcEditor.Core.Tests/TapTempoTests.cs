// Tests for TapTempo: the BPM from taps, the restart after a pause, and the tap window.
namespace LrcEditor.Core.Tests;

public sealed class TapTempoTests
{
    [Fact]
    public void FirstTap_NoBpm() => Assert.Null(new TapTempo().Tap(1000));

    [Fact]
    public void TwoTaps_BpmFromInterval()
    {
        var tap = new TapTempo();
        tap.Tap(1000);
        Assert.Equal(120, tap.Tap(1500)!.Value, 6);
    }

    [Fact]
    public void SeveralTaps_AveragesIntervals()
    {
        var tap = new TapTempo();
        tap.Tap(0);
        tap.Tap(480);
        tap.Tap(1000);
        // Three intervals over 1500 ms: 500 ms each on average.
        Assert.Equal(120, tap.Tap(1500)!.Value, 6);
    }

    [Fact]
    public void LongPause_StartsOver()
    {
        var tap = new TapTempo();
        tap.Tap(0);
        tap.Tap(500);
        Assert.Null(tap.Tap(5000));
        Assert.Equal(60, tap.Tap(6000)!.Value, 6);
    }

    [Fact]
    public void KeepsOnlyLastEightTaps()
    {
        var tap = new TapTempo();
        // Four slow taps at 1000 ms, then eight fast taps at 500 ms: only the fast taps count.
        long t = 0;
        for (var i = 0; i < 4; i++, t += 1000) tap.Tap(t);
        double? bpm = null;
        for (var i = 0; i < 8; i++, t += 500) bpm = tap.Tap(t);
        Assert.Equal(120, bpm!.Value, 6);
    }
}
