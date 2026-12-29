// The lower part of the Set word timings window: a zoomed waveform with a marker at the start of each timed word and
// at the end of the line, and the lines that join the markers to the words in the edit box above.
using System.ComponentModel;
using System.Drawing.Drawing2D;
using LrcEditor.Core;

namespace LrcEditor;

public sealed class WordTimingView : Control
{
    private static readonly Color BACKGROUND = Color.FromArgb(32, 32, 32);
    private static readonly Color WAVE = Color.FromArgb(100, 100, 100);
    private static readonly Color CONNECTOR = Color.FromArgb(190, 190, 190);
    private static readonly Color PLAYHEAD = Color.White;

    // Sizes in pixels at 96 DPI.
    private const int CHANNEL_HEIGHT = 110;
    private const int BRACKET_TOP = 3;
    private const int BRACKET_HEIGHT = 5;
    private const int LANE_GAP = 4;
    private const int GRAB_DISTANCE = 4;
    private const int END_MARK_DISTANCE = 6;

    private const int WM_MOUSE_H_WHEEL = 0x020E;
    private const long MIN_SPAN_MS = 1000;
    private const double ZOOM_PER_NOTCH = 1.25;
    private const double SCROLL_PER_NOTCH = 0.1;

    private WaveformView _view = WaveformView.Fit(1);
    private PeakData? _peaks;
    private long _positionMs;
    private (int First, int Last)? _selection;

    // The pointer column of the press while the left button is down, and if the pointer moved enough for a drag.
    private int? _pressX;
    private bool _moved;

    // The distance from the pointer to the marker during a Shift+drag of words. Null for a drag of the playhead.
    private int? _dragOffset;

    // True while a Shift+drag moves the end of the line and not a word.
    private bool _dragsEnd;

    // The time under the pointer during a drag with the middle button. The view moves so that it stays there.
    private long? _panMs;

    // Pans the view while a jog holds the pointer past a side.
    private readonly EdgePan _edgePan;

    public WordTimingView()
    {
        _edgePan = new EdgePan((x, elapsed) =>
        {
            _view = _view.PanAtEdge(x, ClientSize.Width, elapsed, DurationMs);
            Invalidate();
            Jog(x);
        });
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw, true);
        BackColor = BACKGROUND;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public WordTimingEditor? Editor { get; set; }

