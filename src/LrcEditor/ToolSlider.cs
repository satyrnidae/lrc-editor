// A horizontal slider for toolbars. Unlike TrackBar, it lets the toolbar background show through.
using System.ComponentModel;
using System.Windows.Forms.VisualStyles;
using LrcEditor.Core;

namespace LrcEditor;

/// <summary>
/// Draws the track and the pentagonal thumb (pointing down) with the system trackbar style, on a transparent
/// background. RoundThumb draws a circle instead, and FillColor fills the track to the left of the thumb. The mouse
/// drags or clicks the thumb to a value, and the mouse wheel steps it. Only the Tab key gives the slider the focus. The
/// arrow keys then step it, and Home and End go to the ends.
/// </summary>
public sealed class ToolSlider : Control
{
    // The system size of the bottom-pointing thumb. The thumb is in the vertical middle of the control.
    private const int THUMB_WIDTH = 11;
    private const int THUMB_HEIGHT = 19;
    private const int TRACK_HEIGHT = 4;
    private const int ROUND_THUMB_SIZE = 13;
    private const int STOP_MARK_HEIGHT = 3;

    /// <summary>The space between the track and the marks.</summary>
    private const int STOP_MARK_GAP = 2;


    private int _minimum;
    private int _maximum = 10;
    private int _value;
    private bool _dragging;
    private bool _hot;
    private bool _roundThumb;
    private bool _showStops;
    // The share of black or white in the highlight thumb under the mouse or during a drag.
    private const double THUMB_SHADE = 0.25;

    /// <summary>The space between the top of the slider and the top of the tooltip, in pixels at 96 DPI.</summary>
    private const int TOOLTIP_OFFSET = 24;

    private Color _fillColor = Color.Empty;
    private ToolTip? _valueTip;

    /// <summary>The time from the last wheel step until the tooltip closes, in milliseconds.</summary>
    private const int WHEEL_TIP_MS = 1000;

    private System.Windows.Forms.Timer? _wheelTipTimer;

