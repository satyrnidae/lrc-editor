// Docks the main toolbar at one of five places.
using LrcEditor.Core;

namespace LrcEditor;

/// <summary>
/// A toolbar that reports the drag of its grip. The base class sends mouse events over an item, and the grip is one, to
/// the item. The overrides see all of them.
/// </summary>
public sealed class DockToolStrip : ToolStrip, IDragGrip
{
    private const int DOT = 2;
    private const int GAP = 2;

    /// <summary>The space at the two ends of the grip together.</summary>
    private const int GRIP_MARGIN = 8;

    private bool _gripHeld;

    /// <summary>The pointer position on the screen.</summary>
    public event Action<Point>? GripPressed;

    /// <summary>The pointer position on the screen.</summary>
    public event Action<Point>? PointerMoved;

    /// <summary>The pointer position on the screen.</summary>
    public event Action<Point>? PointerReleased;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !GripRectangle.Contains(e.Location)) return;
        GripPressed?.Invoke(PointToScreen(e.Location));
        _gripHeld = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        // The four-arrow pointer shows that the grip moves the toolbar. It stays during a drag.
        ShowMovePointer(_gripHeld || GripRectangle.Contains(e.Location));
        PointerMoved?.Invoke(PointToScreen(e.Location));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left) PointerReleased?.Invoke(PointToScreen(e.Location));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        ShowMovePointer(_gripHeld);
    }

    /// <summary>The end of a drag, also after Esc or a switch to another window.</summary>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (Capture) return;
        _gripHeld = false;
        ShowMovePointer(false);
    }

    /// <summary>
    /// Draws the grip dots level with the middle of the items. The standard renderer starts them at the top or the left
    /// end, so they are not in the middle. The graphics origin is the corner of the grip.
    /// </summary>
    protected override void OnPaintGrip(PaintEventArgs e)
    {
        var grip = GripRectangle;
        var items = DisplayRectangle;
        var upright = Orientation == Orientation.Horizontal;
        var length = upright ? grip.Height : grip.Width;
        var dots = Math.Clamp((length - GRIP_MARGIN) / (DOT + GAP), 1, MoveGrip.MAX_DOTS);
        var span = dots * (DOT + GAP) - GAP;
        var start = upright
            ? items.Top + (items.Height - span) / 2 - grip.Top
            : items.Left + (items.Width - span) / 2 - grip.Left;
        var side = ((upright ? grip.Width : grip.Height) - DOT) / 2;
        using var brush = new SolidBrush(SystemColors.ControlDark);
        for (var i = 0; i < dots; i++)
        {
            var along = start + i * (DOT + GAP);
            e.Graphics.FillRectangle(brush, upright ? side : along, upright ? along : side, DOT, DOT);
        }
    }

    private void ShowMovePointer(bool show)
    {
        var cursor = show ? Cursors.SizeAll : Cursors.Default;
        if (Cursor != cursor) Cursor = cursor;
    }
}

public sealed class ToolbarDocker
{
    private static readonly Padding HORIZONTAL_PADDING = new(4, 2, 4, 2);
    private static readonly Padding VERTICAL_PADDING = new(0, 4, 0, 4);

    private readonly Form _form;
    private readonly DockToolStrip _toolbar;
    private readonly PanelLayout _layout;

    /// <summary>The toolbar gets its first place from MoveTo.</summary>
    public ToolbarDocker(Form form, DockToolStrip toolbar, PanelLayout layout)
    {
        _form = form;
        _toolbar = toolbar;
        _layout = layout;
        toolbar.GripStyle = ToolStripGripStyle.Visible;
        // The strips are in the order of the enum, so the index of a strip is the place.
        Drag = new DockDrag(toolbar, () => (ToScreen(ContentBounds()),
            [.. TargetsOnScreen().OrderBy(t => t.Key).Select(t => t.Value)]), place =>
        {
            if ((ToolbarDock)place != Dock) Dropped?.Invoke((ToolbarDock)place);
        });
    }

    public DockDrag Drag { get; }

    public ToolbarDock Dock { get; private set; }

    /// <summary>Raised when a drag ends on a dock place.</summary>
    public event Action<ToolbarDock>? Dropped;

    /// <summary>
    /// Puts the toolbar at a place. At the left and the right side, the items stand one below the other.
    /// </summary>
    public void MoveTo(ToolbarDock dock)
    {
        Drag.Cancel();
        if (_toolbar.Parent is not null && dock == Dock) return;
        Dock = dock;
        _form.SuspendLayout();
        _layout.SuspendLayout();
        _toolbar.Parent?.Controls.Remove(_toolbar);
        // A vertical ToolStrip subtracts its side padding twice from the item width, which cuts the widest text.
        _toolbar.Padding = dock is ToolbarDock.Left or ToolbarDock.Right ? VERTICAL_PADDING : HORIZONTAL_PADDING;
        _toolbar.Dock = dock switch
        {
            ToolbarDock.Left => DockStyle.Left,
            ToolbarDock.Right => DockStyle.Right,
            _ => DockStyle.Top,
        };
        if (dock is ToolbarDock.BelowTable or ToolbarDock.BelowTransport)
        {
            _layout.AddToolbar(_toolbar, dock == ToolbarDock.BelowTable);
        }
        else
        {
            // Docking takes the last control first. The toolbar comes after the menu and before the layout.
            _form.Controls.Add(_toolbar);
            _form.Controls.SetChildIndex(_toolbar, _form.Controls.GetChildIndex(_layout) + 1);
        }
        _layout.ResumeLayout(true);
        _form.ResumeLayout(true);
    }

    /// <summary>
    /// The window area between the menu and the status bar, also while the toolbar takes a part of it.
    /// </summary>
    private Rectangle ContentBounds() =>
        _toolbar.Parent == _form ? Rectangle.Union(_layout.Bounds, _toolbar.Bounds) : _layout.Bounds;

    private Rectangle ToScreen(Rectangle inForm) => _form.RectangleToScreen(inForm);

    private IReadOnlyDictionary<ToolbarDock, Rectangle> TargetsOnScreen() =>
        ToolbarDocking.Targets(ToScreen(ContentBounds()),
            _layout.RectangleToScreen(_layout.BoundsOf(LayoutPanel.Table)),
            _layout.RectangleToScreen(_layout.BoundsOf(LayoutPanel.Transport)),
            DockDrag.STRIP_THICKNESS * _form.DeviceDpi / 96);
}
