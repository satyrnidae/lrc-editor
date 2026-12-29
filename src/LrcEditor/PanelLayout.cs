// The layout of the main window: the table, the waveform and the transport in the order that the user chooses, with a
// place for the main toolbar below the table and below the transport.
using LrcEditor.Core;

namespace LrcEditor;

public sealed class PanelLayout : TableLayoutPanel
{
    // The table and the waveform, each with its move grip.
    private readonly Panel _tablePanel;
    private readonly Panel _waveformPanel;
    private readonly DockToolStrip _transport;

    // The styles keep the row heights when the rows change places.
    private readonly RowStyle _tableStyle = new(SizeType.Percent, 100);
    private readonly RowStyle _belowTableStyle = new(SizeType.AutoSize);
    private readonly RowStyle _gripStyle;
    private readonly RowStyle _waveformStyle;
    private readonly RowStyle _transportStyle = new(SizeType.AutoSize);
    private readonly RowStyle _belowTransportStyle = new(SizeType.AutoSize);
    private Control? _toolbar;
    private bool _toolbarBelowTable;

    public PanelLayout(Control table, Control waveform, DockToolStrip transport, int gripHeight, int minWaveformHeight,
        int minTableHeight)
    {
        _transport = transport;
        _gripStyle = new RowStyle(SizeType.Absolute, gripHeight);
        _waveformStyle = new RowStyle(SizeType.Absolute, minWaveformHeight);
        Dock = DockStyle.Fill;
        ColumnCount = 1;
        RowCount = 6;
        Padding = new Padding(6);

        var tableGrip = new MoveGrip();
        var waveformGrip = new MoveGrip();
        _tablePanel = WithGrip(table, tableGrip);
        _waveformPanel = WithGrip(waveform, waveformGrip);
        HeightGrip = new RowGrip(_waveformStyle, () => GetRowHeights()[GetRow(_tablePanel)])
        {
            MinRowHeight = minWaveformHeight, MinTableHeight = minTableHeight,
        };
        Controls.Add(_tablePanel);
        Controls.Add(HeightGrip);
        Controls.Add(_waveformPanel);
        Controls.Add(_transport);
        Arrange(PanelOrder.DEFAULT);

        _transport.GripStyle = ToolStripGripStyle.Visible;
        Drags =
        [
            PanelDrag(tableGrip, LayoutPanel.Table), PanelDrag(waveformGrip, LayoutPanel.Waveform),
            PanelDrag(_transport, LayoutPanel.Transport),
        ];
    }

    /// <summary>The panels from top to bottom.</summary>
    public IReadOnlyList<LayoutPanel> Order { get; private set; } = PanelOrder.DEFAULT;

    /// <summary>
    /// The grip between the waveform and the panel on the table side. It changes the waveform height.
    /// </summary>
    public RowGrip HeightGrip { get; }

    public IReadOnlyList<DockDrag> Drags { get; }

    /// <summary>Raised when a drag ends on a place that changes the order. The value is the new order.</summary>
    public event Action<IReadOnlyList<LayoutPanel>>? OrderDropped;

    /// <summary>The bounds of a panel in this control.</summary>
    public Rectangle BoundsOf(LayoutPanel panel) => panel switch
    {
        LayoutPanel.Table => _tablePanel.Bounds,
        LayoutPanel.Waveform => _waveformPanel.Bounds,
        _ => _transport.Bounds,
    };

    /// <summary>Puts the panels in an order. The waveform keeps its height.</summary>
    public void Arrange(IReadOnlyList<LayoutPanel> order)
    {
        Order = order;
        SuspendLayout();
        RowStyles.Clear();
        foreach (var panel in order)
        {
            switch (panel)
            {
                case LayoutPanel.Table:
                    AddRow(_tableStyle, _tablePanel);
                    AddRow(_belowTableStyle, _toolbarBelowTable ? _toolbar : null);
                    break;
                case LayoutPanel.Waveform:
                    // The height grip is on the table side, because the table gives and takes the space.
                    var above = PanelOrder.IsAboveTable(order, LayoutPanel.Waveform);
                    HeightGrip.IsBelowWaveform = above;
                    _waveformPanel.Margin = above ? new Padding(3, 6, 3, 0) : new Padding(3, 0, 3, 6);
                    if (!above) AddRow(_gripStyle, HeightGrip);
                    AddRow(_waveformStyle, _waveformPanel);
                    if (above) AddRow(_gripStyle, HeightGrip);
                    break;
                default:
                    AddRow(_transportStyle, _transport);
                    AddRow(_belowTransportStyle, _toolbarBelowTable ? null : _toolbar);
                    break;
            }
        }
        ResumeLayout(true);
    }

    /// <summary>Puts the main toolbar below the table or below the transport.</summary>
    public void AddToolbar(Control toolbar, bool belowTable)
    {
        _toolbar = toolbar;
        _toolbarBelowTable = belowTable;
        Controls.Add(toolbar);
        Arrange(Order);
    }

    protected override void OnControlRemoved(ControlEventArgs e)
    {
        base.OnControlRemoved(e);
        if (e.Control == _toolbar) _toolbar = null;
    }

    private static Panel WithGrip(Control content, MoveGrip grip)
    {
        var panel = new Panel { Dock = DockStyle.Fill };
        content.Dock = DockStyle.Fill;
        // Docking takes the last control first, so the grip comes last.
        panel.Controls.Add(content);
        panel.Controls.Add(grip);
        return panel;
    }

    private void AddRow(RowStyle style, Control? control)
    {
        if (control is not null) SetCellPosition(control, new TableLayoutPanelCellPosition(0, RowStyles.Count));
        RowStyles.Add(style);
    }

    private DockDrag PanelDrag(IDragGrip grip, LayoutPanel panel) => new(grip, () =>
    {
        var others = Order.Where(p => p != panel).Select(p => RectangleToScreen(BoundsOf(p))).ToArray();
        var area = RectangleToScreen(ClientRectangle);
        return (area, PanelOrder.Strips(area, others[0], others[1], DockDrag.STRIP_THICKNESS * DeviceDpi / 96));
    }, place =>
    {
        if (place != PanelOrder.PlaceOf(Order, panel)) OrderDropped?.Invoke(PanelOrder.Move(Order, panel, place));
    });
}
