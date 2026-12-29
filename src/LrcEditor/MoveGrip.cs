// A short vertical row of dots at the left side of a panel, like the grip of a toolbar. A drag of it moves the panel.
namespace LrcEditor;

public sealed class MoveGrip : Control, IDragGrip
{
    private const int DOT = 2;
    private const int GAP = 2;
    private const int MIN_DOTS = 3;

    /// <summary>The limit for all grips, also for those of the toolbars.</summary>
    public const int MAX_DOTS = 9;

    /// <summary>The dots fill at most the height of the control divided by this number.</summary>
    private const int HEIGHT_DIVISOR = 3;

    private const int WIDTH = 9;

    public MoveGrip()
    {
        Dock = DockStyle.Left;
        Width = WIDTH;
        Cursor = Cursors.SizeAll;
        AccessibleName = "Move";
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                 | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    public event Action<Point>? GripPressed;

    public event Action<Point>? PointerMoved;

    public event Action<Point>? PointerReleased;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) GripPressed?.Invoke(PointToScreen(e.Location));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointerMoved?.Invoke(PointToScreen(e.Location));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) PointerReleased?.Invoke(PointToScreen(e.Location));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var brush = new SolidBrush(SystemColors.ControlDark);
        var dots = Math.Clamp((Height / HEIGHT_DIVISOR + GAP) / (DOT + GAP), MIN_DOTS, MAX_DOTS);
        var top = (Height - dots * (DOT + GAP) + GAP) / 2;
        for (var i = 0; i < dots; i++)
            e.Graphics.FillRectangle(brush, (WIDTH - DOT) / 2 - 1, top + i * (DOT + GAP), DOT, DOT);
    }
}
