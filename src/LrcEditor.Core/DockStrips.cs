// Finds the dock strip that a drag points to.
using System.Drawing;

namespace LrcEditor.Core;

public static class DockStrips
{
    /// <summary>The index of the strip nearest to the pointer, or null if all of them are too far away.</summary>
    public static int? Nearest(Point pointer, IReadOnlyList<Rectangle> strips, int maxDistance)
    {
        var index = Enumerable.Range(0, strips.Count).MinBy(i => Distance(pointer, strips[i]));
        return Distance(pointer, strips[index]) <= maxDistance ? index : null;
    }

    private static double Distance(Point p, Rectangle r)
    {
        var x = Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right));
        var y = Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom));
        return Math.Sqrt((double)x * x + (double)y * y);
    }
}
