// Zoomable waveform with a played/unplayed color split, beat ticks and a 1 px playhead. A click requests a seek.
// The wheel zooms around the pointer, Shift+wheel or a sideways wheel scrolls, a double-click fits the whole song.
using System.ComponentModel;
using LrcEditor.Core;

namespace LrcEditor;

public sealed class WaveformControl : Control
{
    // Neutral grays, so that the played color from the system highlight color stands out on any hue.
    private static readonly Color BACKGROUND = Color.FromArgb(32, 32, 32);
    private static readonly Color UNPLAYED = Color.FromArgb(100, 100, 100);
    private static readonly Color PLAYHEAD = Color.White;
    private static readonly Color BEAT_TICK = Color.FromArgb(62, 62, 62);
    private static readonly Color BAR_TICK = Color.FromArgb(115, 115, 115);
    private static readonly Color SUB_TICK = Color.FromArgb(44, 44, 44);

    // Grid lines between beats closer than this many pixels are not drawn, so a zoomed-out view stays readable.
    private const double MIN_SUB_SPACING_PX = 4;

    /// <summary>Read at each paint, so that a change of the Windows colors shows at the next repaint.</summary>
    private static Color Played => HighlightColors.Played(SystemColors.Highlight);

    private PeakData? _peaks;
    private long _positionMs;
    private long _durationMs;
    private double? _progress;
    private const int WM_MOUSE_H_WHEEL = 0x020E;
    private const double ZOOM_PER_NOTCH = 1.25;
    private const double SCROLL_PER_NOTCH = 0.1;

    private readonly HScrollBar _scrollBar = new() { Dock = DockStyle.Bottom, Height = 12, Visible = false };
    private BeatGrid? _grid;
    private WaveformView _view = WaveformView.Fit(1);
    private bool _syncingScrollBar;

    public WaveformControl()
    {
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
    }

    public event Action<long>? SeekRequested;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PeakData? Peaks { get => _peaks; set { _peaks = value; Invalidate(); } }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public long DurationMs
    {
        get => _durationMs;
        set
        {
            _durationMs = value;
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
            // A playhead that leaves a zoomed view, by playback or by a seek, pages the view.
            if (_view.IsZoomed(_durationMs))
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
    public BeatGrid? Grid { get => _grid; set { _grid = value; Invalidate(); } }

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
        if (e.Button != MouseButtons.Left || _peaks is null || _durationMs <= 0) return;
        SeekRequested?.Invoke(Math.Clamp(_view.XToMs(e.X, ClientSize.Width), 0, _durationMs));
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && _durationMs > 0) SetView(WaveformView.Fit(_durationMs));
    }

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
            var zoomed = view.IsZoomed(_durationMs);
            if (zoomed)
            {
                _scrollBar.Minimum = 0;
                _scrollBar.Maximum = (int)Math.Min(int.MaxValue, _durationMs);
                _scrollBar.LargeChange = (int)Math.Max(1, view.SpanMs);
                _scrollBar.SmallChange = (int)Math.Max(1, view.SpanMs / 10);
                _scrollBar.Value = (int)Math.Clamp(view.StartMs, 0, _scrollBar.Maximum);
            }
            _scrollBar.Visible = zoomed;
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
        var h = ClientSize.Height - (_scrollBar.Visible ? _scrollBar.Height : 0);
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
        DrawTicks(g, w, h);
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
        if (headX >= 0 && headX <= w)
        {
            using var headPen = new Pen(PLAYHEAD);
            g.DrawLine(headPen, headX, 0, headX, h);
        }
    }

    /// <summary>
    /// Thin beat ticks and brighter bar ticks. A bar tick wins a pixel column that a beat tick shares.
    /// </summary>
    private void DrawTicks(Graphics g, int w, int h)
    {
        if (_grid is null || _durationMs <= 0) return;
        DrawSubdivisions(g, w, h);
        using var beatPen = new Pen(BEAT_TICK);
        using var barPen = new Pen(BAR_TICK);
        foreach (var (x, isBar) in WaveformGeometry.TickColumns(_grid.Beats(_durationMs), w, _view))
            g.DrawLine(isBar ? barPen : beatPen, x, 0, x, h);
    }

    /// <summary>
    /// The grid size in beats that the waveform shows. For Auto it follows the zoom: the finest size whose lines are
    /// at least AdaptiveGrid.MIN_SPACING_PX apart. A fixed size stays as it is.
    /// </summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double EffectiveDivision =>
        _grid is null ? GridSettings.IsAuto(Division) ? 1 : Division
            : AdaptiveGrid.Resolve(Division, _grid.BeatMs, _view.SpanMs, ClientSize.Width);

    private void DrawSubdivisions(Graphics g, int w, int h)
    {
        var division = EffectiveDivision;
        if (_grid is null || division >= 1) return;
        var spacing = _grid.BeatMs * division * w / Math.Max(1, _view.SpanMs);
        if (spacing < MIN_SUB_SPACING_PX) return;
        using var subPen = new Pen(SUB_TICK);
        var points = _grid.Subdivisions(_durationMs, division).Select(ms => (ms, false));
        foreach (var (x, _) in WaveformGeometry.TickColumns(points, w, _view)) g.DrawLine(subPen, x, 0, x, h);
    }
}
