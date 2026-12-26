// Tests for GridStepper: repeated back steps during playback continue from the last step target.

namespace LrcEditor.Core.Tests;

public sealed class GridStepperTests
{
    // 120 BPM, offset 0: bar = 2000 ms. Duration 20 s.
    private static readonly BeatGrid G = new(120, 0);
    private const long DURATION = 20000;
    private long _now;

    private GridStepper Stepper() => new(() => _now);

    [Fact]
    public void BackTwice_WhilePlaying_GoesBackTwoBars()
    {
        var s = Stepper();
        Assert.Equal(4000L, s.Step(5300, G, 4, false, DURATION));
        _now = 300;
        // Playback moved 300 ms past the bar start. Without the window, this lands on 4000 again.
        Assert.Equal(2000L, s.Step(4300, G, 4, false, DURATION));
    }

    [Fact]
    public void BackAfterWindow_UsesPosition()
    {
        var s = Stepper();
        s.Step(5300, G, 4, false, DURATION);
        _now = 1500;
        Assert.Equal(4000L, s.Step(5500, G, 4, false, DURATION));
    }

    [Fact]
    public void BackAfterOtherSeek_UsesPosition()
    {
        var s = Stepper();
        s.Step(5300, G, 4, false, DURATION);
        _now = 300;
        // The user clicked the waveform at 9000 in between.
        Assert.Equal(8000L, s.Step(9000, G, 4, false, DURATION));
    }

    [Fact]
    public void BackRepeated_WhilePaused_GoesBackEachTime()
    {
        var s = Stepper();
        Assert.Equal(4000L, s.Step(5300, G, 4, false, DURATION));
        _now = 200;
        Assert.Equal(2000L, s.Step(4000, G, 4, false, DURATION));
        _now = 400;
        Assert.Equal(0L, s.Step(2000, G, 4, false, DURATION));
    }

    [Fact]
    public void Forward_WhilePlaying_UsesPosition()
    {
        var s = Stepper();
        Assert.Equal(6000L, s.Step(5300, G, 4, true, DURATION));
        _now = 300;
        Assert.Equal(8000L, s.Step(6300, G, 4, true, DURATION));
    }

    [Fact]
    public void BackAtStart_ReturnsNull()
    {
        var s = Stepper();
        Assert.Equal(0L, s.Step(300, G, 4, false, DURATION));
        _now = 100;
        Assert.Null(s.Step(100, G, 4, false, DURATION));
    }
}
