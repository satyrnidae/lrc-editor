// Tests for ToolbarDocking: the dock strips and the choice of a place from the pointer position.
using System.Drawing;

namespace LrcEditor.Core.Tests;

public sealed class ToolbarDockTests
{
    private const int THICKNESS = 30;

    private static readonly Rectangle CONTENT = new(0, 25, 1000, 600);

    private static readonly IReadOnlyDictionary<ToolbarDock, Rectangle> TARGETS = ToolbarDocking.Targets(CONTENT,
        new Rectangle(6, 31, 988, 400), new Rectangle(6, 580, 988, 28), THICKNESS);

    [Fact]
    public void Targets_AreInTheContentAndDoNotOverlap()
    {
        Assert.Equal(Enum.GetValues<ToolbarDock>().Order(), TARGETS.Keys.Order());
        Assert.All(TARGETS.Values, r => Assert.True(CONTENT.Contains(r)));
        Assert.All(TARGETS, a => Assert.All(TARGETS.Where(b => b.Key != a.Key),
            b => Assert.False(a.Value.IntersectsWith(b.Value))));
    }

    [Theory]
    [InlineData(500, 30, ToolbarDock.Top)]
    [InlineData(500, 5, ToolbarDock.Top)]
    [InlineData(500, 431, ToolbarDock.BelowTable)]
    [InlineData(500, 610, ToolbarDock.BelowTransport)]
    [InlineData(500, 650, ToolbarDock.BelowTransport)]
    [InlineData(5, 300, ToolbarDock.Left)]
    [InlineData(-20, 300, ToolbarDock.Left)]
    [InlineData(990, 300, ToolbarDock.Right)]
    [InlineData(500, 230, null)]
    [InlineData(500, 900, null)]
    public void Nearest_TakesTheNearestStrip(int x, int y, ToolbarDock? expected)
    {
        var places = Enum.GetValues<ToolbarDock>();
        var index = DockStrips.Nearest(new Point(x, y), [.. places.Select(d => TARGETS[d])], 50);
        Assert.Equal(expected, index is { } i ? places[i] : null);
    }

    [Fact]
    public void Targets_TransportAtTheTopAndTableAtTheBottom_DoNotOverlap()
    {
        var targets = ToolbarDocking.Targets(CONTENT, new Rectangle(6, 150, 988, 469), new Rectangle(6, 31, 988, 28),
            THICKNESS);
        Assert.All(targets.Values, r => Assert.True(CONTENT.Contains(r)));
        Assert.All(targets, a => Assert.All(targets.Where(b => b.Key != a.Key),
            b => Assert.False(a.Value.IntersectsWith(b.Value))));
    }
}