    /// <summary>
    /// The left and right pixel column of a word range in the edit box, or null if the box does not show it.
    /// </summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<int, int, (int Left, int Right)?>? WordColumns { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public long DurationMs { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public PeakData? Peaks
    {
        get => _peaks;
        set
        {
            if (ReferenceEquals(_peaks, value)) return;
            _peaks = value;
            Invalidate();
        }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public TempoMap? Grid { get; set; }

    /// <summary>The grid size in beats, or GridSettings.AUTO_DIVISION.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Division { get; set; }

    /// <summary>
    /// The grid size in beats at the current zoom. Auto is one size finer than in the main window at the same zoom.
    /// </summary>
    public double EffectiveDivision =>
        WaveformTicks.EffectiveDivision(Grid, Division, _view, ClientSize.Width, AdaptiveGrid.FINE_SPACING_PX);

    /// <summary>
    /// The words that a click in the waveform sets. If no word is selected, a click moves the playhead.
    /// A drag always moves the playhead, and Shift+drag moves the words.
    /// </summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public (int First, int Last)? Selection
    {
        get => _selection;
        set
        {
            if (_selection == value) return;
            _selection = value;
            Invalidate();
        }
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public long PositionMs
    {
        get => _positionMs;
        set
        {
            if (_positionMs == value) return;
            var view = _view.Follow(_positionMs, value, DurationMs);
            _positionMs = value;
            _view = _pressX is null && _panMs is null ? view : _view;
            Invalidate();
        }
    }

    /// <summary>The user put the selected words at a time.</summary>
    public event Action<long>? TimeRequested;

    /// <summary>The user moved the end of the line to a time.</summary>
    public event Action<long>? EndRequested;

    /// <summary>
    /// One object for each Shift+drag of a time, so that a drag forms one undo step. Null outside a drag.
    /// </summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public object? TimeDrag { get; private set; }

    /// <summary>The user pressed the marker of a word.</summary>
    public event Action<int>? WordPressed;

    public event Action<long>? SeekRequested;

    /// <summary>The user drags the playhead to this time.</summary>
    public event Action<long>? JogRequested;

    /// <summary>The user released the playhead after a drag.</summary>
    public event Action? JogEnded;

    /// <summary>The user clicked between the text and the waveform.</summary>
    public event Action? DeselectRequested;

    public void Show(long fromMs, long toMs)
    {
        var span = Math.Clamp(toMs - fromMs, Math.Min(MIN_SPAN_MS, Math.Max(1, DurationMs)), Math.Max(1, DurationMs));
        _view = new WaveformView(0, span).ScrollTo(fromMs, DurationMs);
        Invalidate();
    }

    /// <summary>Scrolls to a time if it is outside the view.</summary>
    public void Reveal(long ms)
    {
        _view = _view.EnsureVisible(ms, DurationMs);
        Invalidate();
    }

    private int Scaled(int pixels) => pixels * DeviceDpi / 96;

    private int ChannelHeight => Math.Min(Scaled(CHANNEL_HEIGHT), ClientSize.Height / 2);

    /// <summary>The timed word whose marker is nearest to a pixel column and in reach, or null.</summary>
    private int? MarkerAt(int x)
    {
        if (Editor is not { } editor) return null;
        int? found = null;
        var best = Scaled(GRAB_DISTANCE) + 1;
        for (var i = 0; i < editor.Times.Count; i++)
        {
            if (editor.Times[i] is not { } ms) continue;
            var distance = Math.Abs(_view.MsToX(ms, ClientSize.Width) - x);
            if (distance >= best) continue;
            best = distance;
            found = i;
        }
        return found;
    }

    /// <summary>True if the marker of the line end is in reach and nearer than each word marker.</summary>
    private bool IsEndAt(int x)
    {
        if (Editor is not { EndMs: { } end } editor) return false;
        var distance = Distance(end);
        return distance <= Scaled(GRAB_DISTANCE)
               && (MarkerAt(x) is not { } word || distance < Distance(editor.Times[word]!.Value));

        int Distance(long ms) => Math.Abs(_view.MsToX(ms, ClientSize.Width) - x);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Middle)
        {
            // As the wheel, a pan leaves the focus where it is.
            if (_pressX is not null || !_view.IsZoomed(DurationMs)) return;
            _panMs = _view.XToMs(e.X, ClientSize.Width);
            Cursor = Cursors.SizeWE;
            return;
        }
        if (_panMs is not null) return;
        // The edit box loses the focus, so that keys such as Space run their action and do not type.
        Focus();
        if (Editor is null) return;
        if (e.Y < ChannelHeight)
        {
            if (e.Button == MouseButtons.Left) DeselectRequested?.Invoke();
            return;
        }
        if (e.Button == MouseButtons.Right) SeekRequested?.Invoke(_view.XToMs(e.X, ClientSize.Width));
        if (e.Button != MouseButtons.Left) return;
        _pressX = e.X;
        _moved = false;
        var shift = ModifierKeys.HasFlag(Keys.Shift);
        if (shift && IsEndAt(e.X))
        {
            _dragsEnd = true;
            _dragOffset = _view.MsToX(Editor.EndMs!.Value, ClientSize.Width) - e.X;
            TimeDrag = new object();
            return;
        }
        var marker = MarkerAt(e.X);
        if (shift && (marker is not null || _selection is not null))
        {
            _dragOffset = 0;
            TimeDrag = new object();
            if (marker is { } word)
            {
                _dragOffset = _view.MsToX(Editor.Times[word]!.Value, ClientSize.Width) - e.X;
                WordPressed?.Invoke(word);
            }
            else
            {
                TimeRequested?.Invoke(_view.XToMs(e.X, ClientSize.Width));
            }
            return;
        }
        // With a word or a marker, the press can still become a drag of the playhead, so the click acts at the release.
        if (marker is null && _selection is null) SeekRequested?.Invoke(_view.XToMs(e.X, ClientSize.Width));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_panMs is { } panMs)
        {
            _view = _view.PanTo(panMs, e.X, ClientSize.Width, DurationMs);
            Invalidate();
            return;
        }
        if (_pressX is not { } pressX)
        {
            Cursor = e.Y < ChannelHeight ? Cursors.Default
                : ModifierKeys.HasFlag(Keys.Shift) && (MarkerAt(e.X) is not null || IsEndAt(e.X)) ? Cursors.SizeWE
                : Cursors.Hand;
            return;
        }
        if (_dragOffset is { } offset)
        {
            // A press on a marker does not move it before the pointer moves.
            if (!_moved && e.X == pressX) return;
            _moved = true;
            (_dragsEnd ? EndRequested : TimeRequested)?.Invoke(_view.XToMs(e.X + offset, ClientSize.Width));
            return;
        }
        // A small move of the pointer during a click is not a drag.
        if (!_moved && Math.Abs(e.X - pressX) < SystemInformation.DragSize.Width) return;
        _moved = true;
        Jog(e.X);
        _edgePan.Track(e.X, ClientSize.Width);
    }

