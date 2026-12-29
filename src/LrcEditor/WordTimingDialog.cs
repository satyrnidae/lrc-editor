// Set word timings: an edit box with one line, and a zoomed waveform at the place of the line. The words that are
// selected in the edit box form one phrase, and the user sets the start of that phrase. The line can also
// have an end time. The window has its own toolbar and transport, and its keys act only on this window.
using LrcEditor.Core;

namespace LrcEditor;

public sealed class WordTimingDialog : Form
{
    private const float MAX_FONT_SIZE = 16;
    private const float MIN_FONT_SIZE = 8;

    // The part of the song that the window shows at the start.
    private const long LEAD_MS = 300;
    private const long DEFAULT_LINE_MS = 5000;
    private const long MAX_LINE_MS = 12000;

    private const int MESSAGE_MS = 5000;

    // Text changes with shorter pauses form one undo step.
    private const int TYPING_PAUSE_MS = 2000;

    private const string HINT = "Select words in the text, then click or Shift+drag in the waveform to set their start. "
        + "A drag moves the playhead. The wheel zooms, Shift+wheel scrolls.";

    private readonly WordTimingHost _host;
    private readonly PlaybackController _playback;
    private readonly WordTransport _transport;
    private readonly WordToolbar _toolbar;
    private readonly Dictionary<string, Action> _commands;
    private readonly WordTimingEditor _editor;
    private readonly bool _wasPlaying;

    /// <summary>The start of the next line, or the end of the song.</summary>
    private readonly long _nextMs;
    private readonly HighlightTextBox _text = new()
    {
        Dock = DockStyle.Top, TextAlign = HorizontalAlignment.Center, HideSelection = false,
    };
    private readonly WordTimingView _view = new() { Dock = DockStyle.Fill };
    private readonly HighlightTextBox _time = new() { Width = 80 };
    private readonly HighlightTextBox _end = new() { Width = 80 };
    private readonly Label _phrase = new() { AutoSize = true, Margin = new Padding(6, 8, 3, 0), UseMnemonic = false };
    private readonly Label _hint = new()
    {
        Dock = DockStyle.Bottom, AutoSize = false, Height = 22, Padding = new Padding(6, 4, 0, 0), Text = HINT,
    };

    /// <summary>The time when the hint text comes back after a message.</summary>
    private long _messageEnd;

