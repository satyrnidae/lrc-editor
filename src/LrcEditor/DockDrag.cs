// The drag of a part of the main window to a dock place. A transparent window shows a strip at each place, and the
// release of the mouse button takes the marked one.
using LrcEditor.Core;

namespace LrcEditor;

/// <summary>A control with a grip that starts a drag. All positions are on the screen.</summary>
public interface IDragGrip
{
    event Action<Point>? GripPressed;

    event Action<Point>? PointerMoved;

    event Action<Point>? PointerReleased;
}

public sealed class DockDrag
{
    /// <summary>The thickness of a strip, in pixels at 96 DPI.</summary>
    public const int STRIP_THICKNESS = 26;

    /// <summary>The largest distance of the pointer from a strip, in pixels at 96 DPI.</summary>
    private const int MAX_DISTANCE = 48;

    private readonly Control _source;
    private readonly Func<(Rectangle Area, IReadOnlyList<Rectangle> Strips)> _places;
    private readonly Action<int> _dropped;
    private DockTargetsWindow? _targets;

    /// <summary>
    /// Places gives the area and the strips on the screen at the start of a drag. Dropped gets the index of the strip.
    /// </summary>
    public DockDrag(IDragGrip source, Func<(Rectangle Area, IReadOnlyList<Rectangle> Strips)> places,
        Action<int> dropped)
    {
        _source = (Control)source;
        _places = places;
        _dropped = dropped;
        source.GripPressed += Start;
        source.PointerMoved += Update;
        source.PointerReleased += End;
        _source.MouseCaptureChanged += (_, _) =>
        {
            if (!_source.Capture) Cancel();
        };
    }

    public bool IsDragging => _targets is not null;

    /// <summary>Ends a drag without a change.</summary>
    public void Cancel()
    {
        if (_targets is not { } targets) return;
        _targets = null;
        _source.Capture = false;
        targets.Dispose();
    }

    private void Start(Point pointer)
    {
        Cancel();
        _source.Capture = true;
        var (area, strips) = _places();
        _targets = new DockTargetsWindow(area, strips);
        _targets.Show(_source.FindForm());
        Update(pointer);
    }

    private void Update(Point pointer)
    {
        if (_targets is null) return;
        _targets.Active = DockStrips.Nearest(pointer, _targets.Strips, MAX_DISTANCE * _source.DeviceDpi / 96);
    }

    private void End(Point pointer)
    {
        if (_targets is null) return;
        Update(pointer);
        var place = _targets.Active;
        Cancel();
        if (place is { } index) _dropped(index);
    }

    /// <summary>
    /// A transparent window over the main window that shows the dock places. It takes no focus and no mouse input.
    /// </summary>
    private sealed class DockTargetsWindow : Form
    {
        private const int WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_TOOL_WINDOW = 0x80;
        private const int WS_EX_NO_ACTIVATE = 0x08000000;
        private const double OPACITY = 0.7;
        private const double INACTIVE_AMOUNT = 0.3;

        // A color that no strip can have, because the strips have a tint of the highlight color or that color itself.
        private static readonly Color CLEAR = Color.FromArgb(1, 2, 3);

        public DockTargetsWindow(Rectangle bounds, IReadOnlyList<Rectangle> strips)
        {
            Strips = strips;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            BackColor = CLEAR;
            TransparencyKey = CLEAR;
            Opacity = OPACITY;
            DoubleBuffered = true;
        }

        /// <summary>The strips in screen coordinates.</summary>
        public IReadOnlyList<Rectangle> Strips { get; }

        /// <summary>The index of the marked strip.</summary>
        [System.ComponentModel.Browsable(false)]
        [System.ComponentModel.DesignerSerializationVisibility(
            System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int? Active
        {
            get;
            set
            {
                if (value == field) return;
                field = value;
                Invalidate();
            }
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var result = base.CreateParams;
                result.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOL_WINDOW | WS_EX_NO_ACTIVATE;
                return result;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using var strong = new SolidBrush(AppColors.Highlight);
            using var weak = new SolidBrush(HighlightColors.Mix(Color.Gray, AppColors.Highlight, INACTIVE_AMOUNT));
            for (var i = 0; i < Strips.Count; i++)
                e.Graphics.FillRectangle(i == Active ? strong : weak, RectangleToClient(Strips[i]));
        }
    }
}
