// Fits the main window into the screen, because the saved window size can come from a larger screen.
using System.Drawing;

namespace LrcEditor.Core;

public static class WindowFit
{
    /// <summary>
    /// The window with a size of at least the minimum and at most the screen area, moved into the area if a part of it
    /// is outside.
    /// </summary>
    public static Rectangle Fit(Rectangle window, Size minimum, Rectangle area)
    {
        var width = Math.Min(Math.Max(window.Width, minimum.Width), Math.Max(minimum.Width, area.Width));
        var height = Math.Min(Math.Max(window.Height, minimum.Height), Math.Max(minimum.Height, area.Height));
        var x = Math.Max(area.Left, Math.Min(window.X, area.Right - width));
        var y = Math.Max(area.Top, Math.Min(window.Y, area.Bottom - height));
        return new Rectangle(x, y, width, height);
    }
}
