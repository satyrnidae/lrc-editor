// A horizontal slider for toolbars. Unlike TrackBar, it lets the toolbar background show through.
using System.ComponentModel;
using System.Windows.Forms.VisualStyles;
using LrcEditor.Core;

namespace LrcEditor;

/// <summary>
/// Draws the track and the pentagonal thumb (pointing down) with the system trackbar style, on a transparent
/// background. RoundThumb draws a circle instead, and FillColor fills the track to the left of the thumb. The mouse
/// drags or clicks the thumb to a value, the arrow keys and the mouse wheel step it, and Home and End go to the ends.
/// </summary>
internal sealed class ToolSlider : Control
{
    // The system size of the bottom-pointing thumb. The thumb is in the vertical middle of the control.
    private const int THUMB_WIDTH = 11;
    private const int THUMB_HEIGHT = 19;
    private const int TRACK_HEIGHT = 4;
    private const int ROUND_THUMB_SIZE = 13;

    private int _minimum;
    private int _maximum = 10;
    private int _value;
    private bool _dragging;
    private bool _hot;
    private bool _roundThumb;
    private Color _fillColor = Color.Empty;

    public ToolSlider()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint
            | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
            | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        TabStop = true;
    }

    public event EventHandler? ValueChanged;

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
        if (_roundThumb) DrawRoundThumb(e.Graphics, thumb);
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
        var edge = !Enabled ? SystemColors.ControlDark : _dragging || _hot ? SystemColors.Highlight
            : SystemColors.ControlDarkDark;
        using (var brush = new SolidBrush(face)) g.FillEllipse(brush, circle);
        using (var pen = new Pen(edge)) g.DrawEllipse(pen, circle);
        g.SmoothingMode = smoothing;
    }

    /// <summary>A pentagon for systems without visual styles: a square body and a point at the bottom.</summary>
    private void DrawClassicThumb(Graphics g, Rectangle thumb)
    {
        var tip = thumb.Bottom - 1;
        var shoulder = tip - thumb.Width / 2;
        Point[] points =
        [
            new(thumb.Left, thumb.Top), new(thumb.Right - 1, thumb.Top), new(thumb.Right - 1, shoulder),
            new(thumb.Left + thumb.Width / 2, tip), new(thumb.Left, shoulder),
        ];
        using var fill = new SolidBrush(Enabled ? SystemColors.Control : SystemColors.ControlLight);
        g.FillPolygon(fill, points);
        g.DrawPolygon(SystemPens.ControlDarkDark, points);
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
        Focus();
        _dragging = true;
        Capture = true;
        Value = SliderGeometry.ValueAt(e.X, TrackLeft, TrackWidth, _minimum, _maximum);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            Value = SliderGeometry.ValueAt(e.X, TrackLeft, TrackWidth, _minimum, _maximum);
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
        if (!_dragging) return;
        _dragging = false;
        Capture = false;
        Invalidate();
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
