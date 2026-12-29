// Tests for PanelOrder: the moves, a saved order that is not valid, and the dock strips.
using System.Drawing;

namespace LrcEditor.Core.Tests;

public sealed class PanelOrderTests
{
    private static IReadOnlyList<LayoutPanel> Order(string text) => [.. text.Select(c => c switch
    {
        'G' => LayoutPanel.Table,
        'W' => LayoutPanel.Waveform,
        _ => LayoutPanel.Transport,
    })];

    [Theory]
    [InlineData("GWT", 'T', 0, "TGW")]
    [InlineData("GWT", 'T', 1, "GTW")]
    [InlineData("GWT", 'T', 2, "GWT")]
    [InlineData("GWT", 'W', 0, "WGT")]
    [InlineData("WTG", 'W', 1, "TWG")]
    [InlineData("GWT", 'G', 1, "WGT")]
    [InlineData("GWT", 'G', 2, "WTG")]
    [InlineData("WTG", 'W', 2, "TGW")]
    public void Move_PutsThePanelAtThePlace(string order, char panel, int place, string expected)
    {
        var moved = PanelOrder.Move(Order(order), Order(panel.ToString())[0], place);
        Assert.Equal(Order(expected), moved);
        Assert.Equal(place, PanelOrder.PlaceOf(moved, Order(panel.ToString())[0]));
    }

    [Theory]
    [InlineData("GWT", true, "WGT")]
    [InlineData("GTW", true, "WGT")]
    [InlineData("TGW", true, "TWG")]
    [InlineData("WTG", true, "WTG")]
    [InlineData("WGT", false, "GWT")]
    [InlineData("WTG", false, "TGW")]
    [InlineData("GTW", false, "GTW")]
    public void MoveToSide_PutsTheWaveformNextToTheTable(string order, bool above, string expected) =>
        Assert.Equal(Order(expected), PanelOrder.MoveToSide(Order(order), LayoutPanel.Waveform, above));

    [Fact]
    public void OrDefault_TakesOnlyACompleteOrder()
    {
        Assert.Equal(Order("TWG"), PanelOrder.OrDefault(Order("TWG")));
        Assert.Equal(PanelOrder.DEFAULT, PanelOrder.OrDefault(null));
        Assert.Equal(PanelOrder.DEFAULT, PanelOrder.OrDefault([]));
        Assert.Equal(PanelOrder.DEFAULT, PanelOrder.OrDefault(Order("GGW")));
        Assert.Equal(PanelOrder.DEFAULT, PanelOrder.OrDefault(Order("GWTT")));
    }

    [Theory]
    [InlineData(6, 34, 40, 594)]
    [InlineData(6, 500, 506, 594)]
    [InlineData(6, 560, 566, 594)]
    public void Strips_AreInOrderAndDoNotOverlap(int top1, int bottom1, int top2, int bottom2)
    {
        var area = new Rectangle(10, 0, 900, 600);
        var strips = PanelOrder.Strips(area, Rectangle.FromLTRB(16, top1, 904, bottom1),
            Rectangle.FromLTRB(16, top2, 904, bottom2), 26);
        Assert.Equal(3, strips.Count);
        Assert.All(strips, s => Assert.True(area.Contains(s)));
        Assert.True(strips[0].Bottom < strips[1].Top && strips[1].Bottom < strips[2].Top);
    }
}