    public ToolSlider()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint
            | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        TabStop = true;
    }

    public event EventHandler? ValueChanged;

    /// <summary>
    /// The text of a tooltip above the thumb during a mouse drag or after a wheel step. Null shows no tooltip.
    /// </summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<int, string>? ValueText { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Minimum
    {
        get => _minimum;
        set
        {
            _minimum = value;
            _maximum = Math.Max(_maximum, value);
            Value = _value;
            Invalidate();
        }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Maximum
    {
        get => _maximum;
        set
        {
            _maximum = value;
            _minimum = Math.Min(_minimum, value);
            Value = _value;
            Invalidate();
        }
    }

    /// <summary>The value, clamped to [Minimum, Maximum]. A change raises ValueChanged.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            var clamped = Math.Clamp(value, _minimum, _maximum);
            if (clamped == _value) return;
            _value = clamped;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>True draws a circular thumb. False draws the system pentagonal thumb.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool RoundThumb
    {
        get => _roundThumb;
        set
        {
            _roundThumb = value;
            Invalidate();
        }
    }

    /// <summary>True draws a small vertical mark under the track at each value.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowStops
    {
        get => _showStops;
        set
        {
            _showStops = value;
            Invalidate();
        }
    }

    /// <summary>The color of the track to the left of the thumb. Color.Empty leaves the track unfilled.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Color FillColor
    {
        get => _fillColor;
        set
        {
            _fillColor = value;
            Invalidate();
        }
    }

    private int ThumbWidth => _roundThumb ? ROUND_THUMB_SIZE : THUMB_WIDTH;
    private int ThumbHeight => _roundThumb ? ROUND_THUMB_SIZE : THUMB_HEIGHT;

    // The thumb center moves between these x positions, so that the thumb stays inside the control.
    private int TrackLeft => ThumbWidth / 2;
    private int TrackWidth => Math.Max(1, ClientSize.Width - ThumbWidth);

    // The middle of the track. The track is in the vertical middle of the control, level with the toolbar text.
    private int TrackCenterY => ClientSize.Height / 2;

    private Rectangle ThumbBounds()
    {
        var x = SliderGeometry.XOf(_value, TrackLeft, TrackWidth, _minimum, _maximum) - ThumbWidth / 2;
        var height = Math.Min(ThumbHeight, ClientSize.Height);
        return new Rectangle(x, (ClientSize.Height - height) / 2, ThumbWidth, height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var thumb = ThumbBounds();
        var track = new Rectangle(TrackLeft, TrackCenterY - TRACK_HEIGHT / 2, TrackWidth, TRACK_HEIGHT);
        if (TrackBarRenderer.IsSupported) TrackBarRenderer.DrawHorizontalTrack(e.Graphics, track);
        else ControlPaint.DrawBorder3D(e.Graphics, track, Border3DStyle.Sunken);
        DrawFill(e.Graphics, track, thumb);
        if (_showStops) DrawStops(e.Graphics);
        if (_roundThumb) DrawRoundThumb(e.Graphics, thumb);
        else if (AppColors.IsCustom) DrawHighlightThumb(e.Graphics, thumb);
        else if (TrackBarRenderer.IsSupported)
            TrackBarRenderer.DrawBottomPointingThumb(e.Graphics, thumb, ThumbState());
        else DrawClassicThumb(e.Graphics, thumb);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
    }

    /// <summary>Fills the inside of the track from its left end to the thumb center with FillColor.</summary>
    private void DrawFill(Graphics g, Rectangle track, Rectangle thumb)
    {
        if (_fillColor.IsEmpty) return;
        var right = thumb.Left + thumb.Width / 2;
        var fill = Rectangle.FromLTRB(track.Left, track.Top, right, track.Bottom);
        if (fill.Width <= 0) return;
        using var brush = new SolidBrush(Enabled ? _fillColor : SystemColors.ControlDark);
        g.FillRectangle(brush, fill);
    }

    /// <summary>The marks are at the thumb centers, and the thumb covers the mark of the current value.</summary>
    private void DrawStops(Graphics g)
    {
        using var brush = new SolidBrush(Enabled ? SystemColors.ControlDarkDark : SystemColors.ControlDark);
        var top = TrackCenterY + TRACK_HEIGHT / 2 + STOP_MARK_GAP;
        for (var value = _minimum; value <= _maximum; value++)
        {
            var x = SliderGeometry.XOf(value, TrackLeft, TrackWidth, _minimum, _maximum);
            g.FillRectangle(brush, x, top, 1, STOP_MARK_HEIGHT);
        }
    }

    /// <summary>
    /// A circle with a system border. The border takes the highlight color when the mouse is over the thumb or
    /// drags it.
    /// </summary>
    private void DrawRoundThumb(Graphics g, Rectangle thumb)
    {
        var circle = new Rectangle(thumb.X, thumb.Y, thumb.Width - 1, thumb.Height - 1);
        var smoothing = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var face = !Enabled || _dragging ? SystemColors.ControlLight : SystemColors.Window;
        var edge = !Enabled ? SystemColors.ControlDark : _dragging || _hot ? AppColors.Highlight
            : SystemColors.ControlDarkDark;
        using (var brush = new SolidBrush(face)) g.FillEllipse(brush, circle);
        using (var pen = new Pen(edge)) g.DrawEllipse(pen, circle);
        g.SmoothingMode = smoothing;
    }

    /// <summary>
    /// The pointed thumb in the highlight color. Windows cannot draw it in another color. It is darker under the mouse
    /// and lighter during a drag.
    /// </summary>
    private void DrawHighlightThumb(Graphics g, Rectangle thumb)
    {
        var color = !Enabled ? SystemColors.ControlDark
            : _dragging ? HighlightColors.Mix(AppColors.Highlight, Color.White, THUMB_SHADE)
            : _hot ? HighlightColors.Mix(AppColors.Highlight, Color.Black, THUMB_SHADE)
            : AppColors.Highlight;
        var points = PointedThumb(thumb);
        using var brush = new SolidBrush(color);
        using var pen = new Pen(color);
        g.FillPolygon(brush, points);
        g.DrawPolygon(pen, points);
    }

    /// <summary>The pointed thumb for systems without visual styles.</summary>
    private void DrawClassicThumb(Graphics g, Rectangle thumb)
    {
        var points = PointedThumb(thumb);
        using var fill = new SolidBrush(Enabled ? SystemColors.Control : SystemColors.ControlLight);
        g.FillPolygon(fill, points);
        g.DrawPolygon(SystemPens.ControlDarkDark, points);
    }

    /// <summary>A pentagon: a square body and a point at the bottom.</summary>
    private static Point[] PointedThumb(Rectangle thumb)
    {
        var tip = thumb.Bottom - 1;
        var shoulder = tip - thumb.Width / 2;
        return
        [
            new(thumb.Left, thumb.Top), new(thumb.Right - 1, thumb.Top), new(thumb.Right - 1, shoulder),
            new(thumb.Left + thumb.Width / 2, tip), new(thumb.Left, shoulder),
        ];
    }

    private TrackBarThumbState ThumbState() =>
        !Enabled ? TrackBarThumbState.Disabled
        : _dragging ? TrackBarThumbState.Pressed
        : _hot ? TrackBarThumbState.Hot
        : TrackBarThumbState.Normal;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        // The slider does not take the focus, so that the arrow keys keep their action in the window after a click.
        _dragging = true;
        Capture = true;
        Value = SliderGeometry.ValueAt(e.X, TrackLeft, TrackWidth, _minimum, _maximum);
        ShowValueTip();
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            var old = _value;
            Value = SliderGeometry.ValueAt(e.X, TrackLeft, TrackWidth, _minimum, _maximum);
            if (_value != old) ShowValueTip();
            return;
        }
        var hot = ThumbBounds().Contains(e.Location);
        if (hot == _hot) return;
        _hot = hot;
        Invalidate();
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
        HideValueTip();
        Invalidate();
    }

    private void ShowValueTip()
    {
        if (ValueText is null) return;
        _wheelTipTimer?.Stop();
        // Without the fade, the tooltip follows the thumb at once.
        _valueTip ??= new ToolTip { UseAnimation = false, UseFading = false, ShowAlways = true };
        _valueTip.Show(ValueText(_value), this, ThumbBounds().Left, -TOOLTIP_OFFSET * DeviceDpi / 96);
    }

    private void HideValueTip()
    {
        _wheelTipTimer?.Stop();
        _valueTip?.Hide(this);
    }

    /// <summary>
    /// The wheel has no end event, so a timer closes the tooltip. Each wheel step restarts the timer.
    /// </summary>
    private void ShowWheelTip()
    {
        ShowValueTip();
        if (_dragging || ValueText is null) return;
        if (_wheelTipTimer is null)
        {
            _wheelTipTimer = new System.Windows.Forms.Timer { Interval = WHEEL_TIP_MS };
            _wheelTipTimer.Tick += (_, _) => HideValueTip();
        }
        _wheelTipTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _wheelTipTimer?.Dispose();
            _valueTip?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_hot) return;
        _hot = false;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Value += Math.Sign(e.Delta);
        if (e.Delta != 0) ShowWheelTip();
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Left or Keys.Down:
                Value--;
                break;
            case Keys.Right or Keys.Up:
                Value++;
                break;
            case Keys.Home:
                Value = _minimum;
                break;
            case Keys.End:
                Value = _maximum;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }
}
