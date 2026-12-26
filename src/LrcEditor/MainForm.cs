// Main window: File menu, edit row (add, delete, quantize, unsynced lyrics, beat grid controls), lyric table, waveform
// pane, transport row, alignment status bar.
using System.Globalization;
using System.Text;
using LrcEditor.Core;

namespace LrcEditor;

public sealed class MainForm : Form
{
    private const string APP_NAME = "LRC Editor";
    private const string SONG_FILTER = "Audio files|*.mp3;*.flac;*.m4a;*.ogg;*.wav|All files|*.*";
    private const string PROJECT_FILTER = "Lyric project|*.lyricproj";
    private const string LRC_FILTER = "LRC lyrics|*.lrc";
    private const double SIXTEENTH_BEATS = 0.25;
    private const double QUARTER_NOTE_BEATS = 1;
    private const double BAR_BEATS = 4;
    private const long PEAKS_PER_SECOND = 200;
    private const int DEFAULT_DIVISION_INDEX = 1;

    private readonly LyricDocument _document = new();
    private readonly PlaybackController _playback = new();
    private readonly LyricGrid _grid = new();
    private readonly WaveformControl _waveform = new();
    private readonly Button _playButton = new();
    private readonly Label _timeLabel = new();
    private readonly Button _quantizeButton = new();
    private readonly Button _lyricsButton = new();
    private readonly AlignStatusBar _status = new();
    private readonly CheckBox _snapCheck = new();
    private readonly ComboBox _divisionCombo = new();
    private readonly StrictNumericUpDown _bpmInput = new();
    private readonly Button _beatHereButton = new();
    private readonly Button _stepBackButton = new();
    private readonly Button _stepForwardButton = new();
    private readonly Button _beatBackButton = new();
    private readonly Button _beatForwardButton = new();
    private readonly Button _barBackButton = new();
    private readonly Button _barForwardButton = new();
    private readonly ContextMenuStrip _rowMenu = new();
    private readonly ToolStripMenuItem _snapMenuItem = new("Snap to grid");
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 30 };

    private string? _songPath;
    private string? _projectPath;
    private bool _dirty;
    private bool _rebuildQueued;
    private bool _rebuilding;
    private int _pendingSelect = -1;
    private bool _pendingEdit;
    private int _highlighted = -1;
    private CancellationTokenSource? _peakCts;
    private BeatGrid? _beatGrid;
    private bool _projectGridLoaded;
    private bool _updatingGridControls;
    private CancellationTokenSource? _beatCts;
    private readonly GridStepper _stepper = new();
    private CancellationTokenSource? _alignCts;

    // One client for the model download, as HttpClient is meant to be reused.
    private static readonly HttpClient Http = new();

    public MainForm(string? startupSong = null)
    {
        Text = APP_NAME;
        Width = 980;
        Height = 650;
        MinimumSize = new Size(600, 400);
        KeyPreview = true;

        BuildLayout();

        _document.Changed += OnDocumentChanged;
        _playback.PlaybackEnded += UpdatePlayButton;
        _waveform.SeekRequested += ms => _playback.Seek(ms);
        _tick.Tick += (_, _) => OnTick();
        _tick.Start();

        if (startupSong is not null) Shown += (_, _) => OpenSongFromUser(startupSong);
        UpdateTitle();
    }

    // ---- Layout ----

    private void BuildLayout()
    {
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(new ToolStripMenuItem("Open &Song...", null, (_, _) => OpenSongDialog(),
            Keys.Control | Keys.O));
        file.DropDownItems.Add(new ToolStripMenuItem("Open &Project...", null, (_, _) => OpenProjectDialog(),
            Keys.Control | Keys.Shift | Keys.O));
        file.DropDownItems.Add(new ToolStripMenuItem("&Save", null, (_, _) => Save(false), Keys.Control | Keys.S));
        file.DropDownItems.Add(new ToolStripMenuItem("Save &As...", null, (_, _) => Save(true),
            Keys.Control | Keys.Shift | Keys.S));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Import .lrc...", null, (_, _) => ImportLrc()));
        file.DropDownItems.Add(new ToolStripMenuItem("&Export .lrc...", null, (_, _) => ExportLrc(),
            Keys.Control | Keys.E));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (_, _) => Close()));
        menu.Items.Add(file);
        MainMenuStrip = menu;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(6) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var editRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        editRow.Controls.Add(MakeButton("Add line at playhead", AddLine));
        editRow.Controls.Add(MakeButton("Delete line", DeleteLines));
        _quantizeButton.Text = "Quantize";
        _quantizeButton.AutoSize = true;
        _quantizeButton.Click += (_, _) => Quantize();
        editRow.Controls.Add(_quantizeButton);
        _lyricsButton.Text = "Unsynced Lyrics...";
        _lyricsButton.AutoSize = true;
        _lyricsButton.Enabled = false;
        _lyricsButton.Click += (_, _) => ShowLyricsDialog();
        editRow.Controls.Add(_lyricsButton);
        _snapCheck.Text = "Snap";
        _snapCheck.AutoSize = true;
        _snapCheck.Margin = new Padding(12, 7, 3, 0);
        _snapCheck.CheckedChanged += (_, _) => GridSettingChanged();
        editRow.Controls.Add(_snapCheck);
        editRow.Controls.Add(new Label { Text = "Grid", AutoSize = true, Margin = new Padding(8, 8, 0, 0) });
        _divisionCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _divisionCombo.Width = 80;
        _divisionCombo.Items.AddRange("1 beat", "1/2 beat", "1/4 beat");
        _divisionCombo.SelectedIndex = DEFAULT_DIVISION_INDEX;
        _divisionCombo.SelectedIndexChanged += (_, _) => GridSettingChanged();
        editRow.Controls.Add(_divisionCombo);
        editRow.Controls.Add(new Label { Text = "BPM", AutoSize = true, Margin = new Padding(8, 8, 0, 0) });
        _bpmInput.Minimum = (decimal)GridSettings.MIN_BPM;
        _bpmInput.Maximum = (decimal)GridSettings.MAX_BPM;
        _bpmInput.DecimalPlaces = 1;
        _bpmInput.Increment = 0.1m;
        _bpmInput.Value = 120;
        _bpmInput.Width = 65;
        _bpmInput.ValueChanged += (_, _) => OnBpmChanged();
        editRow.Controls.Add(_bpmInput);
        _beatHereButton.Text = "Beat 1 here";
        _beatHereButton.AutoSize = true;
        _beatHereButton.Click += (_, _) => SetBeatOneHere();
        editRow.Controls.Add(_beatHereButton);
        layout.Controls.Add(editRow, 0, 0);

        ConfigureGrid();
        layout.Controls.Add(_grid, 0, 1);

        _waveform.Dock = DockStyle.Fill;
        _waveform.Margin = new Padding(3, 6, 3, 6);
        layout.Controls.Add(_waveform, 0, 2);

        var transport = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        transport.Controls.Add(MakeButton("|<", () => _playback.Seek(0), 40));
        _barBackButton.Text = "< Bar";
        _barBackButton.Width = 50;
        _barBackButton.Click += (_, _) => StepGrid(false, BAR_BEATS);
        transport.Controls.Add(_barBackButton);
        _stepBackButton.Text = "< 1/16";
        _stepBackButton.Width = 50;
        _stepBackButton.Click += (_, _) => StepGrid(false, SIXTEENTH_BEATS);
        transport.Controls.Add(_stepBackButton);
        _beatBackButton.Text = "< 1/4";
        _beatBackButton.Width = 50;
        _beatBackButton.Click += (_, _) => StepGrid(false, QUARTER_NOTE_BEATS);
        transport.Controls.Add(_beatBackButton);
        _playButton.Text = "Play";
        _playButton.Width = 70;
        _playButton.Click += (_, _) => TogglePlay();
        transport.Controls.Add(_playButton);
        transport.Controls.Add(MakeButton("Stop", () => { _playback.Stop(); UpdatePlayButton(); }, 60));
        _beatForwardButton.Text = "1/4 >";
        _beatForwardButton.Width = 50;
        _beatForwardButton.Click += (_, _) => StepGrid(true, QUARTER_NOTE_BEATS);
        transport.Controls.Add(_beatForwardButton);
        _stepForwardButton.Text = "1/16 >";
        _stepForwardButton.Width = 50;
        _stepForwardButton.Click += (_, _) => StepGrid(true, SIXTEENTH_BEATS);
        transport.Controls.Add(_stepForwardButton);
        _barForwardButton.Text = "Bar >";
        _barForwardButton.Width = 50;
        _barForwardButton.Click += (_, _) => StepGrid(true, BAR_BEATS);
        transport.Controls.Add(_barForwardButton);
        transport.Controls.Add(MakeButton(">|", () => _playback.Seek(_playback.DurationMs), 40));
        _timeLabel.AutoSize = true;
        _timeLabel.Margin = new Padding(16, 8, 16, 0);
        _timeLabel.Font = new Font(FontFamily.GenericMonospace, 10f);
        transport.Controls.Add(_timeLabel);
        transport.Controls.Add(new Label { Text = "Vol", AutoSize = true, Margin = new Padding(8, 8, 0, 0) });
        var volume = new TrackBar { Minimum = 0, Maximum = 100, Value = 100, TickStyle = TickStyle.None, Width = 120 };
        volume.ValueChanged += (_, _) => _playback.Volume = volume.Value / 100f;
        transport.Controls.Add(volume);
        layout.Controls.Add(transport, 0, 3);

        Controls.Add(layout);
        Controls.Add(menu);
        Controls.Add(_status);
        UpdateGridControls();
    }

    private static Button MakeButton(string text, Action onClick, int width = 0)
    {
        var b = new Button { Text = text, AutoSize = width == 0 };
        if (width > 0) b.Width = width;
        b.Click += (_, _) => onClick();
        return b;
    }

    private void ConfigureGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersWidth = 24;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Time", HeaderText = "Time", Width = 100,
            SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Text", HeaderText = "Lyric text",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable });
        _grid.CellEndEdit += OnCellEndEdit;
        // Double-click a cell to edit it with its current text kept. F2 does the same.
        // Double-click the row header to seek playback to that line.
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.IsCurrentCellInEditMode) return;
            _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
            _grid.BeginEdit(false);
        };
        // A right-click on a row that is not selected makes it the only selected row, then the menu opens.
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right || e.RowIndex < 0 || e.RowIndex >= _document.Lines.Count) return;
            if (_grid.IsCurrentCellInEditMode)
            {
                // The commit can move lines, and the table rebuild is queued. The clicked line is found again by
                // reference and becomes the row that the rebuild selects. If the clicked line is the edited line,
                // its record is replaced and the commit already selects it.
                var clicked = _document.Lines[e.RowIndex];
                _grid.EndEdit();
                var moved = IndexOfLine(clicked);
                if (moved >= 0 && _rebuildQueued) _pendingSelect = moved;
                if (_rebuildQueued) return;
            }
            if (SelectedRows().Contains(e.RowIndex)) return;
            _grid.ClearSelection();
            _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[Math.Max(0, e.ColumnIndex)];
        };
        _snapMenuItem.Click += (_, _) =>
        {
            CommitEdit();
            SnapRows(SelectedRows());
        };
        _rowMenu.Items.Add(_snapMenuItem);
        _rowMenu.Opening += (_, e) =>
        {
            _snapMenuItem.Enabled = _beatGrid is not null && SelectedRows().Count > 0;
            if (_document.Lines.Count == 0) e.Cancel = true;
        };
        _grid.ContextMenuStrip = _rowMenu;
        _grid.RowHeaderMouseDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.RowIndex < _document.Lines.Count) _playback.Seek(_document.Lines[e.RowIndex].TimeMs);
        };
    }

    // ---- Table ----

    private void OnDocumentChanged()
    {
        SetDirty();
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        BeginInvoke(() => { if (_rebuildQueued) RebuildGrid(); });
    }

    private void RebuildGrid()
    {
        _rebuildQueued = false;
        var keepRow = _pendingSelect >= 0 ? _pendingSelect : _grid.CurrentCell?.RowIndex ?? -1;
        var keepCol = _pendingEdit ? 1 : _grid.CurrentCell?.ColumnIndex ?? 1;
        _rebuilding = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var line in _document.Lines) _grid.Rows.Add(TimeFormat.Format(line.TimeMs), line.Text);
            _highlighted = -1;
            if (_document.Lines.Count > 0 && keepRow >= 0)
            {
                keepRow = Math.Min(keepRow, _document.Lines.Count - 1);
                _grid.CurrentCell = _grid.Rows[keepRow].Cells[keepCol];
            }
        }
        finally
        {
            _rebuilding = false;
        }
        if (_pendingEdit && _grid.CurrentCell is not null)
        {
            _grid.Focus();
            _grid.BeginEdit(true);
        }
        _pendingSelect = -1;
        _pendingEdit = false;
    }

    private void OnCellEndEdit(object? sender, DataGridViewCellEventArgs e)
    {
        if (_rebuilding || e.RowIndex < 0 || e.RowIndex >= _document.Lines.Count) return;
        var cell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
        var value = cell.Value?.ToString() ?? "";
        var line = _document.Lines[e.RowIndex];
        if (e.ColumnIndex == 0)
        {
            if (!TimeFormat.TryParse(value, out var ms))
            {
                cell.Value = TimeFormat.Format(line.TimeMs);
                return;
            }
            if (ms == line.TimeMs)
            {
                cell.Value = TimeFormat.Format(ms);
                return;
            }
            _pendingSelect = _document.SetTime(e.RowIndex, ms);
        }
        else if (value != line.Text)
        {
            _pendingSelect = e.RowIndex;
            _document.SetText(e.RowIndex, value);
        }
    }

    private void AddLine()
    {
        if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        var position = _playback.PositionMs;
        if (_snapCheck.Checked && _beatGrid is not null)
            position = Quantizer.Snap(position, _beatGrid, Division, _playback.DurationMs);
        _pendingSelect = _document.Add(position);
        _pendingEdit = true;
    }

    private void DeleteLines()
    {
        if (_grid.IsCurrentCellInEditMode) _grid.CancelEdit();
        var rows = SelectedRows().OrderDescending().ToList();
        if (rows.Count == 0) return;
        _pendingSelect = rows[^1];
        foreach (var r in rows) _document.RemoveAt(r);
    }

    /// <summary>Rows of the selected cells plus the current cell row, ascending.</summary>
    private List<int> SelectedRows() =>
        [.. _grid.SelectedCells.Cast<DataGridViewCell>().Select(c => c.RowIndex)
            .Append(_grid.CurrentCell?.RowIndex ?? -1)
            .Where(r => r >= 0 && r < _document.Lines.Count)
            .Distinct().Order()];

    // ---- Beat grid ----

    private double Division => GridSettings.DIVISIONS[Math.Max(0, _divisionCombo.SelectedIndex)];

    /// <summary>
    /// Two or more selected rows snap at once. With one row or none, a dialog offers the selected line or all lines.
    /// </summary>
    private void Quantize()
    {
        if (_beatGrid is null || _document.Lines.Count == 0) return;
        CommitEdit();
        var rows = SelectedRows();
        if (rows.Count < 2)
        {
            var selected = new TaskDialogButton("Selected line");
            var all = new TaskDialogButton("All lines");
            var page = new TaskDialogPage
            {
                Caption = APP_NAME,
                Heading = "Snap lines to the grid",
                Text = "Snap the selected line or all lines? Select several rows to snap only those rows.",
            };
            if (rows.Count == 1) page.Buttons.Add(selected);
            page.Buttons.Add(all);
            page.Buttons.Add(TaskDialogButton.Cancel);
            var choice = TaskDialog.ShowDialog(this, page);
            if (choice == TaskDialogButton.Cancel) return;
            if (choice == all) rows = [.. Enumerable.Range(0, _document.Lines.Count)];
        }
        SnapRows(rows);
    }

    private void SnapRows(IReadOnlyCollection<int> rows)
    {
        if (_beatGrid is null || rows.Count == 0) return;
        var moved = Quantizer.Apply(_document, rows, _beatGrid, Division, _playback.DurationMs);
        if (moved.Count > 0) _pendingSelect = moved[0];
    }

    /// <summary>
    /// Ends a cell edit and rebuilds the table at once, so that table rows match document indices again.
    /// </summary>
    private void CommitEdit()
    {
        if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        if (_rebuildQueued) RebuildGrid();
    }

    private int IndexOfLine(LyricLine line)
    {
        for (var i = 0; i < _document.Lines.Count; i++)
            if (ReferenceEquals(_document.Lines[i], line)) return i;
        return -1;
    }

    private void StepGrid(bool forward, double division)
    {
        if (_beatGrid is null || !_playback.IsLoaded) return;
        if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        var target = _stepper.Step(_playback.PositionMs, _beatGrid, division, forward, _playback.DurationMs);
        if (target is { } ms) _playback.Seek(ms);
    }

    private void OnBpmChanged()
    {
        if (_updatingGridControls || _beatGrid is null) return;
        SetBeatGrid(new BeatGrid((double)_bpmInput.Value, _beatGrid.OffsetMs));
        GridSettingChanged();
    }

    private void SetBeatOneHere()
    {
        if (_beatGrid is null) return;
        SetBeatGrid(new BeatGrid(_beatGrid.Bpm, _playback.PositionMs));
        GridSettingChanged();
    }

    private void GridSettingChanged()
    {
        if (_updatingGridControls || _songPath is null) return;
        SetDirty();
    }

    /// <summary>Applies a grid to the waveform and the controls. A BPM outside the field range is clamped.</summary>
    private void SetBeatGrid(BeatGrid? grid)
    {
        if (grid is not null)
        {
            var bpm = Math.Clamp(Math.Round(grid.Bpm, 1), (double)_bpmInput.Minimum, (double)_bpmInput.Maximum);
            grid = new BeatGrid(bpm, grid.OffsetMs);
        }
        _beatGrid = grid;
        _waveform.Grid = grid;
        UpdateGridControls();
    }

    private void UpdateGridControls()
    {
        _updatingGridControls = true;
        try
        {
            if (_beatGrid is not null) _bpmInput.Value = (decimal)_beatGrid.Bpm;
            var hasGrid = _beatGrid is not null;
            _bpmInput.Enabled = hasGrid;
            _beatHereButton.Enabled = hasGrid;
            _quantizeButton.Enabled = hasGrid;
            _stepBackButton.Enabled = hasGrid;
            _stepForwardButton.Enabled = hasGrid;
            _beatBackButton.Enabled = hasGrid;
            _beatForwardButton.Enabled = hasGrid;
            _barBackButton.Enabled = hasGrid;
            _barForwardButton.Enabled = hasGrid;
        }
        finally
        {
            _updatingGridControls = false;
        }
    }

    /// <summary>A new song starts with the default grid size and Snap off.</summary>
    private void ResetGridSettings()
    {
        _updatingGridControls = true;
        try
        {
            _divisionCombo.SelectedIndex = DEFAULT_DIVISION_INDEX;
            _snapCheck.Checked = false;
        }
        finally
        {
            _updatingGridControls = false;
        }
    }

    private void ApplyGridSettings(GridSettings settings)
    {
        _updatingGridControls = true;
        try
        {
            _divisionCombo.SelectedIndex = Array.IndexOf(GridSettings.DIVISIONS, settings.Division);
            _snapCheck.Checked = settings.Snap;
        }
        finally
        {
            _updatingGridControls = false;
        }
        SetBeatGrid(new BeatGrid(settings.Bpm, settings.OffsetMs));
    }

    private void StartBeatDetection()
    {
        _beatCts?.Cancel();
        if (_songPath is null) return;
        var cts = new CancellationTokenSource();
        _beatCts = cts;
        var path = _songPath;
        Task.Run(() =>
        {
            using var reader = AudioReader.Open(path);
            return BeatDetector.Detect(reader.Samples, reader.TotalFrames, cts.Token);
        }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || IsDisposed || _projectGridLoaded) return;
            if (t is { IsCompletedSuccessfully: true, Result: { } grid }) SetBeatGrid(grid);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ---- Playback ----

    private void TogglePlay()
    {
        if (!_playback.IsLoaded) return;
        if (_playback.IsPlaying) _playback.Pause();
        else _playback.Play();
        UpdatePlayButton();
    }

    private void UpdatePlayButton() => _playButton.Text = _playback.IsPlaying ? "Pause" : "Play";

    private void OnTick()
    {
        var pos = _playback.PositionMs;
        _waveform.PositionMs = pos;
        var text = $"{FormatMs(pos)} / {FormatMs(_playback.DurationMs)}";
        if (_timeLabel.Text != text) _timeLabel.Text = text;
        UpdatePlayButton();

        if (_rebuildQueued) return;
        var current = _document.CurrentIndex(pos);
        if (current == _highlighted || current >= _grid.Rows.Count) return;
        if (_highlighted >= 0 && _highlighted < _grid.Rows.Count)
        {
            _grid.Rows[_highlighted].DefaultCellStyle.BackColor = Color.Empty;
            _grid.Rows[_highlighted].HeaderCell.Value = null;
        }
        if (current >= 0)
        {
            _grid.Rows[current].DefaultCellStyle.BackColor = Color.FromArgb(255, 236, 196);
            _grid.Rows[current].HeaderCell.Value = ">";
        }
        _highlighted = current;
    }

    private static string FormatMs(long ms) =>
        string.Create(CultureInfo.InvariantCulture, $"{ms / 60000:00}:{ms / 1000 % 60:00}.{ms % 1000:000}");

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e is { KeyCode: Keys.Space, Modifiers: Keys.None } && !_grid.IsCurrentCellInEditMode &&
            ActiveControl is not TextBoxBase)
        {
            TogglePlay();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }
        base.OnKeyDown(e);
    }

    // ---- Waveform peaks ----

    /// <summary>
    /// Decodes the song once into fixed-resolution peaks. The waveform pane resamples them for any width and zoom.
    /// </summary>
    private void StartPeaks()
    {
        _peakCts?.Cancel();
        if (_songPath is null) return;
        var cts = new CancellationTokenSource();
        _peakCts = cts;
        var path = _songPath;
        _waveform.Peaks = null;
        _waveform.Progress = 0;
        var progress = new Progress<double>(p => { if (!cts.IsCancellationRequested) _waveform.Progress = p; });
        Task.Run(() =>
        {
            using var reader = AudioReader.Open(path);
            var rate = reader.Samples.WaveFormat.SampleRate;
            var buckets = (int)Math.Clamp(reader.TotalFrames * PEAKS_PER_SECOND / rate + 1, 1, int.MaxValue);
            return PeakCalculator.Compute(reader.Samples, reader.TotalFrames, buckets, progress, cts.Token);
        }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || IsDisposed) return;
            _waveform.Progress = null;
            if (t.IsCompletedSuccessfully) _waveform.Peaks = t.Result;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ---- File menu ----

    private void OpenSongDialog()
    {
        using var dlg = new OpenFileDialog();
        dlg.Filter = SONG_FILTER;
        dlg.Title = "Open song";
        if (dlg.ShowDialog(this) == DialogResult.OK) OpenSongFromUser(dlg.FileName);
    }

    /// <summary>
    /// Opens a song chosen by the user (not through a project). An empty table is filled from the song's unsynced
    /// lyrics tag, and the line times are guessed.
    /// </summary>
    private void OpenSongFromUser(string path)
    {
        if (!OpenSong(path) || _document.Lines.Count > 0) return;
        var lyrics = SongTags.ReadLyrics(path);
        if (lyrics is null) return;
        if (LyricText.HasTimestamps(lyrics))
        {
            ApplyImported(LrcFormat.Parse(lyrics));
            return;
        }
        var lines = LyricText.Lines(lyrics);
        if (lines.Count > 0) FillAndAlign(lines);
    }

    private bool OpenSong(string path)
    {
        try
        {
            _playback.Open(path);
        }
        catch (AudioOpenException ex)
        {
            ShowError(ex.Message);
            return false;
        }
        _alignCts?.Cancel();
        _alignCts = null;
        _status.Clear();
        _songPath = path;
        _lyricsButton.Enabled = true;
        _waveform.DurationMs = _playback.DurationMs;
        UpdatePlayButton();
        StartPeaks();
        _projectGridLoaded = false;
        ResetGridSettings();
        SetBeatGrid(null);
        StartBeatDetection();
        if (_projectPath is not null) SetDirty();
        UpdateTitle();
        return true;
    }

    private void OpenProjectDialog()
    {
        if (!ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog();
        dlg.Filter = PROJECT_FILTER;
        dlg.Title = "Open project";
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        LoadedProject loaded;
        try
        {
            loaded = ProjectFile.Load(dlg.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or System.Text.Json.JsonException)
        {
            ShowError($"Cannot open project: {ex.Message}");
            return;
        }

        var songPath = loaded.SongPath;
        var relocated = false;
        if (songPath is null)
        {
            MessageBox.Show(this, $"The song for this project was not found:\n{loaded.StoredSongPath}\n\nLocate the song file.",
                APP_NAME, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            using var locate = new OpenFileDialog();
            locate.Filter = SONG_FILTER;
            locate.Title = "Locate song";
            locate.FileName = Path.GetFileName(loaded.StoredSongPath);
            if (locate.ShowDialog(this) != DialogResult.OK) return;
            songPath = locate.FileName;
            relocated = true;
        }

        var previousProject = _projectPath;
        _projectPath = null;
        if (!OpenSong(songPath))
        {
            _projectPath = previousProject;
            return;
        }
        ReplaceDocument(loaded.Document);
        if (loaded.Grid is not null)
        {
            _projectGridLoaded = true;
            ApplyGridSettings(loaded.Grid);
        }
        _projectPath = dlg.FileName;
        _dirty = relocated;
        UpdateTitle();
    }

    private bool Save(bool saveAs)
    {
        if (_songPath is null)
        {
            ShowError("Open a song before you save a project.");
            return false;
        }
        if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        var path = _projectPath;
        if (saveAs || path is null)
        {
            using var dlg = new SaveFileDialog();
            dlg.Filter = PROJECT_FILTER;
            dlg.Title = "Save project";
            dlg.InitialDirectory = Path.GetDirectoryName(_projectPath ?? _songPath);
            dlg.FileName = Path.GetFileNameWithoutExtension(_projectPath ?? _songPath) + ".lyricproj";
            if (dlg.ShowDialog(this) != DialogResult.OK) return false;
            path = dlg.FileName;
        }
        try
        {
            var grid = _beatGrid is null ? null
                : new GridSettings(_beatGrid.Bpm, _beatGrid.OffsetMs, Division, _snapCheck.Checked);
            ProjectFile.Save(path, _songPath, _document, grid);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"Cannot save project: {ex.Message}");
            return false;
        }
        _projectPath = path;
        _dirty = false;
        UpdateTitle();
        return true;
    }

    private void ExportLrc()
    {
        if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        using var dlg = new SaveFileDialog();
        dlg.Filter = LRC_FILTER;
        dlg.Title = "Export .lrc";
        if (_songPath is not null)
        {
            dlg.InitialDirectory = Path.GetDirectoryName(_songPath);
            dlg.FileName = Path.GetFileNameWithoutExtension(_songPath) + ".lrc";
        }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var songTags = _songPath is null ? null : SongTags.Read(_songPath);
            LrcFormat.WriteFile(dlg.FileName, _document, songTags);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"Cannot export: {ex.Message}");
        }
    }

    private void ImportLrc()
    {
        if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        if (!_playback.IsLoaded)
        {
            ShowError("Open a song before you import lyrics. Import checks times against the song length.");
            return;
        }
        using var dlg = new OpenFileDialog();
        dlg.Filter = LRC_FILTER;
        dlg.Title = "Import .lrc";
        if (_songPath is not null) dlg.InitialDirectory = Path.GetDirectoryName(_songPath);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        LyricDocument incoming;
        try
        {
            incoming = LrcFormat.ReadFile(dlg.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"Cannot read file: {ex.Message}");
            return;
        }
        ApplyImported(incoming);
    }

    /// <summary>
    /// Adds LRC lines to the table. Asks to replace or append when the table has lines, and asks to keep or drop
    /// lines that start after the song ends.
    /// </summary>
    private void ApplyImported(LyricDocument incoming)
    {
        var append = false;
        if (_document.Lines.Count > 0)
        {
            var replace = new TaskDialogButton("Replace");
            var appendButton = new TaskDialogButton("Append");
            var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
            {
                Caption = APP_NAME,
                Heading = "The table already has lines.",
                Text = "Replace the current lines, or append the imported lines?",
                Buttons = { replace, appendButton, TaskDialogButton.Cancel },
            });
            if (choice == TaskDialogButton.Cancel) return;
            append = choice == appendButton;
        }

        var outside = incoming.IndicesAfter(_playback.DurationMs);
        var drop = false;
        if (outside.Count > 0)
        {
            var list = new StringBuilder();
            foreach (var i in outside.Take(15))
                list.Append(TimeFormat.Format(incoming.Lines[i].TimeMs)).Append("  ").AppendLine(incoming.Lines[i].Text);
            if (outside.Count > 15) list.AppendLine($"... and {outside.Count - 15} more");
            var keep = new TaskDialogButton("Keep");
            var dropButton = new TaskDialogButton("Drop");
            var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
            {
                Caption = APP_NAME,
                Icon = TaskDialogIcon.Warning,
                Heading = $"{outside.Count} line(s) start after the song ends ({TimeFormat.Format(_playback.DurationMs)}).",
                Text = list.ToString(),
                Buttons = { keep, dropButton, TaskDialogButton.Cancel },
            });
            if (choice == TaskDialogButton.Cancel) return;
            drop = choice == dropButton;
        }

        var lines = incoming.Lines.Where((_, i) => !drop || !outside.Contains(i)).ToList();
        if (!append)
        {
            _document.Clear();
        }
        foreach (var (k, v) in incoming.Tags) _document.Tags[k] = v;
        foreach (var l in lines) _document.Add(l.TimeMs, l.Text);
        SetDirty();
    }

    private void ReplaceDocument(LyricDocument source)
    {
        _document.Clear();
        foreach (var (k, v) in source.Tags) _document.Tags[k] = v;
        foreach (var l in source.Lines) _document.Add(l.TimeMs, l.Text);
    }

    // ---- Unsynced lyrics ----

    private void ShowLyricsDialog()
    {
        if (!_playback.IsLoaded || _songPath is null) return;
        CommitEdit();
        var initial = _document.Lines.Count > 0
            ? LyricText.ToText(_document.Lines.Select(l => l.Text))
            : SongTags.ReadLyrics(_songPath) ?? "";
        using var dlg = new UnsyncedLyricsDialog(initial, _document.Lines.Count);
        var result = dlg.ShowDialog(this);
        var text = dlg.LyricsText;
        if (result == DialogResult.Yes)
        {
            if (LyricText.HasTimestamps(text))
            {
                ApplyImported(LrcFormat.Parse(text));
                return;
            }
            if (_document.Lines.Count > 0 && !ConfirmReplaceLines()) return;
            FillAndAlign(LyricText.Lines(text));
        }
        else if (result == DialogResult.No)
        {
            // One row per table line, blank and label rows included.
            var lines = LyricText.Rows(text);
            if (lines.Count != _document.Lines.Count) return;
            for (var i = 0; i < lines.Count; i++)
                if (_document.Lines[i].Text != lines[i]) _document.SetText(i, lines[i]);
        }
    }

    private bool ConfirmReplaceLines()
    {
        var replace = new TaskDialogButton("Replace");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "Replace all lines?",
            Text = "The current lines and their times are replaced by the new text.",
            Buttons = { replace, TaskDialogButton.Cancel },
        });
        return choice == replace;
    }

    /// <summary>Replaces the lines with the given texts at 0:00.00 and starts the time guess. Tags are kept.</summary>
    private void FillAndAlign(IReadOnlyList<string> lines)
    {
        _alignCts?.Cancel();
        _alignCts = null;
        var tags = _document.Tags.ToList();
        _document.Clear();
        foreach (var (k, v) in tags) _document.Tags[k] = v;
        foreach (var line in lines) _document.Add(0, line);
        _pendingSelect = 0;
        StartAlign();
    }

    /// <summary>
    /// Guesses line times in the background. Asks before the model download. The times apply only if the lines did
    /// not change while the guess ran.
    /// </summary>
    private async void StartAlign()
    {
        _alignCts?.Cancel();
        _alignCts = null;
        if (_songPath is null || _document.Lines.Count == 0) return;
        if (_document.Lines.Any(l => l.TimeMs != 0) && !ConfirmReplaceTimes()) return;
        var cts = new CancellationTokenSource();
        _alignCts = cts;
        var snapshot = _document.Lines.ToArray();
        var song = _songPath;
        var store = new ModelStore(ModelStore.DefaultDirectory, Http);
        try
        {
            if (!store.Exists)
            {
                if (!AskModelDownload())
                {
                    _alignCts = null;
                    _status.ShowMessage("Alignment needs the speech model.", "Download", StartAlign);
                    return;
                }
                _status.ShowProgress("Downloading speech model", 0, cts.Cancel);
                await store.DownloadAsync(new Progress<double>(p =>
                {
                    if (_alignCts == cts) _status.ShowProgress("Downloading speech model", p, cts.Cancel);
                }), cts.Token);
            }

            _status.ShowProgress(LyricAligner.ExtractStage, 0, cts.Cancel);
            var progress = new Progress<(string Stage, double Fraction)>(p =>
            {
                if (_alignCts == cts) _status.ShowProgress(p.Stage, p.Fraction, cts.Cancel);
            });
            var timings = await LyricAligner.AlignAsync(song, [.. snapshot.Select(l => l.Text)],
                new WhisperRecognizer(store.ModelPath), progress, cts.Token);
            // Whisper can finish normally after a cancel request; a cancel still wins.
            cts.Token.ThrowIfCancellationRequested();
            if (_alignCts != cts || IsDisposed) return;
            _alignCts = null;
            ApplyTimings(snapshot, timings);
        }
        catch (OperationCanceledException)
        {
            if (_alignCts != cts || IsDisposed) return;
            _alignCts = null;
            _status.ShowMessage("Alignment canceled.", "Align again", StartAlign);
        }
        catch (Exception ex)
        {
            if (_alignCts != cts || IsDisposed) return;
            _alignCts = null;
            _status.ShowMessage($"Alignment failed: {ex.Message}", "Align again", StartAlign);
        }
    }

    private bool ConfirmReplaceTimes()
    {
        var replace = new TaskDialogButton("Replace times");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "Replace the current times?",
            Text = "Some lines already have times. The guess replaces the time of every line.",
            Buttons = { replace, TaskDialogButton.Cancel },
        });
        return choice == replace;
    }

    private bool AskModelDownload()
    {
        var download = new TaskDialogButton("Download");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "Download the speech model?",
            Text = $"Lyric alignment needs the Whisper speech model ({ModelStore.ApproxBytes / 1_000_000} MB) from "
                   + "Hugging Face. It is stored on this computer and downloaded only once.",
            Buttons = { download, TaskDialogButton.Cancel },
        });
        return choice == download;
    }

    private void ApplyTimings(LyricLine[] snapshot, IReadOnlyList<LineTiming> timings)
    {
        if (_grid.IsCurrentCellInEditMode)
        {
            // Applying now would close the cell that the user types in. The user applies the times when ready.
            _status.ShowMessage("Guessed times are ready.", "Apply times", () => ApplyTimings(snapshot, timings));
            return;
        }
        CommitEdit();
        // Compare by reference: an edit replaces the line record, even when the text is changed back.
        var unchanged = _document.Lines.Count == snapshot.Length
                        && _document.Lines.Select((l, i) => ReferenceEquals(l, snapshot[i])).All(same => same);
        if (!unchanged || timings.Count != snapshot.Length)
        {
            _status.ShowMessage("Lyrics changed while aligning. Times not applied.", "Align again", StartAlign);
            return;
        }
        _document.ApplyTimes(snapshot, [.. timings.Select(t => t.TimeMs)]);
        _pendingSelect = 0;
        var matched = timings.Count(t => t.Matched);
        _status.ShowMessage($"Times guessed for {matched} of {timings.Count} lines. Check each line.");
    }

    // ---- Dirty state ----

    private void SetDirty()
    {
        if (_dirty) return;
        _dirty = true;
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        var name = _projectPath is not null ? Path.GetFileName(_projectPath)
            : _songPath is not null ? Path.GetFileName(_songPath) : "Untitled";
        Text = $"{name}{(_dirty ? " *" : "")} - {APP_NAME}";
    }

    /// <summary>Returns true if the caller may discard the current state.</summary>
    private bool ConfirmDiscard()
    {
        if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        if (!_dirty) return true;
        var save = new TaskDialogButton("Save");
        var discard = new TaskDialogButton("Don't save");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "Save changes to the project?",
            Buttons = { save, discard, TaskDialogButton.Cancel },
        });
        if (choice == save) return Save(false);
        return choice == discard;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!ConfirmDiscard()) e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _peakCts?.Cancel();
            _beatCts?.Cancel();
            _alignCts?.Cancel();
            _rowMenu.Dispose();
            _tick.Dispose();
            _playback.Dispose();
        }
        base.Dispose(disposing);
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, APP_NAME, MessageBoxButtons.OK, MessageBoxIcon.Error);
}