    private object _typing = new();
    private long _lastTyped;
    private readonly Button _set;
    private readonly Button _clear;
    private readonly Button _setEnd;
    private readonly Button _clearEnd;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 30 };

    /// <summary>
    /// nextLineMs is the start of the next line, or null for the last line.
    /// </summary>
    public WordTimingDialog(LyricLine line, long? nextLineMs, WordTimingHost host)
    {
        _host = host;
        var playback = _playback = host.Playback;
        _wasPlaying = playback.IsPlaying;
        _editor = new WordTimingEditor(line, playback.DurationMs);

        SuspendLayout();
        Text = "Set word timings";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        // The sizes are for 96 DPI, and the form scales them.
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1060, 488);
        MinimumSize = new Size(620, 408);

        _text.Text = line.Text;
        _text.TextChanged += (_, _) => OnTextEdited();
        _text.OwnUndo = (() => _editor.CanUndo, Undo);
        _text.ContextMenuStrip = MakeTextMenu();
        _view.Editor = _editor;
        _view.DurationMs = playback.DurationMs;
        _view.WordColumns = WordColumns;
        _view.TimeRequested += ms => SetTime(Snapped(ms), _view.TimeDrag);
        _view.EndRequested += ms => SetEnd(Snapped(ms), _view.TimeDrag);
        _view.WordPressed += word => SelectWords(word, _editor.PhraseEnd(word));
        _view.SeekRequested += ms => playback.Seek(Snapped(ms));
        _view.JogRequested += playback.Jog;
        _view.JogEnded += playback.EndJog;
        _view.DeselectRequested += Deselect;

        _nextMs = nextLineMs is { } start && start > line.TimeMs ? start : playback.DurationMs;
        _transport = new WordTransport(host, () => _editor.LineMs, _nextMs) { Dock = DockStyle.Bottom };
        _transport.Moved += _view.Reveal;
        _toolbar = new WordToolbar(host.Tools) { Dock = DockStyle.Top };
        _commands = new Dictionary<string, Action>(_transport.Commands.Concat(_toolbar.Commands))
        {
            ["words.playPause"] = _transport.TogglePlay,
        };
        var playPhrase = MakeButton("words.playSelection", "Play from selection", PlayFromSelection);
        _set = MakeButton("words.setAtPlayhead", "Set at playhead", SetAtPlayhead);
        _clear = MakeButton("words.clearTime", "Clear time", ClearSelected);
        _setEnd = MakeButton("words.setEndAtPlayhead", "Set end at playhead",
            () => SetEnd(Snapped(_playback.PositionMs), null));
        _clearEnd = MakeButton("words.clearEnd", "Clear end", () =>
        {
            _editor.ClearEnd();
            ShowSelection(true);
        });
        var clearAll = MakeButton("words.clearAll", "Clear all", () =>
        {
            _editor.ClearAll();
            ShowSelection(true);
        });
        _commands["edit.undo"] = Undo;
        _commands["edit.redo"] = Redo;
        // The key of "Snap to playhead" does the same for the selected words.
        _commands["lines.snapToPlayhead"] = SetAtPlayhead;
        _time.Leave += (_, _) => TakeTypedTime();
        _end.Leave += (_, _) => TakeTypedEnd();
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };

        var tools = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(4) };
        tools.Controls.AddRange([playPhrase, _set, _clear, _setEnd, _clearEnd, clearAll, FieldLabel("Start:"), _time,
            FieldLabel("End:"), _end, _phrase]);
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true,
            Padding = new Padding(4),
        };
        buttons.Controls.AddRange([cancel, ok]);
        Controls.AddRange([_view, _text, _toolbar, _transport, _hint, tools, buttons]);
        AcceptButton = ok;
        CancelButton = cancel;
        ResumeLayout(true);

        // A line without a time is at 0, so the playhead is the better place to start.
        var from = line.TimeMs == 0 && line.Words is null ? playback.PositionMs : line.TimeMs;
        var to = nextLineMs is { } next && next > from ? Math.Min(next, from + MAX_LINE_MS) : from + DEFAULT_LINE_MS;
        if (_editor.Times.LastOrDefault(t => t is not null) is { } last) to = Math.Max(to, last);
        if (_editor.EndMs is { } end) to = Math.Max(to, end);
        _view.Show(Math.Max(0, from - LEAD_MS), to + LEAD_MS);

        _tick.Tick += (_, _) => OnTick();
        _tick.Start();
        Shown += (_, _) =>
        {
            FitFont();
            // Keys such as Space then run their action at once and do not type.
            _view.Focus();
            Deselect();
            ShowSelection(true);
        };
        OnTick();

        static Label FieldLabel(string text) =>
            new() { Text = text, AutoSize = true, Margin = new Padding(12, 8, 0, 0) };
    }

    /// <summary>The line with the edits of the user.</summary>
    public LyricLine Result => _editor.ToLine();

    /// <summary>True while the BPM field of this window has the focus.</summary>
    public bool EditsTempo => _toolbar.EditsTempo;

    /// <summary>Shows a message in place of the hint for a short time. This window can cover the status line.</summary>
    public void ShowMessage(string text)
    {
        _hint.Text = text;
        _messageEnd = Environment.TickCount64 + MESSAGE_MS;
    }

    /// <summary>The words that the selection in the edit box touches.</summary>
    private (int First, int Last)? Selected => _editor.WordsAt(_text.SelectionStart, _text.SelectionLength);

    private bool TimeFieldFocused => _time.Focused || _end.Focused;

    private Button MakeButton(string id, string text, Action run)
    {
        _commands[id] = run;
        var button = new Button { Text = _host.Keys[id] is { } key ? $"{text} ({key})" : text, AutoSize = true };
        button.Click += (_, _) => run();
        return button;
    }

    /// <summary>The nearest grid point while "Toggle snapping" is on, at the grid size of this window.</summary>
    private long Snapped(long ms) =>
        _host.Tools.Snap.Checked && _host.Grid() is { } grid
            ? Quantizer.Snap(ms, grid, _view.EffectiveDivision, _playback.DurationMs)
            : ms;

    private void Deselect()
    {
        _text.Select(0, 0);
        ShowSelection(false);
    }

    private void OnTextEdited()
    {
        var now = Environment.TickCount64;
        if (now - _lastTyped > TYPING_PAUSE_MS) _typing = new object();
        _lastTyped = now;
        _editor.SetText(_text.Text, _text.SelectionStart + _text.SelectionLength, _typing);
        FitFont();
        ShowSelection(true);
    }

    /// <summary>The context menu of the edit box. The menu of Windows does not know the undo of this window.</summary>
    private ContextMenuStrip MakeTextMenu()
    {
        var undo = new ToolStripMenuItem("&Undo", null, (_, _) => Undo())
            { ShortcutKeyDisplayString = _host.Keys["edit.undo"]?.ToString() };
        var redo = new ToolStripMenuItem("&Redo", null, (_, _) => Redo())
            { ShortcutKeyDisplayString = _host.Keys["edit.redo"]?.ToString() };
        var cut = new ToolStripMenuItem("Cu&t", null, (_, _) => _text.Cut());
        var copy = new ToolStripMenuItem("&Copy", null, (_, _) => _text.Copy());
        var paste = new ToolStripMenuItem("&Paste", null, (_, _) => _text.Paste());
        var delete = new ToolStripMenuItem("&Delete", null, (_, _) => _text.SelectedText = "");
        var all = new ToolStripMenuItem("Select &all", null, (_, _) => _text.SelectAll());
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([undo, redo, new ToolStripSeparator(), cut, copy, paste, delete, new ToolStripSeparator(),
            all]);
        menu.Opening += (_, _) =>
        {
            undo.Enabled = _editor.CanUndo;
            redo.Enabled = _editor.CanRedo;
            cut.Enabled = copy.Enabled = delete.Enabled = _text.SelectionLength > 0;
            all.Enabled = _text.TextLength > 0;
        };
        return menu;
    }

    private void Undo() => ShowStep(_editor.Undo);

    private void Redo() => ShowStep(_editor.Redo);

    /// <summary>Runs an undo or redo, shows the text and the times after it, and selects the changed part.</summary>
    private void ShowStep(Func<(int Start, int Length)?> run)
    {
        var oldEnd = _editor.EndMs;
        if (run() is not var (start, length)) return;
        if (_text.Text != _editor.Text) _text.Text = _editor.Text;
        // The next text change starts its own step.
        _lastTyped = 0;
        _typing = new object();
        _text.Select(start, length);
        ShowSelection(true);
        if (Selected is var (first, _) && _editor.Times[first] is { } ms) _view.Reveal(ms);
        if (_editor.EndMs is { } end && end != oldEnd) _view.Reveal(end);
    }

    /// <summary>Uses the largest font that shows the whole line, so that each word has a visible place.</summary>
    private void FitFont()
    {
        var size = MAX_FONT_SIZE;
        for (; size > MIN_FONT_SIZE; size--)
        {
            using var font = new Font(Font.FontFamily, size);
            var width = TextRenderer.MeasureText(_text.Text, font, Size.Empty, TextFormatFlags.NoPrefix).Width;
            if (width < _text.ClientSize.Width) break;
        }
        if (Math.Abs(_text.Font.Size - size) < 0.1f) return;
        var old = _text.Font;
        _text.Font = new Font(Font.FontFamily, size);
        if (!ReferenceEquals(old, Font)) old.Dispose();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (IsHandleCreated) FitFont();
        _view.Invalidate();
    }

    private (int Left, int Right)? WordColumns(int first, int last)
    {
        var from = _editor.Words[first].Start;
        var to = _editor.Words[last].End - 1;
        if (to >= _text.TextLength) return null;
        var left = X(from);
        var right = X(to) + TextRenderer.MeasureText(_text.Text[to].ToString(), _text.Font, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        return left < 0 || right > _view.Width ? null : (left, right);

        int X(int index) =>
            _view.PointToClient(_text.PointToScreen(_text.GetPositionFromCharIndex(index))).X;
    }

    private void SelectWords(int first, int last)
    {
        var start = _editor.Words[first].Start;
        _text.Select(start, _editor.Words[last].End - start);
        ShowSelection(false);
    }

    private void SetTime(long ms, object? group)
    {
        if (Selected is not var (first, last)) return;
        _editor.SetTime(first, last, ms, group);
        ShowSelection(true);
    }

    private void SetEnd(long ms, object? group)
    {
        _editor.SetEnd(ms, group);
        ShowSelection(true);
    }

    /// <summary>Sets the selected words and selects the next word, so that the user can follow the song.</summary>
    private void SetAtPlayhead()
    {
        if (Selected is not var (first, last)) return;
        _editor.SetTime(first, last, Snapped(_playback.PositionMs));
        if (last + 1 < _editor.Words.Count) SelectWords(last + 1, last + 1);
        else Deselect();
        ShowSelection(true);
    }

    private void ClearSelected()
    {
        if (Selected is not var (first, last)) return;
        _editor.ClearTimes(first, last);
        ShowSelection(true);
    }

    /// <summary>Plays from the selected words. Words without a time play from the timed word before them.</summary>
    private void PlayFromSelection()
    {
        var word = Selected?.First ?? 0;
        while (word > 0 && _editor.Times[word] is null) word--;
        var ms = _editor.Words.Count > 0 ? _editor.Times[word] ?? _editor.LineMs : _editor.LineMs;
        _playback.Seek(ms);
        _view.Reveal(ms);
        _playback.Play();
    }

    private void TakeTypedTime()
    {
        if (_time.Modified && Selected is var (first, last) && TimeFormat.TryParse(_time.Text, out var ms))
        {
            _editor.SetTime(first, last, ms);
            _view.Reveal(_editor.Times[first] ?? ms);
        }
        ShowSelection(true);
    }

    /// <summary>Takes the typed end time. An empty field removes the end time.</summary>
    private void TakeTypedEnd()
    {
        if (_end.Modified && string.IsNullOrWhiteSpace(_end.Text))
        {
            _editor.ClearEnd();
        }
        else if (_end.Modified && TimeFormat.TryParse(_end.Text, out var ms))
        {
            _editor.SetEnd(ms);
            _view.Reveal(_editor.EndMs ?? ms);
        }
        ShowSelection(true);
    }

    /// <summary>
    /// Shows the selected words in the waveform and in the time field, and the end time in its field. The edit box
    /// has no event for a new selection, so the timer calls this too. changed is true after a change of the times or
    /// the text.
    /// </summary>
    private void ShowSelection(bool changed)
    {
        var selected = Selected;
        if (!changed && selected == _view.Selection) return;
        _view.Selection = selected;
        _view.Invalidate();
        var time = selected is var (first, _) ? _editor.Times[first] : null;
        _time.Text = time is { } ms ? TimeFormat.FormatExact(ms) : "";
        _time.Modified = false;
        _end.Text = _editor.EndMs is { } end ? TimeFormat.FormatExact(end) : "";
        _end.Modified = false;
        _end.Enabled = _setEnd.Enabled = _editor.Words.Count > 0;
        _clearEnd.Enabled = _editor.EndMs is not null;
        _time.Enabled = _set.Enabled = selected is not null;
        _clear.Enabled = selected is var (a, b)
                         && Enumerable.Range(a, b - a + 1).Any(i => i > 0 && _editor.Times[i] is not null);
        _phrase.Text = selected is null ? "No word selected"
            : selected is (0, _) ? "Also the start of the line"
            : time is null ? "No time yet" : "";
    }

    private void OnTick()
    {
        _view.Peaks = _host.Peaks();
        var position = _playback.PositionMs;
        _view.PositionMs = position;
        _text.Played = _playback.IsPlaying && position < _nextMs ? _editor.PhraseAt(position) : null;
        _transport.ShowState();
        _toolbar.ShowState();
        ShowGrid();
        if (_hint.Text != HINT && Environment.TickCount64 > _messageEnd) _hint.Text = HINT;
        // A typed time belongs to the words that were selected before.
        if (!TimeFieldFocused) ShowSelection(false);
    }

    /// <summary>The toolbar changes the beat grid of the song while the window is open.</summary>
    private void ShowGrid()
    {
        var grid = _host.Grid();
        var division = _host.Division();
        if (ReferenceEquals(_view.Grid, grid) && _view.Division.Equals(division)) return;
        _view.Grid = grid;
        _view.Division = division;
        _view.Invalidate();
    }

    /// <summary>The release of Alt does not move the keys to the menu.</summary>
    protected override void WndProc(ref Message m)
    {
        if (!AltKeyRelease.IsMenuRequest(m)) base.WndProc(ref m);
    }

    /// <summary>
    /// Runs the action whose key is pressed, only for the actions of this window. The transport actions have the keys
    /// of the main window. While a field has the focus, a key that types or edits text stays with the field. The number
    /// fields and the grid list have no use for Space.
    /// </summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter && TimeFieldFocused)
        {
            // The field takes the typed time when it loses the focus.
            _text.Focus();
            return true;
        }
        // Enter applies a typed number. It must not press OK.
        if (keyData == Keys.Enter && _toolbar.FieldFocused && !_toolbar.ListOpen)
        {
            _text.Focus();
            return true;
        }
        var match = _host.Keys.Match(KeyInput.Modifiers(keyData), (int)(keyData & Keys.KeyCode), KeyInput.IsDown, true,
            _commands.ContainsKey);
        if (match is not var (chord, actions) || (chord.IsTextInput && TakesText(keyData, actions[0].Id)))
            return base.ProcessCmdKey(ref msg, keyData);
        if (KeyInput.IsRepeat(msg) && !actions[0].Repeats) return true;
        TakeTypedBefore(actions[0].Id);
        _commands[actions[0].Id]();
        return true;
    }

    /// <summary>
    /// A command that changes the words also shows their times again. A typed time in a field must count before that.
    /// The transport and the toolbar do not change the words, so the user can go on typing.
    /// </summary>
    private void TakeTypedBefore(string id)
    {
        if (_transport.Commands.ContainsKey(id) || _toolbar.Commands.ContainsKey(id)) return;
        if (_time.Modified) TakeTypedTime();
        if (_end.Modified) TakeTypedEnd();
    }

    /// <summary>
    /// True if the key belongs to the field with the focus. Undo and redo belong to the words, except in a field with a
    /// typed value.
    /// </summary>
    private bool TakesText(Keys keyData, string id) => id is "edit.undo" or "edit.redo"
        ? _toolbar.FieldFocused || (_time.Focused && _time.Modified) || (_end.Focused && _end.Modified)
        : _text.Focused || TimeFieldFocused || (_toolbar.FieldFocused && keyData != Keys.Space);

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _tick.Stop();
        _playback.EndJog();
        if (!_wasPlaying) _playback.Pause();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _text.ContextMenuStrip?.Dispose();
        }
        base.Dispose(disposing);
    }
}
