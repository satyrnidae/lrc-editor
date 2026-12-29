// The places where the main toolbar can dock, and their strips for a drag.
using System.Drawing;

namespace LrcEditor.Core;

public enum ToolbarDock
{
    Top,
    BelowTable,
    BelowTransport,
    Left,
    Right,
}

public static class ToolbarDocking
{
    /// <summary>
    /// The strip of each dock place. Content is the window area between the menu and the status bar. Table and
    /// transport lie in it.
    /// </summary>
    public static IReadOnlyDictionary<ToolbarDock, Rectangle> Targets(Rectangle content, Rectangle table,
        Rectangle transport, int thickness)
    {
        var middle = content.Width - 2 * thickness;
        return new Dictionary<ToolbarDock, Rectangle>
        {
            [ToolbarDock.Top] = new(content.Left + thickness, content.Top, middle, thickness),
            [ToolbarDock.BelowTable] = new(content.Left + thickness,
                Math.Min(table.Bottom - thickness / 2, content.Bottom - thickness), middle, thickness),
            [ToolbarDock.BelowTransport] = new(content.Left + thickness,
                Math.Min(transport.Bottom, content.Bottom - thickness), middle, thickness),
            [ToolbarDock.Left] = new(content.Left, content.Top, thickness, content.Height),
            [ToolbarDock.Right] = new(content.Right - thickness, content.Top, thickness, content.Height),
        };
    }
}
