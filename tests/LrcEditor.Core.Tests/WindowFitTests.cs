// Tests for WindowFit: the limits of the window size, and the move into the screen area.
using System.Drawing;

namespace LrcEditor.Core.Tests;

public sealed class WindowFitTests
{
    private static readonly Size MINIMUM = new(600, 400);
    private static readonly Rectangle AREA = new(100, 0, 1900, 1000);

    [Theory]
    [InlineData(200, 50, 1100, 650, 200, 50, 1100, 650)]
    [InlineData(1500, 700, 1100, 650, 900, 350, 1100, 650)]
    [InlineData(0, -20, 1100, 650, 100, 0, 1100, 650)]
    [InlineData(300, 300, 5000, 5000, 100, 0, 1900, 1000)]
    [InlineData(200, 50, -5, 0, 200, 50, 600, 400)]
    public void Fit_StaysInTheArea(int x, int y, int w, int h, int x2, int y2, int w2, int h2) =>
        Assert.Equal(new Rectangle(x2, y2, w2, h2), WindowFit.Fit(new Rectangle(x, y, w, h), MINIMUM, AREA));

    [Fact]
    public void Fit_AreaBelowTheMinimum_KeepsTheMinimum() =>
        Assert.Equal(new Rectangle(0, 0, 600, 400),
            WindowFit.Fit(new Rectangle(50, 50, 800, 800), MINIMUM, new Rectangle(0, 0, 500, 300)));
}
