// A horizontal drag handle between two rows of a TableLayoutPanel. Dragging it changes the height of the row under
// it, between a minimum height and the space that the percent row above can give up. It draws a knurl of dots.
using System.ComponentModel;

namespace LrcEditor;

public sealed class RowGrip : Control
{
    private const int DOT = 2;
    private const int GAP = 3;
    private const int DOTS = 9;

    private readonly TableLayoutPanel _layout;
    private readonly int _row;
    private int _startScreenY;
    private float _startHeight;
    private bool _dragging;

    /// <summary>
    /// row is the Absolute row under the grip. Its height stays at or above MinRowHeight, and the row above keeps at
    /// least MinAboveHeight.
    /// </summary>
    public RowGrip(TableLayoutPanel layout, int row)
    {
        _layout = layout;
        _row = row;
        Cursor = Cursors.HSplit;
        Height = 8;
        Margin = Padding.Empty;
        Dock = DockStyle.Fill;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                 | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int MinRowHeight { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int MinAboveHeight { get; set; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        _startScreenY = PointToScreen(e.Location).Y;
        _startHeight = _layout.RowStyles[_row].Height;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;
        // Dragging up makes the row under the grip taller and the row above shorter.
        var wanted = _startHeight + (_startScreenY - PointToScreen(e.Location).Y);
        var heights = _layout.GetRowHeights();
        var above = heights[0];
        var current = _layout.RowStyles[_row].Height;
        var max = current + Math.Max(0, above - MinAboveHeight);
        var height = Math.Clamp(wanted, MinRowHeight, Math.Max(MinRowHeight, max));
        if (Math.Abs(height - current) < 0.5f) return;
        _layout.RowStyles[_row].Height = height;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragging = false;
        Capture = false;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        // A short row of dots in the middle, the usual sign of a part that can be dragged.
        var width = DOTS * DOT + (DOTS - 1) * GAP;
        var x = (ClientSize.Width - width) / 2;
        var y = (ClientSize.Height - DOT) / 2;
        using var brush = new SolidBrush(SystemColors.ControlDark);
        for (var i = 0; i < DOTS; i++) e.Graphics.FillRectangle(brush, x + i * (DOT + GAP), y, DOT, DOT);
    }
}
