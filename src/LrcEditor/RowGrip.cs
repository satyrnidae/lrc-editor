// A horizontal drag handle on the table side of the waveform. Dragging it changes the height of the waveform row,
// between a minimum height and the space that the table can give up. It draws a knurl of dots.
using System.ComponentModel;

namespace LrcEditor;

public sealed class RowGrip : Control
{
    private const int DOT = 2;
    private const int GAP = 3;
    private const int DOTS = 9;

    private readonly RowStyle _row;
    private readonly Func<int> _tableHeight;
    private int _startScreenY;
    private float _startHeight;
    private bool _dragging;

    /// <summary>
    /// Row is the Absolute row of the waveform. Its height stays at or above MinRowHeight, and the table row keeps at
    /// least MinTableHeight. TableHeight gives the height of the table row now.
    /// </summary>
    public RowGrip(RowStyle row, Func<int> tableHeight)
    {
        _row = row;
        _tableHeight = tableHeight;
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
    public int MinTableHeight { get; set; }

    /// <summary>True if the waveform is above the grip. A drag down then makes it taller.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsBelowWaveform { get; set; }

    /// <summary>Raised when a drag ends that changed the height. The value is the new height.</summary>
    public event Action<int>? HeightDragged;

    /// <summary>Sets the height of the waveform row, within the same limits as a drag.</summary>
    public void SetHeight(float wanted)
    {
        var current = _row.Height;
        var max = current + Math.Max(0, _tableHeight() - MinTableHeight);
        var height = Math.Clamp(wanted, MinRowHeight, Math.Max(MinRowHeight, max));
        if (Math.Abs(height - current) >= 0.5f) _row.Height = height;
    }

    /// <summary>Gives the waveform row its starting height, which is also its lowest height.</summary>
    public void ResetHeight()
    {
        _dragging = false;
        _row.Height = MinRowHeight;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        _startScreenY = PointToScreen(e.Location).Y;
        _startHeight = _row.Height;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;
        // A drag toward the table makes the waveform taller and the table shorter.
        var up = _startScreenY - PointToScreen(e.Location).Y;
        SetHeight(_startHeight + (IsBelowWaveform ? -up : up));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        Capture = false;
        EndDrag();
    }

    /// <summary>A switch to another window also ends the drag.</summary>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) EndDrag();
    }

    private void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        var height = _row.Height;
        if (Math.Abs(height - _startHeight) >= 0.5f) HeightDragged?.Invoke((int)Math.Round(height));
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
