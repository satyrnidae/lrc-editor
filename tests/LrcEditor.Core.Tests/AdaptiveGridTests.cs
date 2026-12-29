// Tests for AdaptiveGrid, which picks the grid size from the zoom.

namespace LrcEditor.Core.Tests;

public class AdaptiveGridTests
{
    // 500 ms beats (120 BPM) on a 1000 pixel waveform.
    [Theory]
    [InlineData(60_000, 1.0)] // A beat is 8.3 px: too close for any finer size.
    [InlineData(40_000, 0.5)] // A beat is 12.5 px, an eighth is 6.3 px.
    [InlineData(20_000, 0.25)] // A sixteenth is 6.3 px.
    [InlineData(10_000, 0.125)]
    [InlineData(5_000, 0.0625)] // A sixty-fourth is 6.3 px.
    [InlineData(2_000, 0.03125)] // A 1/128 note is 7.8 px.
    [InlineData(500, 0.03125)] // The finest size is the limit.
    public void Pick_FinestSizeWithWideEnoughLines(long spanMs, double expected) =>
        Assert.Equal(expected, AdaptiveGrid.Pick(500, spanMs, 1000));

    [Theory]
    [InlineData(200_000, 1.0)] // A beat is 2.5 px: too close for any finer size.
    [InlineData(60_000, 0.5)] // An eighth is 4.2 px.
    [InlineData(40_000, 0.25)] // A sixteenth is 3.1 px, and the main window uses 0.5.
    [InlineData(20_000, 0.125)]
    [InlineData(10_000, 0.0625)]
    [InlineData(5_000, 0.03125)]
    [InlineData(500, 0.03125)] // The finest size is the limit.
    public void Pick_FineSpacing_IsOneSizeFiner(long spanMs, double expected) =>
        Assert.Equal(expected, AdaptiveGrid.Pick(500, spanMs, 1000, AdaptiveGrid.FINE_SPACING_PX));

    [Fact]
    public void Pick_NoWidth_GivesWholeBeat() => Assert.Equal(1.0, AdaptiveGrid.Pick(500, 10_000, 0));

    [Fact]
    public void Resolve_Auto_UsesZoom() =>
        Assert.Equal(0.125, AdaptiveGrid.Resolve(GridSettings.AUTO_DIVISION, 500, 10_000, 1000));

    [Fact]
    public void IsAuto_OnlyForAutoDivision()
    {
        Assert.True(GridSettings.IsAuto(GridSettings.AUTO_DIVISION));
        Assert.False(GridSettings.IsAuto(0.0625));
    }

    [Fact]
    public void Resolve_FixedSize_IgnoresZoom() => Assert.Equal(0.5, AdaptiveGrid.Resolve(0.5, 500, 500, 1000));
}
