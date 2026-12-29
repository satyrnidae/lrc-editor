// Zoomable waveform with a played/unplayed color split, beat ticks and a 1 px playhead. A click requests a seek.
// A drag jogs the playhead, Shift+drag selects a time range, and a right-click requests a menu.
// The wheel zooms around the pointer. Shift+wheel, a sideways wheel or a drag with the middle button scrolls.
using System.ComponentModel;
using LrcEditor.Core;

namespace LrcEditor;

public sealed class WaveformControl : Control
{
    // Neutral grays, so that the played color from the system highlight color stands out on any hue.
    private static readonly Color BACKGROUND = Color.FromArgb(32, 32, 32);
    private static readonly Color UNPLAYED = Color.FromArgb(100, 100, 100);
    private static readonly Color PLAYHEAD = Color.White;
    private static readonly Color SECTION_LINE = Color.FromArgb(200, 200, 200);

    // Drawn over the waveform. The alpha value keeps the waveform and the grid lines visible.
    private static readonly Color SELECTION = Color.FromArgb(60, 255, 255, 255);

    /// <summary>Read at each paint, so that a change of the Windows colors shows at the next repaint.</summary>
    private static Color Played => HighlightColors.Played(AppColors.Highlight);

    private PeakData? _peaks;
    private long _positionMs;
    private long _durationMs;
    private double? _progress;
    private const int WM_MOUSE_H_WHEEL = 0x020E;
    private const double ZOOM_PER_NOTCH = 1.25;
    private const double SCROLL_PER_NOTCH = 0.1;

    private readonly HScrollBar _scrollBar = new() { Dock = DockStyle.Bottom, Height = 12 };
    private TempoMap? _grid;
    private WaveformView _view = WaveformView.Fit(1);
    private bool _syncingScrollBar;

    // The pixel column and the time of the mouse button press, while the left button is down.
    private (int X, long Ms)? _dragStart;
    private bool _dragging;

    // The drag selects a time range. A drag without Shift moves the playhead.
    private bool _selecting;

    // The time under the pointer during a drag with the middle button. The view moves so that it stays there.
    private long? _panMs;

    // Pans the view while a jog holds the pointer past a side.
    private readonly EdgePan _edgePan;

