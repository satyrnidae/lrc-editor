// Tests for PlaybackSpeed steps, labels and the output-to-song time conversion.

namespace LrcEditor.Core.Tests;

public class PlaybackSpeedTests
{
    [Fact]
    public void Steps_AreQuarterHalfNormalDouble() => Assert.Equal([0.25, 0.5, 1.0, 2.0], PlaybackSpeed.Steps);

    [Fact]
    public void NormalIndex_PointsAtOne() => Assert.Equal(1.0, PlaybackSpeed.Steps[PlaybackSpeed.NORMAL_INDEX]);

    [Theory]
    [InlineData(0.25, "0.25x")]
    [InlineData(0.5, "0.5x")]
    [InlineData(1.0, "1x")]
    [InlineData(2.0, "2x")]
    public void Label_ShowsSpeedWithX(double speed, string expected) =>
        Assert.Equal(expected, PlaybackSpeed.Label(speed));

    [Theory]
    [InlineData(1.0, 1000)]
    [InlineData(0.5, 500)]
    [InlineData(0.25, 250)]
    [InlineData(2.0, 2000)]
    public void SongMs_OneSecondOfOutput_ScalesBySpeed(double speed, long expected) =>
        Assert.Equal(expected, PlaybackSpeed.SongMs(176_400, 176_400, speed));

    [Fact]
    public void Same_ToleratesRounding() => Assert.True(PlaybackSpeed.Same(0.1 + 0.2, 0.3));

    [Fact]
    public void Same_DifferentSteps_IsFalse() => Assert.False(PlaybackSpeed.Same(0.25, 0.5));

    [Fact]
    public void SongMs_ZeroRate_GivesZero() => Assert.Equal(0, PlaybackSpeed.SongMs(1000, 0, 1.0));
}
