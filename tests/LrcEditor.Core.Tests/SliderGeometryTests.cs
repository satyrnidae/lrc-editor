// Tests for SliderGeometry value and position mapping on a horizontal track.

namespace LrcEditor.Core.Tests;

public class SliderGeometryTests
{
    // A track from x = 10 to x = 110, values 0 to 100: one pixel per value.
    [Theory]
    [InlineData(10, 0)]
    [InlineData(60, 50)]
    [InlineData(110, 100)]
    [InlineData(-50, 0)]
    [InlineData(500, 100)]
    public void ValueAt_MapsAndClamps(int x, int expected) =>
        Assert.Equal(expected, SliderGeometry.ValueAt(x, 10, 100, 0, 100));

    [Theory]
    [InlineData(25, 1)]
    [InlineData(40, 2)]
    [InlineData(9, 0)]
    public void ValueAt_FewSteps_RoundsToNearest(int x, int expected) =>
        // Four values 0 to 3 on a 60 pixel track from x = 0: one value each 20 pixels.
        Assert.Equal(expected, SliderGeometry.ValueAt(x, 0, 60, 0, 3));

    [Theory]
    [InlineData(0, 10)]
    [InlineData(50, 60)]
    [InlineData(100, 110)]
    [InlineData(150, 110)]
    public void XOf_MapsAndClamps(int value, int expected) =>
        Assert.Equal(expected, SliderGeometry.XOf(value, 10, 100, 0, 100));

    [Fact]
    public void EmptyRange_GivesMinimumAndLeftEdge()
    {
        Assert.Equal(5, SliderGeometry.ValueAt(80, 10, 100, 5, 5));
        Assert.Equal(10, SliderGeometry.XOf(5, 10, 100, 5, 5));
    }
}