    public WaveformControl()
    {
        _edgePan = new EdgePan((x, elapsed) =>
        {
            SetView(_view.PanAtEdge(x, ClientSize.Width, elapsed, _durationMs));
            Jog(x);
        });
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw, true);
        BackColor = BACKGROUND;
        Cursor = Cursors.Hand;
        _scrollBar.Cursor = Cursors.Default;
        _scrollBar.Scroll += (_, _) =>
        {
            if (!_syncingScrollBar) SetView(_view.ScrollTo(_scrollBar.Value, _durationMs));
        };
        Controls.Add(_scrollBar);
        SetView(_view);
    }

    public event Action<long>? SeekRequested;

    /// <summary>The user drags the playhead to this time.</summary>
    public event Action<long>? JogRequested;

    /// <summary>The user released the playhead after a drag.</summary>
    public event Action? JogEnded;

    /// <summary>A right-click on the waveform, with the pointer position and its time.</summary>
    public event Action<Point, long>? MenuRequested;

    /// <summary>Moves the ends of a selection, for example to the beat grid.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<long, long> SnapTime { get; set; } = ms => ms;

    /// <summary>The time range that the user selected with Shift+drag. It is never empty.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public (long FromMs, long ToMs)? Selection
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Invalidate();
        }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PeakData? Peaks { get => _peaks; set { _peaks = value; Invalidate(); } }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public long DurationMs
    {
        get => _durationMs;
        set
        {
            _durationMs = value;
            EndDrag();
            Selection = null;
            SetView(WaveformView.Fit(value));
        }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public long PositionMs
    {
        get => _positionMs;
        set
        {
            if (_positionMs == value) return;
            var old = _positionMs;
            _positionMs = value;
            // A playhead that leaves a zoomed view, by playback or by a seek, pages the view. A pan holds the view.
            if (_panMs is null && _view.IsZoomed(_durationMs))
            {
                var next = _view.Follow(old, value, _durationMs);
                if (next != _view) SetView(next);
            }
            Invalidate();
        }
    }

    /// <summary>If the view is zoomed and the playhead is outside it, pages the view to the playhead.</summary>
    public void ShowPlayhead()
    {
        if (!_view.IsZoomed(_durationMs)) return;
        var next = _view.EnsureVisible(_positionMs, _durationMs);
        if (next != _view) SetView(next);
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TempoMap? Grid { get => _grid; set { _grid = value; Invalidate(); } }

    /// <summary>
    /// The grid division in beats, for example 0.25 for 1/16 notes, or GridSettings.AUTO_DIVISION. Lines between
    /// beats show it.
    /// </summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Division
    {
        get;
        set
        {
            field = value;
            Invalidate();
        }
    } = 1;

    /// <summary>Non-null shows a decoding bar instead of the waveform.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double? Progress { get => _progress; set { _progress = value; Invalidate(); } }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Middle && _dragStart is null && _peaks is not null && _view.IsZoomed(_durationMs))
        {
            _panMs = TimeAt(e.X);
            Cursor = Cursors.SizeWE;
        }
        if (e.Button != MouseButtons.Left || _panMs is not null || _peaks is null || _durationMs <= 0) return;
        Selection = null;
        var ms = TimeAt(e.X);
        _dragStart = (e.X, ms);
        _dragging = false;
        _selecting = ModifierKeys.HasFlag(Keys.Shift);
        SeekRequested?.Invoke(ms);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_panMs is { } panMs)
        {
            SetView(_view.PanTo(panMs, e.X, ClientSize.Width, _durationMs));
            return;
        }
        if (_dragStart is not { } start) return;
        // A small move of the pointer during a click is not a drag.
        if (!_dragging && Math.Abs(e.X - start.X) < SystemInformation.DragSize.Width) return;
        _dragging = true;
        if (!_selecting)
        {
            Jog(e.X);
            _edgePan.Track(e.X, ClientSize.Width);
            return;
        }
        var (a, b) = (SelectionEnd(start.Ms), SelectionEnd(TimeAt(e.X)));
        Selection = a == b ? null : (Math.Min(a, b), Math.Max(a, b));
    }

    /// <summary>
    /// The pointer can leave the waveform. The playhead stays at the edge of the view, so that the view does not page.
    /// </summary>
    private void Jog(int x)
    {
        var ms = TimeAt(Math.Clamp(x, 0, Math.Max(0, ClientSize.Width - 1)));
        JogRequested?.Invoke(ms);
        PositionMs = ms;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button is MouseButtons.Left or MouseButtons.Middle) EndDrag();
        if (e.Button != MouseButtons.Right || _panMs is not null || _dragStart is not null || _peaks is null || _durationMs <= 0 ||
            !ClientRectangle.Contains(e.Location)) return;
        var ms = TimeAt(e.X);
        if (Selection is { } range && (ms < range.FromMs || ms > range.ToMs)) Selection = null;
        MenuRequested?.Invoke(e.Location, ms);
    }

    /// <summary>The drag ends with the mouse capture, also if another window takes it.</summary>
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) EndDrag();
    }

    private void EndDrag()
    {
        _edgePan.Stop();
        if (_panMs is not null) Cursor = Cursors.Hand;
        _panMs = null;
        var jogged = _dragStart is not null && _dragging && !_selecting;
        _dragStart = null;
        if (jogged) JogEnded?.Invoke();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _edgePan.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>The song start and end stay exact, so that a range up to them leaves no short rest.</summary>
    private long SelectionEnd(long ms) => ms <= 0 || ms >= _durationMs ? ms : SnapTime(ms);

    /// <summary>The song time under the mouse pointer, or null if the pointer is not on the waveform.</summary>
    [Browsable(false)]
    public long? PointerMs
    {
        get
        {
            if (_peaks is null || _durationMs <= 0) return null;
            var point = PointToClient(Cursor.Position);
            return ClientRectangle.Contains(point) ? TimeAt(point.X) : null;
        }
    }

    private long TimeAt(int x) => Math.Clamp(_view.XToMs(x, ClientSize.Width), 0, _durationMs);

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        if (_peaks is null || _durationMs <= 0) return;
        var notches = e.Delta / 120.0;
        if ((ModifierKeys & Keys.Shift) != 0) ScrollNotches(-notches);
        else SetView(_view.ZoomAt(Math.Pow(ZOOM_PER_NOTCH, notches), e.X, ClientSize.Width, _durationMs));
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSE_H_WHEEL && _peaks is not null && _durationMs > 0)
        {
            // The high word of wParam is the signed wheel delta. A positive value means a scroll to the right.
            var delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
            ScrollNotches(delta / 120.0);
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    private void ScrollNotches(double notches) =>
        SetView(_view.ScrollBy((long)(notches * SCROLL_PER_NOTCH * _view.SpanMs), _durationMs));

    private void SetView(WaveformView view)
    {
        _view = view;
        _syncingScrollBar = true;
        try
        {
            // The bar always shows, so that the waveform keeps its height. A page of the full range disables it.
            if (view.IsZoomed(_durationMs))
            {
                _scrollBar.Minimum = 0;
                _scrollBar.Maximum = (int)Math.Min(int.MaxValue, _durationMs);
                _scrollBar.LargeChange = (int)Math.Max(1, view.SpanMs);
                _scrollBar.SmallChange = (int)Math.Max(1, view.SpanMs / 10);
                _scrollBar.Value = (int)Math.Clamp(view.StartMs, 0, _scrollBar.Maximum);
            }
            else
            {
                _scrollBar.Value = 0;
                _scrollBar.Maximum = 1;
                _scrollBar.LargeChange = 2;
            }
        }
        finally
        {
            _syncingScrollBar = false;
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var w = ClientSize.Width;
        var h = ClientSize.Height - _scrollBar.Height;
        g.Clear(BACKGROUND);

        if (_progress is { } p)
        {
            using var dim = new SolidBrush(UNPLAYED);
            using var fill = new SolidBrush(Played);
            var barY = h / 2 - 2;
            g.FillRectangle(dim, 8, barY, w - 16, 4);
            g.FillRectangle(fill, 8, barY, (int)((w - 16) * p), 4);
            TextRenderer.DrawText(g, "Decoding...", Font, new Point(8, barY - 20), UNPLAYED);
            return;
        }
        if (_peaks is null || _peaks.Max.Length == 0) return;

        var mid = h / 2f;
        var half = h / 2f - 2;
        var headX = _view.MsToX(_positionMs, w);
        WaveformTicks.Draw(g, _grid, Division, _view, _durationMs, w, 0, h);
        using var playedPen = new Pen(Played);
        using var unplayedPen = new Pen(UNPLAYED);
        var count = _peaks.Max.Length;
        var duration = Math.Max(1, _durationMs);
        for (var x = 0; x < w; x++)
        {
            // Each column takes the min and max of the peak buckets in its time range.
            var from = (int)(_view.XToMs(x, w) * count / duration);
            var to = (int)(_view.XToMs(x + 1, w) * count / duration);
            var (min, max) = _peaks.Range(from, to);
            var top = mid - max * half;
            var bottom = mid - min * half;
            if (bottom - top < 1) bottom = top + 1;
            g.DrawLine(x < headX ? playedPen : unplayedPen, x, top, x, bottom);
        }
        DrawSelection(g, w, h);
        DrawSections(g, w, h);
        if (headX >= 0 && headX <= w)
        {
            using var headPen = new Pen(PLAYHEAD);
            g.DrawLine(headPen, headX, 0, headX, h);
        }
    }

    private void DrawSelection(Graphics g, int w, int h)
    {
        if (Selection is not { } range) return;
        var left = Math.Max(0, _view.MsToX(range.FromMs, w));
        var right = Math.Min(w, _view.MsToX(range.ToMs, w));
        if (right < left) return;
        using var brush = new SolidBrush(SELECTION);
        g.FillRectangle(brush, left, 0, Math.Max(1, right - left), h);
    }

    /// <summary>
    /// A line at the start of each tempo section, with the BPM next to it unless the section only restarts the bar. A
    /// song with one tempo shows none. The label of a section that starts left of the view sits at the left edge. A
    /// label that would cover the previous one is left out.
    /// </summary>
    private void DrawSections(Graphics g, int w, int h)
    {
        if (_grid is not { Sections.Count: > 1 } grid || _durationMs <= 0) return;
        using var pen = new Pen(SECTION_LINE);
        var labelEnd = 0;
        for (var i = grid.IndexAt(_view.StartMs); i < grid.Sections.Count; i++)
        {
            var section = grid.Sections[i];
            var x = _view.MsToX(section.StartMs, w);
            if (x > w) break;
            if (i > 0 && x >= 0) g.DrawLine(pen, x, 0, x, h);
            var left = Math.Max(0, x + 1);
            // A bar restart keeps the BPM, so it gets a label only at the left edge of the view.
            if (left < labelEnd || (section.RestartsBar && x > 0)) continue;
            var label = $"{section.Bpm:0.##}";
            TextRenderer.DrawText(g, label, Font, new Point(left, 0), SECTION_LINE, BACKGROUND);
            labelEnd = left + TextRenderer.MeasureText(g, label, Font).Width;
        }
    }

    /// <summary>The grid size in beats that the waveform shows. See WaveformTicks.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double EffectiveDivision =>
        WaveformTicks.EffectiveDivision(_grid, Division, _view, ClientSize.Width);
}