    /// <summary>
    /// The pointer can leave the waveform. The playhead stays at the edge of the view, so that the view does not page.
    /// </summary>
    private void Jog(int x)
    {
        var ms = _view.XToMs(Math.Clamp(x, 0, Math.Max(0, ClientSize.Width - 1)), ClientSize.Width);
        JogRequested?.Invoke(ms);
        PositionMs = ms;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _edgePan.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Middle) EndDrag();
        if (e.Button != MouseButtons.Left) return;
        var click = _dragOffset is null && !_moved ? _pressX : null;
        EndDrag();
        if (click is not { } x) return;
        if (MarkerAt(x) is { } word) WordPressed?.Invoke(word);
        else if (_selection is not null) TimeRequested?.Invoke(_view.XToMs(x, ClientSize.Width));
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) EndDrag();
    }

    private void EndDrag()
    {
        _edgePan.Stop();
        var jogged = _pressX is not null && _dragOffset is null && _moved;
        if (_panMs is not null) Cursor = Cursors.Hand;
        _panMs = null;
        _pressX = null;
        _dragOffset = null;
        _dragsEnd = false;
        TimeDrag = null;
        _moved = false;
        if (jogged) JogEnded?.Invoke();
    }

    /// <summary>Zooms around a pixel column, or scrolls. One notch is 120. The window sends the wheel here.</summary>
    public void Wheel(int delta, int x, bool scroll)
    {
        var notches = delta / 120.0;
        _view = scroll
            ? _view.ScrollBy((long)(-notches * SCROLL_PER_NOTCH * _view.SpanMs), DurationMs)
            : _view.ZoomAt(Math.Pow(ZOOM_PER_NOTCH, notches), x, ClientSize.Width, DurationMs, MIN_SPAN_MS);
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Wheel(e.Delta, e.X, ModifierKeys.HasFlag(Keys.Shift));
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSE_H_WHEEL)
        {
            // A positive value is a move to the right.
            Wheel(-(short)((long)m.WParam >> 16), 0, true);
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BACKGROUND);
        if (Editor is not { } editor) return;
        var top = ChannelHeight;
        WaveformTicks.Draw(g, Grid, Division, _view, DurationMs, ClientSize.Width, top, ClientSize.Height,
            AdaptiveGrid.FINE_SPACING_PX);
        DrawWaveform(g, top);
        DrawWords(g, editor, top);
        var headX = _view.MsToX(_positionMs, ClientSize.Width);
        using var headPen = new Pen(PLAYHEAD);
        g.DrawLine(headPen, headX, top, headX, ClientSize.Height);
    }

    private void DrawWaveform(Graphics g, int top)
    {
        if (_peaks is null || _peaks.Max.Length == 0) return;
        var w = ClientSize.Width;
        var half = (ClientSize.Height - top) / 2f;
        var mid = top + half;
        var duration = Math.Max(1, DurationMs);
        using var pen = new Pen(WAVE);
        for (var x = 0; x < w; x++)
        {
            var from = (int)(_view.XToMs(x, w) * _peaks.Max.Length / duration);
            var to = (int)(_view.XToMs(x + 1, w) * _peaks.Max.Length / duration);
            var (min, max) = _peaks.Range(from, to);
            g.DrawLine(pen, x, mid - max * half, x, Math.Max(mid - min * half, mid - max * half + 1));
        }
    }

    /// <summary>
    /// Draws a bracket below each phrase and the line from it to its time. A phrase with a time outside the view gets
    /// only the bracket. The end of the line has a short mark behind the last word and a dashed line.
    /// </summary>
    private void DrawWords(Graphics g, WordTimingEditor editor, int channel)
    {
        var bracketTop = Scaled(BRACKET_TOP);
        var bracketBottom = bracketTop + Scaled(BRACKET_HEIGHT);
        var lines = new List<(int From, int To)>();
        var pens = new List<Pen>();
        using var pen = new Pen(CONNECTOR, Scaled(1));
        using var end = new Pen(CONNECTOR, Scaled(1));
        end.DashStyle = DashStyle.Dash;
        using var selected = new Pen(HighlightColors.Played(AppColors.Highlight), Scaled(2));
        for (var i = 0; i < editor.Times.Count; i++)
        {
            if (editor.Times[i] is not { } ms || WordColumns?.Invoke(i, editor.PhraseEnd(i)) is not { } columns)
                continue;
            var p = IsSelected(i) ? selected : pen;
            g.DrawLines(p, [new Point(columns.Left, bracketTop), new Point(columns.Left, bracketBottom),
                new Point(columns.Right, bracketBottom), new Point(columns.Right, bracketTop)]);
            var x = _view.MsToX(ms, ClientSize.Width);
            if (x < 0 || x > ClientSize.Width) continue;
            lines.Add(((columns.Left + columns.Right) / 2, x));
            pens.Add(p);
        }
        if (editor.Words.Count > 0 && editor.EndMs is { } endMs
            && WordColumns?.Invoke(0, editor.Words.Count - 1) is { } all)
        {
            var from = all.Right + Scaled(END_MARK_DISTANCE);
            g.DrawLine(pen, from, bracketTop, from, bracketBottom);
            var x = _view.MsToX(endMs, ClientSize.Width);
            if (x >= 0 && x <= ClientSize.Width)
            {
                lines.Add((from, x));
                pens.Add(end);
            }
        }
        if (lines.Count == 0) return;

        var lanes = ConnectorRouter.Lanes(lines, Scaled(LANE_GAP));
        var step = (channel - bracketBottom) / (double)(lanes.Max() + 2);
        for (var i = 0; i < lines.Count; i++)
        {
            var (from, to) = lines[i];
            var y = bracketBottom + (int)Math.Round((lanes[i] + 1) * step);
            g.DrawLines(pens[i], [new Point(from, bracketBottom), new Point(from, y),
                new Point(to, y), new Point(to, ClientSize.Height)]);
        }
    }

    private bool IsSelected(int word) => _selection is { } range && range.First <= word && word <= range.Last;
}
