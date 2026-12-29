// The order of the three panels in the main window, from top to bottom, and the dock places for a drag of one panel.
using System.Drawing;

namespace LrcEditor.Core;

public enum LayoutPanel
{
    Table,
    Waveform,
    Transport,
}

public static class PanelOrder
{
    public static readonly IReadOnlyList<LayoutPanel> DEFAULT =
        [LayoutPanel.Table, LayoutPanel.Waveform, LayoutPanel.Transport];

    /// <summary>A saved order, or the default if the saved one does not hold each panel exactly once.</summary>
    public static IReadOnlyList<LayoutPanel> OrDefault(IReadOnlyList<LayoutPanel>? order) =>
        order is not null && order.Order().SequenceEqual(DEFAULT.Order()) ? order : DEFAULT;

    /// <summary>
    /// Moves a panel. Place 0 is above the other two panels, place 1 is between them, and place 2 is below them.
    /// </summary>
    public static IReadOnlyList<LayoutPanel> Move(IReadOnlyList<LayoutPanel> order, LayoutPanel panel, int place)
    {
        var result = order.Where(p => p != panel).ToList();
        result.Insert(place, panel);
        return result;
    }

    /// <summary>The place of a panel, as Move counts it.</summary>
    public static int PlaceOf(IReadOnlyList<LayoutPanel> order, LayoutPanel panel) => order.ToList().IndexOf(panel);

    public static bool IsAboveTable(IReadOnlyList<LayoutPanel> order, LayoutPanel panel) =>
        PlaceOf(order, panel) < PlaceOf(order, LayoutPanel.Table);

    /// <summary>
    /// Moves a panel directly above or below the table. A panel that is already on that side keeps its place.
    /// </summary>
    public static IReadOnlyList<LayoutPanel> MoveToSide(IReadOnlyList<LayoutPanel> order, LayoutPanel panel, bool above)
    {
        if (IsAboveTable(order, panel) == above) return order;
        var table = order.Where(p => p != panel).ToList().IndexOf(LayoutPanel.Table);
        return Move(order, panel, above ? table : table + 1);
    }

    /// <summary>
    /// The strips for the three places of a panel. First and second are the other two panels, from top to bottom. The
    /// strips do not overlap, also if one of the two panels is low.
    /// </summary>
    public static IReadOnlyList<Rectangle> Strips(Rectangle area, Rectangle first, Rectangle second, int thickness)
    {
        const int GAP = 2;
        var top = area.Top;
        var bottom = area.Bottom - thickness;
        var middle = (first.Bottom + second.Top - thickness) / 2;
        middle = Math.Max(top + thickness + GAP, Math.Min(middle, bottom - thickness - GAP));
        return [.. new[] { top, middle, bottom }.Select(y => new Rectangle(area.Left, y, area.Width, thickness))];
    }
}
