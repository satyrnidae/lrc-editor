// Main window: File, Edit and Tools menus (Edit > Whisper, Tools > Whisper), edit toolbar (add, delete, beat grid
// controls), lyric table, waveform pane, transport toolbar, alignment status bar.
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using LrcEditor.Core;

namespace LrcEditor;

public sealed class MainForm : Form
{
    private const string APP_NAME = "LRC Editor";
    private const string SONG_FILTER = "Audio files|*.mp3;*.flac;*.m4a;*.ogg;*.wav|All files|*.*";
    private const string PROJECT_FILTER = "Lyric project|*.lyricproj";
    private const string LRC_FILTER = "LRC lyrics|*.lrc";
    private const double SIXTY_FOURTH_BEATS = 0.0625;
    private const double THIRTY_SECOND_BEATS = 0.125;
    private const double SIXTEENTH_BEATS = 0.25;
    private const double EIGHTH_BEATS = 0.5;
    private const double QUARTER_NOTE_BEATS = 1;
    private const long PEAKS_PER_SECOND = 200;
    private const int UNDO_STEPS = 200;

    // The waveform row starts at its smallest height. The grip above it adds height, and the table keeps at least
    // MIN_TABLE_HEIGHT.
    private const int MIN_WAVEFORM_ROW_HEIGHT = 84;
    private const int GRIP_HEIGHT = 8;
    private const int MIN_TABLE_HEIGHT = 80;
    // Auto, the first entry of the Grid list.
    private const int DEFAULT_DIVISION_INDEX = 0;

    private readonly LyricDocument _document = new();

    // Undo steps of the lines and tags. All document changes of one UI message become one step.
    private readonly UndoHistory<DocumentSnapshot> _history;
    private bool _undoQueued;
    private readonly PlaybackController _playback = new();
    private readonly LyricGrid _grid = new();
    private readonly WaveformControl _waveform = new();
    private readonly ToolStripButton _playButton = new();
    private readonly ToolStripLabel _timeLabel = new();
    private readonly ToolStripMenuItem _quantizeMenuItem = new("&Quantize");
    private readonly ToolStripMenuItem _lyricsMenuItem = new("Unsynced l&yrics...");
    private readonly ToolStripMenuItem _closeSongMenuItem = new("&Close song");

    // File > Open recent: recent projects, a separator, then recent songs. The lists live in recent.json.
    private readonly ToolStripMenuItem _recentMenuItem = new("Open &recent");
    private readonly RecentFiles _recent = RecentFiles.Load(RecentFiles.DefaultPath);

    // Save writes a version 2 project with the song file or the extracted vocals in it while these are checked.
    private readonly ToolStripMenuItem _embedSongMenuItem = new("Embed so&ng") { CheckOnClick = true };
    private readonly ToolStripMenuItem _embedVocalsMenuItem = new("Embed &vocals") { CheckOnClick = true };
    private readonly AlignStatusBar _status = new();
    private readonly ToolStripButton _snapCheck = new();

    // Enabled only while a line is selected. The table selection events keep it current.
    private readonly ToolStripButton _deleteLineButton = new("Delete line") { Enabled = false };

    // App-level choices kept between runs in preferences.json. Toggle snapping lives here, not in a project.
    private readonly AppPreferences _preferences = AppPreferences.Load(AppPreferences.DefaultPath);
    private readonly ToolStripComboBox _divisionCombo = new();
    private readonly StrictNumericUpDown _bpmInput = new();
    private readonly ToolStripButton _beatHereButton = new();
    private readonly ToolStripButton _tapButton = new();
    private readonly ToolStripButton _detectButton = new();
    // The time signature: beats per bar over the note value.
    private readonly StrictNumericUpDown _beatsInput = new();
    private readonly StrictNumericUpDown _unitInput = new();
    private readonly ToolStripButton _metronomeCheck = new();
    private readonly ToolStripButton _vocalsCheck = new();

    // The extracted vocals of the open song, kept so that the Vocals toggle extracts only once per song.
    private float[]? _vocalSamples;
    private PeakData? _vocalPeaks;

    // The waveform of the song. While the vocals play, the waveform pane shows _vocalPeaks in its place.
    private PeakData? _songPeaks;
    private CancellationTokenSource? _vocalsCts;
    private double _vocalsProgress;
    private string? _vocalsError;
    private ProgressSplash? _vocalsSplash;
    private readonly TapTempo _tapTempo = new();
    private readonly Stopwatch _tapClock = Stopwatch.StartNew();
    private TimeSignature _signature = TimeSignature.DEFAULT;
    private readonly ToolStripButton _stepBackButton = new();
    private readonly ToolStripButton _stepForwardButton = new();
    private readonly ToolStripButton _eighthBackButton = new();
    private readonly ToolStripButton _eighthForwardButton = new();
    private readonly ToolStripButton _beatBackButton = new();
    private readonly ToolStripButton _beatForwardButton = new();
    private readonly ToolStripButton _barBackButton = new();
    private readonly ToolStripButton _barForwardButton = new();
    private readonly ContextMenuStrip _rowMenu = new();
    private readonly ToolStripMenuItem _snapMenuItem = new("Snap to grid");
    private readonly ToolStripMenuItem _playheadMenuItem = new("Snap to playhead");
    private readonly ToolStripMenuItem _duplicateMenuItem = new("Duplicate to playhead")
    {
        ShortcutKeyDisplayString = "Ctrl+D",
    };
    private readonly ToolStripMenuItem _clearTimingMenuItem = new("Clear timing");

    // The time offsets of a group of lines from its first line, through the system clipboard.
    private readonly ToolStripMenuItem _copyOffsetsMenuItem = new("Copy offsets");
    private readonly ToolStripMenuItem _pasteOffsetsMenuItem = new("Paste offsets");
    private readonly ToolStripMenuItem _deleteMenuItem = new("Delete") { ShortcutKeyDisplayString = "Del" };
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 30 };

    private string? _songPath;

    // The song path that a save records, if it differs from _songPath. A song that plays from the copy in a project
    // keeps the path of the original file here.
    private string? _storedSongPath;

    // True after the warning that a line goes into a project with no song. Close song clears it.
    private bool _noSongWarned;
    private string? _projectPath;
    private bool _dirty;

    // Set by the "do not warn again" box of the playback warning. It lasts until the app closes.
    private bool _skipStopWarning;
    private bool _rebuildQueued;
    private bool _rebuilding;
    private int _pendingSelect = -1;

    /// <summary>Rows that the next table rebuild selects, after it sets the current row.</summary>
    private List<int>? _pendingSelection;
    private bool _pendingEdit;
    private int _highlighted = -1;
    private CancellationTokenSource? _peakCts;
    private BeatGrid? _beatGrid;
    private bool _projectGridLoaded;
    private bool _updatingGridControls;
    private CancellationTokenSource? _beatCts;
    private readonly GridStepper _stepper = new();
    private CancellationTokenSource? _alignCts;

    // A Tools > Whisper download has its own token, so that line edits and a new song, which stop a time guess, do
    // not stop the download.
    private CancellationTokenSource? _downloadCts;

    // One client for the model download, as HttpClient is meant to be reused.
    private static readonly HttpClient HTTP = new();

    public MainForm(string? startupSong = null)
    {
        Text = APP_NAME;
        Width = 1100;
        Height = 650;
        MinimumSize = new Size(600, 400);
        KeyPreview = true;
        _history = new UndoHistory<DocumentSnapshot>(_document.Snapshot(), UNDO_STEPS, (a, b) => a.SameAs(b));

        BuildLayout();

        _document.Changed += OnDocumentChanged;
        _playback.PlaybackEnded += UpdatePlayButton;
        _waveform.SeekRequested += ms => _playback.Seek(SnapIfOn(ms));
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
        file.DropDownItems.Add(new ToolStripMenuItem("Open &song...", null, (_, _) => OpenSongDialog(),
            Keys.Control | Keys.O));
        file.DropDownItems.Add(new ToolStripMenuItem("Open &project...", null, (_, _) => OpenProjectDialog(),
            Keys.Control | Keys.Shift | Keys.O));
        _recentMenuItem.DropDown.ShowItemToolTips = true;
        file.DropDownItems.Add(_recentMenuItem);
        file.DropDownOpening += (_, _) => BuildRecentMenu();
        BuildRecentMenu();
        _closeSongMenuItem.ShortcutKeys = Keys.Control | Keys.W;
        _closeSongMenuItem.Enabled = false;
        _closeSongMenuItem.Click += (_, _) => CloseSong();
        file.DropDownItems.Add(_closeSongMenuItem);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Save", null, (_, _) => Save(false), Keys.Control | Keys.S));
        file.DropDownItems.Add(new ToolStripMenuItem("Save &as...", null, (_, _) => Save(true),
            Keys.Control | Keys.Shift | Keys.S));
        _embedSongMenuItem.Enabled = false;
        _embedSongMenuItem.Click += (_, _) => SetDirty();
        _embedVocalsMenuItem.Enabled = false;
        _embedVocalsMenuItem.Click += (_, _) => SetDirty();
        file.DropDownItems.Add(_embedSongMenuItem);
        file.DropDownItems.Add(_embedVocalsMenuItem);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Import .lrc...", null, (_, _) => ImportLrc()));
        file.DropDownItems.Add(new ToolStripMenuItem("&Export .lrc...", null, (_, _) => ExportLrc(),
            Keys.Control | Keys.E));
        var exportUnsynced = new ToolStripMenuItem("Export as &unsynced lyrics...", null,
            (_, _) => ExportUnsyncedLyrics(), Keys.Control | Keys.Shift | Keys.E);
        file.DropDownItems.Add(exportUnsynced);
        file.DropDownOpening += (_, _) => exportUnsynced.Enabled = _document.Lines.Count > 0;
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (_, _) => Close()));
        menu.Items.Add(file);
        var edit = new ToolStripMenuItem("&Edit");
        var undo = new ToolStripMenuItem("&Undo", null, (_, _) => Undo()) { ShortcutKeyDisplayString = "Ctrl+Z" };
        var redo = new ToolStripMenuItem("&Redo", null, (_, _) => Redo()) { ShortcutKeyDisplayString = "Ctrl+Y" };
        edit.DropDownItems.Add(undo);
        edit.DropDownItems.Add(redo);
        edit.DropDownItems.Add(new ToolStripSeparator());
        // The selection items. Their keys are handled in ProcessCmdKey, so that a text field keeps its own keys.
        var addLine = new ToolStripMenuItem("Add line at play&head", null, (_, _) => AddLine())
        {
            ShortcutKeyDisplayString = "Enter",
        };
        var deleteLine = new ToolStripMenuItem("Delete li&ne", null, (_, _) => DeleteLines())
        {
            ShortcutKeyDisplayString = "Del",
        };
        var selectAll = new ToolStripMenuItem("Select &all", null, (_, _) => SelectAllLines())
        {
            ShortcutKeyDisplayString = "Ctrl+A",
        };
        var deselect = new ToolStripMenuItem("&Deselect", null, (_, _) => ClearGridSelection())
        {
            ShortcutKeyDisplayString = "Esc",
        };
        var duplicateSelection = new ToolStripMenuItem("Duplicate s&election", null, (_, _) => DuplicateToPlayhead())
        {
            ShortcutKeyDisplayString = "Ctrl+D",
        };
        var copySelection = new ToolStripMenuItem("C&opy selection", null, (_, _) => CopyLines())
        {
            ShortcutKeyDisplayString = "Ctrl+C",
        };
        var pasteAtPlayhead = new ToolStripMenuItem("&Paste at playhead", null, (_, _) => PasteLinesAtPlayhead())
        {
            ShortcutKeyDisplayString = "Ctrl+V",
        };
        edit.DropDownItems.Add(addLine);
        edit.DropDownItems.Add(deleteLine);
        edit.DropDownItems.Add(selectAll);
        edit.DropDownItems.Add(deselect);
        edit.DropDownItems.Add(duplicateSelection);
        edit.DropDownItems.Add(copySelection);
        edit.DropDownItems.Add(pasteAtPlayhead);
        edit.DropDownItems.Add(new ToolStripSeparator());
        _quantizeMenuItem.Click += (_, _) => Quantize();
        _quantizeMenuItem.Enabled = false;
        _lyricsMenuItem.Click += (_, _) => ShowLyricsDialog();
        _lyricsMenuItem.Enabled = false;
        var resetLyrics = new ToolStripMenuItem("Reset &lyrics from file", null, (_, _) => ResetLyricsFromFile());
        var clearLyrics = new ToolStripMenuItem("&Clear lyrics", null, (_, _) => ClearLyrics());
        var whisperEdit = new ToolStripMenuItem("&Whisper");
        var generateLyrics = new ToolStripMenuItem("Generate &lyrics", null, (_, _) => StartGenerateLyrics());
        var generateTimings = new ToolStripMenuItem("Generate &timings", null, (_, _) => StartAlign());
        whisperEdit.DropDownItems.Add(generateLyrics);
        whisperEdit.DropDownItems.Add(generateTimings);
        var resetTiming = new ToolStripMenuItem("Reset line &timing", null, (_, _) => ResetAllTimes());
        edit.DropDownOpening += (_, _) =>
        {
            RecordUndoNow();
            undo.Enabled = _history.CanUndo;
            redo.Enabled = _history.CanRedo;
            var selected = SelectedRows().Count;
            deleteLine.Enabled = selected > 0;
            selectAll.Enabled = _document.Lines.Count > 0;
            deselect.Enabled = HasGridSelection();
            duplicateSelection.Enabled = selected > 0 && _playback.IsLoaded;
            copySelection.Enabled = selected > 0;
            pasteAtPlayhead.Enabled = _playback.IsLoaded && LineClipboard.Parse(ClipboardText()) is not null;
            resetLyrics.Enabled = _songPath is not null;
            clearLyrics.Enabled = _document.Lines.Count > 0;
            generateLyrics.Enabled = _songPath is not null;
            generateTimings.Enabled = _songPath is not null && _document.Lines.Count > 0;
            resetTiming.Enabled = _document.Lines.Any(l => l.TimeMs != 0);
        };
        edit.DropDownItems.Add(_quantizeMenuItem);
        edit.DropDownItems.Add(_lyricsMenuItem);
        edit.DropDownItems.Add(new ToolStripSeparator());
        edit.DropDownItems.Add(resetLyrics);
        edit.DropDownItems.Add(clearLyrics);
        edit.DropDownItems.Add(whisperEdit);
        edit.DropDownItems.Add(resetTiming);
        menu.Items.Add(edit);
        menu.Items.Add(BuildPlaybackMenu());
        var tools = new ToolStripMenuItem("&Tools");
        var whisper = new ToolStripMenuItem("&Whisper");
        whisper.DropDownItems.Add(new ToolStripMenuItem("&Download model", null, (_, _) => DownloadModel()));
        whisper.DropDownItems.Add(new ToolStripMenuItem("Check for &updates", null, (_, _) => CheckModelUpdate()));
        tools.DropDownItems.Add(whisper);
        menu.Items.Add(tools);
        MainMenuStrip = menu;

        // Rows: the table, the grip, the waveform, the transport. Dragging the grip up makes the waveform taller.
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(6) };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, GRIP_HEIGHT));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, MIN_WAVEFORM_ROW_HEIGHT));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Line, grid, tempo and metronome commands. Items that do not fit the window width go to the overflow menu.
        var toolbar = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4, 2, 4, 2), ShowItemToolTips = false,
        };
        toolbar.Items.Add(MakeToolButton("Add line at playhead", AddLine));
        _deleteLineButton.Click += (_, _) => DeleteLines();
        toolbar.Items.Add(_deleteLineButton);
        toolbar.Items.Add(new ToolStripSeparator());
        _snapCheck.Text = "Toggle snapping";
        _snapCheck.CheckOnClick = true;
        _snapCheck.Checked = _preferences.Snap;
        _snapCheck.CheckedChanged += (_, _) => SaveSnapPreference();
        toolbar.Items.Add(_snapCheck);
        toolbar.Items.Add(new ToolStripLabel("Grid"));
        _divisionCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _divisionCombo.AutoSize = false;
        _divisionCombo.Width = 80;
        // Auto, then note values for a quarter-note beat in the order of GridSettings.DIVISIONS. The waveform draws
        // lines at the chosen value, and Snap uses it. Auto follows the waveform zoom.
        _divisionCombo.Items.AddRange("Auto", "1/4", "1/8", "1/16", "1/32", "1/64");
        _divisionCombo.SelectedIndex = DEFAULT_DIVISION_INDEX;
        _divisionCombo.SelectedIndexChanged += (_, _) =>
        {
            // A project load also changes the list, so the waveform follows the list and not only the user.
            _waveform.Division = Division;
            GridSettingChanged();
        };
        toolbar.Items.Add(_divisionCombo);
        // The first selection happens before the handler exists, so the waveform takes the default here.
        _waveform.Division = Division;
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(new ToolStripLabel("BPM"));
        _bpmInput.Minimum = (decimal)GridSettings.MIN_BPM;
        _bpmInput.Maximum = (decimal)GridSettings.MAX_BPM;
        _bpmInput.DecimalPlaces = 1;
        _bpmInput.Increment = 0.1m;
        _bpmInput.Value = 120;
        _bpmInput.Width = 65;
        _bpmInput.ValueChanged += (_, _) => OnBpmChanged();
        toolbar.Items.Add(new ToolStripControlHost(_bpmInput) { AutoSize = false, Width = 65 });
        _tapButton.Text = "Tap";
        _tapButton.Enabled = false;
        _tapButton.Click += (_, _) => TapBpm();
        toolbar.Items.Add(_tapButton);
        _detectButton.Text = "Detect";
        _detectButton.Enabled = false;
        _detectButton.Click += (_, _) => StartBeatDetection(true);
        toolbar.Items.Add(_detectButton);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(new ToolStripLabel("Time"));
        AddSignatureInput(toolbar, _beatsInput, TimeSignature.DEFAULT.Beats);
        toolbar.Items.Add(new ToolStripLabel("/") { Margin = Padding.Empty });
        AddSignatureInput(toolbar, _unitInput, TimeSignature.DEFAULT.Unit);
        _beatHereButton.Text = "Beat 1 here";
        _beatHereButton.Click += (_, _) => SetBeatOneHere();
        toolbar.Items.Add(_beatHereButton);
        toolbar.Items.Add(new ToolStripSeparator());
        _metronomeCheck.Text = "Metronome";
        _metronomeCheck.CheckOnClick = true;
        _metronomeCheck.CheckedChanged += (_, _) => _playback.MetronomeOn = _metronomeCheck.Checked;
        toolbar.Items.Add(_metronomeCheck);

        ConfigureGrid();
        layout.Controls.Add(_grid, 0, 0);

        var grip = new RowGrip(layout, 2) { MinRowHeight = MIN_WAVEFORM_ROW_HEIGHT, MinAboveHeight = MIN_TABLE_HEIGHT };
        layout.Controls.Add(grip, 0, 1);

        _waveform.Dock = DockStyle.Fill;
        _waveform.Margin = new Padding(3, 0, 3, 6);
        layout.Controls.Add(_waveform, 0, 2);

        // Seek, play and volume controls under the waveform. Items that do not fit go to the overflow menu.
        // AllowClickThrough: the first click on the transport runs, also while another window is active.
        var transport = new ToolStrip
        {
            AllowClickThrough = true,
            Dock = DockStyle.Fill, GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4, 2, 4, 2),
            ShowItemToolTips = false,
        };
        transport.Items.Add(MakeToolButton("|<", GoToStart));
        AddStepButton(transport, _barBackButton, "< Bar", () => StepGrid(false, _signature.Beats));
        AddStepButton(transport, _stepBackButton, "< 1/16", () => StepGrid(false, SIXTEENTH_BEATS));
        AddStepButton(transport, _eighthBackButton, "< 1/8", () => StepGrid(false, EIGHTH_BEATS));
        AddStepButton(transport, _beatBackButton, "< 1/4", () => StepGrid(false, QUARTER_NOTE_BEATS));
        transport.Items.Add(new ToolStripSeparator());
        // A fixed width, so that the Play/Pause text change does not move the items after it.
        _playButton.Text = "Play";
        _playButton.AutoSize = false;
        _playButton.Width = 50;
        _playButton.Click += (_, _) => TogglePlay();
        transport.Items.Add(_playButton);
        transport.Items.Add(MakeToolButton("Stop", StopPlayback));
        transport.Items.Add(new ToolStripSeparator());
        AddStepButton(transport, _beatForwardButton, "1/4 >", () => StepGrid(true, QUARTER_NOTE_BEATS));
        AddStepButton(transport, _eighthForwardButton, "1/8 >", () => StepGrid(true, EIGHTH_BEATS));
        AddStepButton(transport, _stepForwardButton, "1/16 >", () => StepGrid(true, SIXTEENTH_BEATS));
        AddStepButton(transport, _barForwardButton, "Bar >", () => StepGrid(true, _signature.Beats));
        transport.Items.Add(MakeToolButton(">|", GoToEnd));
        var rightSpacer = MakeSpacer();
        transport.Items.Add(rightSpacer);
        transport.Items.Add(new ToolStripSeparator());
        _timeLabel.Margin = new Padding(8, 1, 8, 2);
        _timeLabel.Font = new Font(FontFamily.GenericMonospace, 10f);
        transport.Items.Add(_timeLabel);
        transport.Items.Add(new ToolStripSeparator());
        transport.Items.Add(new ToolStripLabel("Vol"));
        var volume = new ToolSlider
        {
            Minimum = 0, Maximum = 100, Value = 100, Height = 22, RoundThumb = true, FillColor = SystemColors.Highlight,
        };
        volume.ValueChanged += (_, _) => _playback.Volume = volume.Value / 100f;
        transport.Items.Add(new ToolStripControlHost(volume) { AutoSize = false, Width = 120 });
        AddSpeedSlider(transport);
        // Two empty items, before and after the transport buttons, put the buttons in the middle and the time and
        // volume at the right end. Their widths change with the toolbar width. The Vocals toggle sits at the left
        // end, before the left spacer.
        var leftSpacer = MakeSpacer();
        transport.Items.Insert(0, leftSpacer);
        _vocalsCheck.Text = "Vocals";
        _vocalsCheck.CheckOnClick = true;
        _vocalsCheck.Enabled = false;
        _vocalsCheck.CheckedChanged += (_, _) => OnVocalsToggled();
        transport.Items.Insert(0, _vocalsCheck);
        transport.SizeChanged += (_, _) => LayoutTransport(transport, leftSpacer, rightSpacer);
        // The time text is empty at the first layout. Lay out again only when its length changes, not on each tick.
        var timeLength = 0;
        _timeLabel.TextChanged += (_, _) =>
        {
            var length = _timeLabel.Text?.Length ?? 0;
            if (length == timeLength) return;
            timeLength = length;
            LayoutTransport(transport, leftSpacer, rightSpacer);
        };
        // A strip that sizes itself grows with its spacers, and wider spacers then make it grow again. With a fixed
        // size, the table cell sets its width.
        transport.AutoSize = false;
        transport.Height = transport.GetPreferredSize(Size.Empty).Height;
        transport.Margin = Padding.Empty;
        layout.Controls.Add(transport, 0, 3);

        // Docking takes the last added control first: the menu, then the toolbar under it.
        Controls.Add(layout);
        Controls.Add(toolbar);
        Controls.Add(menu);
        Controls.Add(_status);
        UpdateGridControls();
    }

    /// <summary>Adds one number field of the time signature, from TimeSignature.MIN to TimeSignature.MAX.</summary>
    private void AddSignatureInput(ToolStrip toolbar, StrictNumericUpDown input, int value)
    {
        input.Minimum = TimeSignature.MIN;
        input.Maximum = TimeSignature.MAX;
        input.Value = value;
        input.Width = 40;
        input.ValueChanged += (_, _) => OnSignatureChanged();
        toolbar.Items.Add(new ToolStripControlHost(input) { AutoSize = false, Width = 40 });
    }

    /// <summary>
    /// Playback: the transport actions as menu items. The keys are handled in ProcessCmdKey and OnKeyDown, so the
    /// items only show them. A step without a key shows none.
    /// </summary>
    private ToolStripMenuItem BuildPlaybackMenu()
    {
        var playback = new ToolStripMenuItem("&Playback");
        var playItems = new List<ToolStripMenuItem>();
        var stepItems = new List<ToolStripMenuItem>();

        void Item(string text, string? keys, Action onClick, List<ToolStripMenuItem> group)
        {
            var item = new ToolStripMenuItem(text, null, (_, _) => onClick());
            if (keys is not null) item.ShortcutKeyDisplayString = keys;
            playback.DropDownItems.Add(item);
            group.Add(item);
        }

        Item("&Play/Pause", "Space", TogglePlay, playItems);
        Item("&Stop", null, StopPlayback, playItems);
        playback.DropDownItems.Add(new ToolStripSeparator());
        Item("Go to s&tart", "Home", GoToStart, playItems);
        Item("Go to &end", "End", GoToEnd, playItems);
        playback.DropDownItems.Add(new ToolStripSeparator());
        Item("< 1/64", "Alt+Shift+Left", () => StepGrid(false, SIXTY_FOURTH_BEATS), stepItems);
        Item("< 1/32", "Ctrl+Shift+Left", () => StepGrid(false, THIRTY_SECOND_BEATS), stepItems);
        Item("< 1/16", "Shift+Left", () => StepGrid(false, SIXTEENTH_BEATS), stepItems);
        Item("< 1/8", "Left", () => StepGrid(false, EIGHTH_BEATS), stepItems);
        Item("< 1/4", "Ctrl+Left", () => StepGrid(false, QUARTER_NOTE_BEATS), stepItems);
        Item("< Bar", "Alt+Left", () => StepGrid(false, _signature.Beats), stepItems);
        playback.DropDownItems.Add(new ToolStripSeparator());
        Item("Bar >", "Alt+Right", () => StepGrid(true, _signature.Beats), stepItems);
        Item("1/4 >", "Ctrl+Right", () => StepGrid(true, QUARTER_NOTE_BEATS), stepItems);
        Item("1/8 >", "Right", () => StepGrid(true, EIGHTH_BEATS), stepItems);
        Item("1/16 >", "Shift+Right", () => StepGrid(true, SIXTEENTH_BEATS), stepItems);
        Item("1/32 >", "Ctrl+Shift+Right", () => StepGrid(true, THIRTY_SECOND_BEATS), stepItems);
        Item("1/64 >", "Alt+Shift+Right", () => StepGrid(true, SIXTY_FOURTH_BEATS), stepItems);
        playback.DropDownOpening += (_, _) =>
        {
            foreach (var item in playItems) item.Enabled = _playback.IsLoaded;
            // A step needs a beat grid, as the step buttons do.
            foreach (var item in stepItems) item.Enabled = _playback.IsLoaded && _beatGrid is not null;
        };
        return playback;
    }

    private void GoToStart()
    {
        if (!_playback.IsLoaded) return;
        _playback.Seek(0);
        ShowPlayhead();
    }

    private void GoToEnd()
    {
        if (!_playback.IsLoaded) return;
        _playback.Seek(_playback.DurationMs);
        ShowPlayhead();
    }

    private void StopPlayback()
    {
        _playback.Stop();
        UpdatePlayButton();
        ShowPlayhead();
    }

    private static ToolStripButton MakeToolButton(string text, Action onClick)
    {
        var b = new ToolStripButton(text);
        b.Click += (_, _) => onClick();
        return b;
    }

    private static void AddStepButton(ToolStrip strip, ToolStripButton button, string text, Action onClick)
    {
        button.Text = text;
        button.Click += (_, _) => onClick();
        strip.Items.Add(button);
    }

    private static ToolStripLabel MakeSpacer() => new()
    {
        AutoSize = false, Width = 0, Margin = Padding.Empty, Overflow = ToolStripItemOverflow.Never,
    };

    /// <summary>
    /// Sets the two spacer widths. The items before the left spacer sit at the left end, the items between the spacers
    /// sit in the middle of the strip, and the items after the right spacer sit at the right end. If the middle items
    /// would overlap the right items, the middle items move left. If the items do not fit at all, both spacers are 0
    /// and the overflow menu takes the rest.
    /// </summary>
    /// <summary>
    /// Adds the speed slider. It snaps to the PlaybackSpeed steps. The label has a fixed width, so that a new speed
    /// does not move the other items.
    /// </summary>
    private void AddSpeedSlider(ToolStrip transport)
    {
        transport.Items.Add(new ToolStripSeparator());
        transport.Items.Add(new ToolStripLabel("Speed") { ToolTipText = "Playback speed. The pitch stays the same." });
        var speed = new ToolSlider
        {
            Minimum = 0, Maximum = PlaybackSpeed.Steps.Count - 1, Value = PlaybackSpeed.NORMAL_INDEX, Height = 22,
        };
        var label = new ToolStripLabel(PlaybackSpeed.Label(1)) { AutoSize = false, Width = 40 };
        speed.ValueChanged += (_, _) =>
        {
            var wanted = PlaybackSpeed.Steps[speed.Value];
            _playback.Speed = wanted;
            if (!PlaybackSpeed.Same(_playback.Speed, wanted))
            {
                // The output did not open at the new speed. The slider goes back to the speed that plays.
                speed.Value = PlaybackSpeed.Steps.ToList().IndexOf(_playback.Speed);
                _status.ShowMessage($"Cannot play at {PlaybackSpeed.Label(wanted)}.");
                return;
            }
            label.Text = PlaybackSpeed.Label(wanted);
        };
        transport.Items.Add(new ToolStripControlHost(speed) { AutoSize = false, Width = 70 });
        transport.Items.Add(label);
    }

    private static void LayoutTransport(ToolStrip strip, ToolStripItem leftSpacer, ToolStripItem rightSpacer)
    {
        int head = 0, middle = 0, tail = 0;
        var part = 0;
        foreach (ToolStripItem item in strip.Items)
        {
            if (item == leftSpacer || item == rightSpacer)
            {
                part++;
                continue;
            }
            var width = (item.AutoSize ? item.GetPreferredSize(Size.Empty).Width : item.Width) + item.Margin.Horizontal;
            if (part == 0) head += width;
            else if (part == 1) middle += width;
            else tail += width;
        }
        var total = strip.DisplayRectangle.Width;
        var left = Math.Max(0, (total - middle) / 2 - head);
        var right = total - head - left - middle - tail;
        if (right < 0)
        {
            left = Math.Max(0, left + right);
            right = 0;
        }
        if (leftSpacer.Width == left && rightSpacer.Width == right) return;
        leftSpacer.Width = left;
        rightSpacer.Width = right;
        // A width change on an item that does not size itself does not lay out the strip again.
        strip.PerformLayout();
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
        // An edit of a time or a text deselects the other rows, so that row commands after it act on the edited row.
        _grid.CellBeginEdit += (_, e) =>
        {
            foreach (var cell in _grid.SelectedCells.Cast<DataGridViewCell>().Where(c => c.RowIndex != e.RowIndex)
                         .ToList())
                cell.Selected = false;
        };
        // Double-click a cell to edit it with its current text kept. F2 does the same.
        // Double-click the row header to seek playback to that line.
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || _grid.IsCurrentCellInEditMode) return;
            _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
            _grid.BeginEdit(false);
        };
        _grid.SelectionChanged += (_, _) => UpdateSelectionCommands();
        _grid.CurrentCellChanged += (_, _) => UpdateSelectionCommands();
        // A left click on the table background, below the rows or right of the columns, clears the selection.
        _grid.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && _grid.HitTest(e.X, e.Y).Type == DataGridViewHitTestType.None)
                ClearGridSelection();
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
        _playheadMenuItem.Click += (_, _) => SnapToPlayhead();
        _duplicateMenuItem.Click += (_, _) => DuplicateToPlayhead();
        _clearTimingMenuItem.Click += (_, _) => ClearTiming();
        _copyOffsetsMenuItem.Click += (_, _) => CopyOffsets();
        _pasteOffsetsMenuItem.Click += (_, _) => PasteOffsets();
        _deleteMenuItem.Click += (_, _) => DeleteLines();
        _rowMenu.Items.Add(_snapMenuItem);
        _rowMenu.Items.Add(_playheadMenuItem);
        _rowMenu.Items.Add(_duplicateMenuItem);
        _rowMenu.Items.Add(_clearTimingMenuItem);
        _rowMenu.Items.Add(new ToolStripSeparator());
        _rowMenu.Items.Add(_copyOffsetsMenuItem);
        _rowMenu.Items.Add(_pasteOffsetsMenuItem);
        _rowMenu.Items.Add(new ToolStripSeparator());
        _rowMenu.Items.Add(_deleteMenuItem);
        _rowMenu.Opening += (_, e) =>
        {
            var selected = SelectedRows().Count;
            _snapMenuItem.Enabled = _beatGrid is not null && selected > 0;
            _playheadMenuItem.Enabled = selected > 0 && _playback.IsLoaded;
            _duplicateMenuItem.Enabled = selected > 0 && _playback.IsLoaded;
            _clearTimingMenuItem.Enabled = selected > 0;
            _copyOffsetsMenuItem.Enabled = selected >= 2;
            _pasteOffsetsMenuItem.Enabled = selected >= 2 && ClipboardOffsets()?.Length == selected;
            _deleteMenuItem.Enabled = selected > 0;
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
        if (!_undoQueued)
        {
            _undoQueued = true;
            BeginInvoke(RecordUndoNow);
        }
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        BeginInvoke(() => { if (_rebuildQueued) RebuildGrid(); });
    }

    /// <summary>
    /// Records the document as the current undo state. A state equal to the current one adds no step.
    /// </summary>
    private void RecordUndoNow()
    {
        _undoQueued = false;
        _history.Record(_document.Snapshot());
    }

    /// <summary>
    /// Starts the undo history again from the document as it is after the current UI message. Call it after the first
    /// document change of a load, so that the queued record of the load runs first.
    /// </summary>
    private void ResetUndo() => BeginInvoke(() => _history.Reset(_document.Snapshot()));

    /// <summary>
    /// Edit > Undo: goes back one step of line and tag changes. An open cell edit is kept as a step first.
    /// </summary>
    private void Undo()
    {
        CommitEdit();
        RecordUndoNow();
        if (!_history.CanUndo) return;
        _document.Restore(_history.Undo());
    }

    /// <summary>Edit > Redo: goes forward one undone step.</summary>
    private void Redo()
    {
        CommitEdit();
        RecordUndoNow();
        if (!_history.CanRedo) return;
        _document.Restore(_history.Redo());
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
            if (_pendingSelection is { } rows)
            {
                foreach (var r in rows.Where(r => r < _grid.Rows.Count))
                foreach (DataGridViewCell cell in _grid.Rows[r].Cells)
                    cell.Selected = true;
                _pendingSelection = null;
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
        if (_songPath is null && _document.Lines.Count == 0 && !_noSongWarned)
        {
            // Once per empty project: the first line without a song gets a warning. OK adds the line and ends the
            // warnings for this project. Cancel adds nothing, so the next first line warns again.
            if (MessageBox.Show(this, "No song is loaded yet. The new line starts at 0:00.000.\n\n"
                                      + "Open a song (File > Open song) to time lines against playback.",
                    APP_NAME, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;
            _noSongWarned = true;
        }
        _pendingSelect = _document.Add(SnapIfOn(_playback.PositionMs));
        _pendingEdit = true;
    }

    /// <summary>
    /// The nearest grid point while Snap is on and a grid exists, at the size that the waveform shows. Otherwise the
    /// time is unchanged. A new line and a click in the waveform use it.
    /// </summary>
    private long SnapIfOn(long ms) =>
        _snapCheck.Checked && _beatGrid is not null
            ? Quantizer.Snap(ms, _beatGrid, SnapDivision, _playback.DurationMs)
            : ms;

    private void DeleteLines()
    {
        if (_grid.IsCurrentCellInEditMode) _grid.CancelEdit();
        var rows = SelectedRows().OrderDescending().ToList();
        if (rows.Count == 0) return;
        _pendingSelect = rows[^1];
        foreach (var r in rows) _document.RemoveAt(r);
    }

    /// <summary>
    /// Moves the selected lines. The first goes to the playhead, and the others keep their offsets from it, as with
    /// Duplicate to playhead. The time is not quantized. The moved lines stay selected.
    /// </summary>
    private void SnapToPlayhead()
    {
        CommitEdit();
        var rows = SelectedRows();
        if (rows.Count == 0 || !_playback.IsLoaded) return;
        var position = _playback.PositionMs;
        if (_document.Lines[rows[0]].TimeMs == position) return;
        var moved = _document.MoveTo(rows, position, _playback.DurationMs);
        _pendingSelect = moved[0];
        _pendingSelection = [.. moved];
    }

    /// <summary>
    /// Copies the selected lines. The first copy goes to the playhead, and the others keep their offsets. The copies
    /// become the selection.
    /// </summary>
    private void DuplicateToPlayhead()
    {
        CommitEdit();
        var rows = SelectedRows();
        if (rows.Count == 0 || !_playback.IsLoaded) return;
        var copies = _document.Duplicate(rows, _playback.PositionMs, _playback.DurationMs);
        _pendingSelect = copies[0];
        _pendingSelection = [.. copies];
    }

    /// <summary>
    /// Sets the selected lines to 0:00.000. They keep their order among themselves, and they stay selected.
    /// </summary>
    private void ClearTiming()
    {
        CommitEdit();
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        var cleared = _document.ClearTimes(rows);
        _pendingSelect = cleared[0];
        _pendingSelection = [.. cleared];
    }

    /// <summary>Puts the offsets of the selected lines from the first selected line on the system clipboard.</summary>
    private void CopyOffsets()
    {
        CommitEdit();
        var rows = SelectedRows();
        if (rows.Count < 2) return;
        var offsets = LineOffsets.FromTimes([.. rows.Select(r => _document.Lines[r].TimeMs)]);
        try
        {
            Clipboard.SetText(LineOffsets.Format(offsets));
        }
        catch (ExternalException ex)
        {
            ShowError($"Cannot write to the clipboard: {ex.Message}");
            return;
        }
        _status.ShowMessage($"Copied the offsets of {rows.Count} lines.");
    }

    /// <summary>
    /// Gives the selected lines the offsets on the clipboard. The first selected line keeps its time. The count of
    /// offsets must equal the count of selected lines.
    /// </summary>
    private void PasteOffsets()
    {
        CommitEdit();
        var rows = SelectedRows();
        if (rows.Count < 2 || ClipboardOffsets() is not { } offsets || offsets.Length != rows.Count) return;
        var moved = _document.ApplyOffsets(rows, offsets, _playback.IsLoaded ? _playback.DurationMs : long.MaxValue);
        _pendingSelect = moved[0];
        _pendingSelection = [.. moved];
    }

    /// <summary>The offsets on the system clipboard, or null if it holds other text or cannot be read.</summary>
    private static long[]? ClipboardOffsets() =>
        LineOffsets.TryParse(ClipboardText(), out var offsets) ? offsets : null;

    /// <summary>The text on the system clipboard, or null if it holds none or another program has it locked.</summary>
    private static string? ClipboardText()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch (ExternalException)
        {
            return null;
        }
    }

    /// <summary>Ctrl+C: puts the selected lines on the system clipboard as LRC text with millisecond times.</summary>
    private void CopyLines()
    {
        CommitEdit();
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        try
        {
            Clipboard.SetText(LineClipboard.Format(rows.Select(r => _document.Lines[r])));
        }
        catch (ExternalException ex)
        {
            ShowError($"Cannot write to the clipboard: {ex.Message}");
            return;
        }
        _status.ShowMessage(rows.Count == 1 ? "Copied 1 line." : $"Copied {rows.Count} lines.");
    }

    /// <summary>
    /// Ctrl+V: adds the lines on the system clipboard. The first line goes to the playhead, and the others keep their
    /// offsets. Plain text adds one line per text line at the playhead. The new lines become the selection.
    /// </summary>
    private void PasteLinesAtPlayhead()
    {
        CommitEdit();
        if (!_playback.IsLoaded || LineClipboard.Parse(ClipboardText()) is not { } lines) return;
        var added = _document.InsertLines(lines, _playback.PositionMs, _playback.DurationMs);
        _pendingSelect = added[0];
        _pendingSelection = [.. added];
    }

    /// <summary>Selects every line. An open cell edit is kept first.</summary>
    private void SelectAllLines()
    {
        CommitEdit();
        if (_document.Lines.Count == 0) return;
        _grid.SelectAll();
    }

    /// <summary>Enables the toolbar's Delete line only while one or more lines are selected.</summary>
    private void UpdateSelectionCommands() => _deleteLineButton.Enabled = SelectedRows().Count > 0;

    private bool HasGridSelection() => _grid.CurrentCell is not null || _grid.SelectedCells.Count > 0;

    /// <summary>
    /// Selects no row and no current cell. An open cell edit is kept first, so that the click or the key loses no
    /// text.
    /// </summary>
    private void ClearGridSelection()
    {
        CommitEdit();
        _grid.ClearSelection();
        _grid.CurrentCell = null;
    }

    /// <summary>Rows of the selected cells plus the current cell row, ascending.</summary>
    private List<int> SelectedRows() =>
        [.. _grid.SelectedCells.Cast<DataGridViewCell>().Select(c => c.RowIndex)
            .Append(_grid.CurrentCell?.RowIndex ?? -1)
            .Where(r => r >= 0 && r < _document.Lines.Count)
            .Distinct().Order()];

    // ---- Beat grid ----

    /// <summary>The Grid list value as stored in a project: a size in beats, or GridSettings.AUTO_DIVISION.</summary>
    private double Division => _divisionCombo.SelectedIndex <= 0 ? GridSettings.AUTO_DIVISION
        : GridSettings.DIVISIONS[_divisionCombo.SelectedIndex - 1];

    /// <summary>The size in beats that Snap uses. For Auto it is the size that the waveform shows now.</summary>
    private double SnapDivision => _waveform.EffectiveDivision;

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
        var moved = Quantizer.Apply(_document, rows, _beatGrid, SnapDivision, _playback.DurationMs);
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
        if (target is not { } ms) return;
        _playback.Seek(ms);
        ShowPlayhead();
    }

    /// <summary>
    /// Pages a zoomed waveform to the playhead after a transport control, also if the user scrolled the view away.
    /// </summary>
    private void ShowPlayhead()
    {
        _waveform.PositionMs = _playback.PositionMs;
        _waveform.ShowPlayhead();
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

    private static Color CurrentLineColor => HighlightColors.CurrentLine(SystemColors.Window, SystemColors.Highlight);

    /// <summary>A change of the Windows colors repaints the highlights with the new highlight color.</summary>
    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        if (_highlighted >= 0 && _highlighted < _grid.Rows.Count)
            _grid.Rows[_highlighted].DefaultCellStyle.BackColor = CurrentLineColor;
        _waveform.Invalidate();
    }

    /// <summary>
    /// Tap tempo: each click on Tap is one beat. From the second tap the BPM follows the taps. The beat 1 time stays.
    /// </summary>
    private void TapBpm()
    {
        if (!_playback.IsLoaded) return;
        if (_tapTempo.Tap(_tapClock.ElapsedMilliseconds) is not { } bpm) return;
        SetBeatGrid(new BeatGrid(bpm, _beatGrid?.OffsetMs ?? 0));
        GridSettingChanged();
    }

    /// <summary>Reads the two time signature fields. Each field keeps its value in its own range.</summary>
    private void OnSignatureChanged()
    {
        if (_updatingGridControls) return;
        var signature = new TimeSignature((int)_beatsInput.Value, (int)_unitInput.Value);
        if (signature == _signature) return;
        _signature = signature;
        SetBeatGrid(_beatGrid);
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
            grid = new BeatGrid(bpm, grid.OffsetMs) { BeatsPerBar = _signature.Beats };
        }
        _beatGrid = grid;
        _waveform.Grid = grid;
        _playback.MetronomeGrid = grid;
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
            _quantizeMenuItem.Enabled = hasGrid;
            _stepBackButton.Enabled = hasGrid;
            _stepForwardButton.Enabled = hasGrid;
            _eighthBackButton.Enabled = hasGrid;
            _eighthForwardButton.Enabled = hasGrid;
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

    /// <summary>
    /// Keeps Toggle snapping for the next run. A failed write keeps the choice for this run only. The project does
    /// not change, so it does not become unsaved.
    /// </summary>
    private void SaveSnapPreference()
    {
        _preferences.Snap = _snapCheck.Checked;
        try
        {
            _preferences.Save(AppPreferences.DefaultPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The preference is a convenience. A failed write must not interrupt the user.
        }
    }

    /// <summary>A new song starts with the default grid size. Toggle snapping keeps its app-level state.</summary>
    private void ResetGridSettings()
    {
        _updatingGridControls = true;
        try
        {
            _divisionCombo.SelectedIndex = DEFAULT_DIVISION_INDEX;
            ShowSignature(TimeSignature.DEFAULT);
        }
        finally
        {
            _updatingGridControls = false;
        }
    }

    /// <summary>Sets the signature and its two fields. The caller sets _updatingGridControls.</summary>
    private void ShowSignature(TimeSignature signature)
    {
        _signature = signature;
        _beatsInput.Value = signature.Beats;
        _unitInput.Value = signature.Unit;
    }

    private void ApplyGridSettings(GridSettings settings)
    {
        _updatingGridControls = true;
        try
        {
            _divisionCombo.SelectedIndex = GridSettings.IsAuto(settings.Division) ? 0
                : Array.IndexOf(GridSettings.DIVISIONS, settings.Division) + 1;
            ShowSignature(settings.Signature);
        }
        finally
        {
            _updatingGridControls = false;
        }
        SetBeatGrid(new BeatGrid(settings.Bpm, settings.OffsetMs));
    }

    /// <summary>
    /// Detects the tempo and beat 1 in the background. The automatic run on song open does not replace a grid from a
    /// project. The Detect button (fromUser) replaces any grid and reports the result in the status bar.
    /// </summary>
    private void StartBeatDetection(bool fromUser = false)
    {
        _beatCts?.Cancel();
        if (_songPath is null) return;
        var cts = new CancellationTokenSource();
        _beatCts = cts;
        var path = _songPath;
        _detectButton.Enabled = false;
        if (fromUser) _status.ShowMessage("Detecting tempo...");
        Task.Run(() =>
        {
            using var reader = AudioReader.Open(path);
            return BeatDetector.Detect(reader.Samples, reader.TotalFrames, cts.Token);
        }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || IsDisposed) return;
            _detectButton.Enabled = true;
            var grid = t is { IsCompletedSuccessfully: true, Result: { } g } ? g : null;
            if (fromUser)
            {
                _status.ShowMessage(grid is null ? "No steady tempo found." : $"Detected {grid.Bpm:0.0} BPM.");
                if (grid is null) return;
                SetBeatGrid(grid);
                GridSettingChanged();
                return;
            }
            if (!_projectGridLoaded && grid is not null) SetBeatGrid(grid);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ---- Playback ----

    private void TogglePlay()
    {
        if (!_playback.IsLoaded) return;
        if (_playback.IsPlaying)
        {
            _playback.Pause();
        }
        else
        {
            _playback.Play();
            ShowPlayhead();
        }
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
            _grid.Rows[current].DefaultCellStyle.BackColor = CurrentLineColor;
            _grid.Rows[current].HeaderCell.Value = ">";
        }
        _highlighted = current;
    }

    private static string FormatMs(long ms) =>
        string.Create(CultureInfo.InvariantCulture, $"{ms / 60000:00}:{ms / 1000 % 60:00}.{ms % 1000:000}");

    /// <summary>
    /// Form hotkeys. Enter adds a line, and Delete deletes the selected lines. Left and Right step the playhead by a
    /// 1/8 note. Ctrl+Left and Ctrl+Right step by a 1/4 note, Shift+Left and Shift+Right by a 1/16 note, and
    /// Ctrl+Shift+Left and Ctrl+Shift+Right by a 1/32 note, and Alt+Shift+Left and Alt+Shift+Right by a 1/64 note.
    /// They work only if no cell is in edit mode and no text, number or list field has focus. In that case the arrow
    /// keys do not move the table selection.
    /// </summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        var modifiers = keyData & Keys.Modifiers;
        double? step = key is Keys.Left or Keys.Right
            ? modifiers switch
            {
                Keys.None => EIGHTH_BEATS,
                Keys.Shift => SIXTEENTH_BEATS,
                Keys.Control => QUARTER_NOTE_BEATS,
                Keys.Control | Keys.Shift => THIRTY_SECOND_BEATS,
                Keys.Alt | Keys.Shift => SIXTY_FOURTH_BEATS,
                Keys.Alt => _signature.Beats,
                _ => null,
            }
            : null;
        // Ctrl+Z and Ctrl+Y act on the lines only outside a text field, where the field keeps its own undo.
        // Esc clears the table selection. In a cell edit it cancels the edit instead, as the table does by itself.
        if (keyData == Keys.Escape && HasGridSelection() && HotkeysAllowed())
        {
            ClearGridSelection();
            return true;
        }
        if ((keyData is Keys.Enter or Keys.Delete or (Keys.Control | Keys.Z) or (Keys.Control | Keys.Y)
                 or (Keys.Control | Keys.C) or (Keys.Control | Keys.V) or (Keys.Control | Keys.D)
                 or (Keys.Control | Keys.A) or Keys.Home or Keys.End
             || step is not null) && HotkeysAllowed())
        {
            switch (keyData)
            {
                case Keys.Home:
                    GoToStart();
                    break;
                case Keys.End:
                    GoToEnd();
                    break;
                case Keys.Control | Keys.A:
                    SelectAllLines();
                    break;
                case Keys.Control | Keys.C:
                    CopyLines();
                    break;
                case Keys.Control | Keys.V:
                    PasteLinesAtPlayhead();
                    break;
                case Keys.Control | Keys.D:
                    DuplicateToPlayhead();
                    break;
                case Keys.Control | Keys.Z:
                    Undo();
                    break;
                case Keys.Control | Keys.Y:
                    Redo();
                    break;
                case Keys.Enter:
                    AddLine();
                    break;
                case Keys.Delete:
                    DeleteLines();
                    break;
                default:
                    StepGrid(key == Keys.Right, step!.Value);
                    break;
            }
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    private bool HotkeysAllowed()
    {
        if (_grid.IsCurrentCellInEditMode || _rowMenu.Visible) return false;
        Control focused = this;
        while (focused is ContainerControl { ActiveControl: { } inner }) focused = inner;
        for (var c = focused; c is not null; c = c.Parent)
            if (c is TextBoxBase or UpDownBase or ComboBox or TrackBar or ToolSlider) return false;
        return true;
    }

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
        _songPeaks = null;
        _waveform.Peaks = null;
        _waveform.Progress = 0;
        var progress = new Progress<double>(p => { if (!cts.IsCancellationRequested) _waveform.Progress = p; });
        // The same read records an exact copy of the song for playback, because decoder seeks are not exact.
        Task.Run(() =>
        {
            using var reader = AudioReader.Open(path);
            var rate = reader.Samples.WaveFormat.SampleRate;
            var buckets = (int)Math.Clamp(reader.TotalFrames * PEAKS_PER_SECOND / rate + 1, 1, int.MaxValue);
            var recorder = new PcmRecorder(reader.Samples);
            var peaks = PeakCalculator.Compute(recorder, reader.TotalFrames, buckets, progress, cts.Token);
            return (Peaks: peaks, Copy: recorder.ToStream());
        }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || IsDisposed)
            {
                if (t.IsCompletedSuccessfully) t.Result.Copy.Dispose();
                return;
            }
            _waveform.Progress = null;
            if (!t.IsCompletedSuccessfully) return;
            _songPeaks = t.Result.Peaks;
            ShowPeaks();
            _playback.UseExactCopy(t.Result.Copy);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ---- File menu ----

    /// <summary>Fills File > Open recent. With no recent files the item is disabled.</summary>
    private void BuildRecentMenu()
    {
        var items = _recentMenuItem.DropDownItems;
        while (items.Count > 0) items[0].Dispose();
        foreach (var path in _recent.Projects) items.Add(RecentItem(path, true));
        if (_recent.Projects.Count > 0 && _recent.Songs.Count > 0) items.Add(new ToolStripSeparator());
        foreach (var path in _recent.Songs) items.Add(RecentItem(path, false));
        _recentMenuItem.Enabled = items.Count > 0;
    }

    private ToolStripMenuItem RecentItem(string path, bool project) =>
        new(Path.GetFileName(path).Replace("&", "&&"), null, (_, _) => OpenRecent(path, project))
        {
            ToolTipText = path,
        };

    /// <summary>
    /// Opens a recent project or song. A file that no longer exists leaves the list, and the user is told.
    /// </summary>
    private void OpenRecent(string path, bool project)
    {
        if (!File.Exists(path))
        {
            _recent.Remove(path);
            SaveRecent();
            ShowError($"The file was not found and was removed from the recent list:\n{path}");
            return;
        }
        if (project)
        {
            if (!ConfirmStopPlayback("Opening a project stops playback.") || !ConfirmDiscard()) return;
            OpenProject(path);
        }
        else
        {
            if (!ConfirmStopPlayback("Opening a song stops playback.") || !ConfirmDiscard()) return;
            OpenSongFromUser(path);
        }
    }

    private void RememberProject(string path)
    {
        _recent.AddProject(Path.GetFullPath(path));
        SaveRecent();
        ShellRecent.Add(path);
    }

    private void RememberSong(string path)
    {
        _recent.AddSong(Path.GetFullPath(path));
        SaveRecent();
        ShellRecent.Add(path);
    }

    /// <summary>Writes recent.json. A failed write keeps the lists for this run only.</summary>
    private void SaveRecent()
    {
        try
        {
            _recent.Save(RecentFiles.DefaultPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The recent list is a convenience. A failed write must not stop an open or a save.
        }
    }

    private void OpenSongDialog()
    {
        // Open song closes the current project, so the save prompt comes before the file picker.
        if (!ConfirmStopPlayback("Opening a song stops playback.") || !ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog();
        dlg.Filter = SONG_FILTER;
        dlg.Title = "Open song";
        if (dlg.ShowDialog(this) == DialogResult.OK) OpenSongFromUser(dlg.FileName);
    }

    /// <summary>
    /// Opens a song chosen by the user (not through a project). The current project closes: its lines, tags and path
    /// go away. The empty table is filled from the song's unsynced lyrics tag at 0:00.00. Edit > Whisper > Generate
    /// Timings guesses the times. If the song does not open, the current project stays.
    /// </summary>
    private void OpenSongFromUser(string path)
    {
        if (!OpenSong(path)) return;
        RememberSong(path);
        _projectPath = null;
        _document.Clear();
        ResetUndo();
        // Clear marks the document as changed. A new song with no lines yet has nothing to save.
        _dirty = false;
        UpdateTitle();
        var lyrics = SongTags.ReadLyrics(path);
        if (lyrics is null) return;
        if (LyricText.HasTimestamps(lyrics))
        {
            ApplyImported(LrcFormat.Parse(lyrics));
            return;
        }
        var lines = LyricText.Lines(lyrics);
        if (lines.Count == 0) return;
        FillLines(lines);
        _status.ShowMessage("Lines loaded from the lyrics tag. Edit > Whisper > Generate timings guesses their times.");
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
        _vocalSamples = null;
        _vocalPeaks = null;
        _vocalsCheck.Checked = false;
        _vocalsCheck.Enabled = true;
        if (_downloadCts is null) _status.Clear();
        _songPath = path;
        _storedSongPath = null;
        StartVocalExtraction(path);
        _lyricsMenuItem.Enabled = true;
        _closeSongMenuItem.Enabled = true;
        SetEmbedChecks(false, false, true);
        _tapButton.Enabled = true;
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

    /// <summary>
    /// Closes the song and the project after the save prompt, and returns the window to its start state. The lines,
    /// tags and beat grid go away. The song file itself does not change.
    /// </summary>
    private void CloseSong()
    {
        if (_songPath is null || !ConfirmStopPlayback("Closing the song stops playback.") || !ConfirmDiscard())
            return;
        _peakCts?.Cancel();
        _peakCts = null;
        _beatCts?.Cancel();
        _beatCts = null;
        _alignCts?.Cancel();
        _alignCts = null;
        _vocalsCts?.Cancel();
        _vocalsCts = null;
        _vocalSamples = null;
        _vocalPeaks = null;
        _songPeaks = null;
        _vocalsError = null;
        _vocalsCheck.Checked = false;
        _vocalsCheck.Enabled = false;
        _playback.Unload();
        _songPath = null;
        _storedSongPath = null;
        _noSongWarned = false;
        SetEmbedChecks(false, false, false);
        _projectPath = null;
        _document.Clear();
        ResetUndo();
        _waveform.Peaks = null;
        _waveform.Progress = null;
        _waveform.DurationMs = 0;
        _waveform.PositionMs = 0;
        _projectGridLoaded = false;
        ResetGridSettings();
        SetBeatGrid(null);
        _lyricsMenuItem.Enabled = false;
        _closeSongMenuItem.Enabled = false;
        _tapButton.Enabled = false;
        _detectButton.Enabled = false;
        if (_downloadCts is null) _status.Clear();
        UpdatePlayButton();
        // Clear marks the document as changed. An empty window has nothing to save.
        _dirty = false;
        UpdateTitle();
    }

    private void OpenProjectDialog()
    {
        if (!ConfirmStopPlayback("Opening a project stops playback.") || !ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog();
        dlg.Filter = PROJECT_FILTER;
        dlg.Title = "Open project";
        if (dlg.ShowDialog(this) == DialogResult.OK) OpenProject(dlg.FileName);
    }

    /// <summary>Opens a project file. The caller asks first about playback and unsaved changes.</summary>
    private void OpenProject(string projectPath)
    {
        LoadedProject loaded;
        try
        {
            loaded = ProjectFile.Load(projectPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or System.Text.Json.JsonException)
        {
            ShowError($"Cannot open project: {ex.Message}");
            return;
        }

        var songPath = loaded.SongPath;
        var relocated = false;
        var fromCopy = false;
        if (songPath is null && loaded.Media?.Song is { } embedded)
        {
            // The project holds the song. It plays from a copy on disk, and a save keeps the original path.
            try
            {
                songPath = WriteSongCopy(embedded);
                fromCopy = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowError($"Cannot unpack the song from the project: {ex.Message}");
                return;
            }
        }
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
        if (fromCopy) _storedSongPath = loaded.StoredSongPath;
        ReplaceDocument(loaded.Document);
        ResetUndo();
        if (loaded.Grid is not null)
        {
            _projectGridLoaded = true;
            ApplyGridSettings(loaded.Grid);
        }
        if (loaded.Media?.Vocals is { } vocals) UseStoredVocals(vocals);
        SetEmbedChecks(loaded.Media?.Song is not null, loaded.Media?.Vocals is not null, true);
        _projectPath = projectPath;
        RememberProject(projectPath);
        _dirty = relocated;
        UpdateTitle();
        if (fromCopy) _status.ShowMessage("The song file was not found. The song plays from the copy in the project.");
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
        bool vocalsMissing;
        if (saveAs || path is null)
        {
            using var dlg = new SaveFileDialog();
            dlg.Filter = PROJECT_FILTER;
            dlg.Title = "Save project";
            dlg.InitialDirectory = Path.GetDirectoryName(_projectPath ?? SongRecordPath);
            dlg.FileName = Path.GetFileNameWithoutExtension(_projectPath ?? SongRecordPath) + ".lyricproj";
            if (dlg.ShowDialog(this) != DialogResult.OK) return false;
            path = dlg.FileName;
        }
        try
        {
            var grid = _beatGrid is null ? null
                : new GridSettings(_beatGrid.Bpm, _beatGrid.OffsetMs, Division, _signature);
            ProjectFile.Save(path, SongRecordPath, _document, grid, BuildMedia(out vocalsMissing));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"Cannot save project: {ex.Message}");
            return false;
        }
        _projectPath = path;
        RememberProject(path);
        _dirty = false;
        if (vocalsMissing)
        {
            // The file has no vocals yet, so the project stays unsaved until a save after the extraction.
            _dirty = true;
            _status.ShowMessage("The vocals are still being extracted and were not embedded. Save again when they "
                                + "are ready.");
        }
        UpdateTitle();
        return true;
    }

    /// <summary>The song path that a save records: the original file, also when the song plays from a copy.</summary>
    private string SongRecordPath => _storedSongPath ?? _songPath!;

    /// <summary>
    /// The audio for the checked Embed items. vocalsMissing is true if Embed vocals is checked but the extraction has
    /// not ended. A song file that cannot be read throws IOException, and the save fails.
    /// </summary>
    private ProjectMedia? BuildMedia(out bool vocalsMissing)
    {
        vocalsMissing = false;
        EmbeddedSong? song = null;
        if (_embedSongMenuItem.Checked && _songPath is not null)
            song = new EmbeddedSong(Path.GetFileName(SongRecordPath), File.ReadAllBytes(_songPath));
        EmbeddedVocals? vocals = null;
        if (_embedVocalsMenuItem.Checked)
        {
            if (_vocalSamples is { } samples) vocals = new EmbeddedVocals(VocalExtractor.OUTPUT_RATE, samples);
            else vocalsMissing = true;
        }
        return song is null && vocals is null ? null : new ProjectMedia(song, vocals);
    }

    private void SetEmbedChecks(bool song, bool vocals, bool enabled)
    {
        _embedSongMenuItem.Checked = song;
        _embedVocalsMenuItem.Checked = vocals;
        _embedSongMenuItem.Enabled = enabled;
        _embedVocalsMenuItem.Enabled = enabled;
    }

    /// <summary>
    /// Writes an embedded song to the app's cache folder and returns the path. The name comes from a hash of the
    /// bytes, so that the same song is written once.
    /// </summary>
    private static string WriteSongCopy(EmbeddedSong song)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LrcEditor",
            "embedded");
        Directory.CreateDirectory(dir);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(song.Data))[..16];
        var path = Path.Combine(dir, hash + Path.GetExtension(song.FileName));
        if (!File.Exists(path) || new FileInfo(path).Length != song.Data.Length) File.WriteAllBytes(path, song.Data);
        return path;
    }

    /// <summary>
    /// Uses vocals from the project in place of a new extraction. Vocals at another rate are ignored, and the
    /// extraction goes on.
    /// </summary>
    private void UseStoredVocals(EmbeddedVocals vocals)
    {
        if (vocals.Rate != VocalExtractor.OUTPUT_RATE) return;
        _vocalsCts?.Cancel();
        _vocalsCts = null;
        _vocalsError = null;
        _vocalSamples = vocals.Samples;
        _vocalPeaks = VocalPeaks(vocals.Samples);
        ShowPeaks();
    }

    /// <summary>
    /// Vocal peaks at the bucket rate of the song peaks, so that both waveforms have the same detail.
    /// </summary>
    private static PeakData VocalPeaks(float[] vocals)
    {
        var buckets = (int)Math.Clamp(vocals.LongLength * PEAKS_PER_SECOND / VocalExtractor.OUTPUT_RATE + 1, 1,
            int.MaxValue);
        return PeakCalculator.FromMono(vocals, buckets);
    }

    /// <summary>
    /// File > Export as unsynced lyrics: writes the line texts without times to a .txt file, as the Editor tab of the
    /// Unsynced lyrics window shows them. The song file and its tags never change.
    /// </summary>
    private void ExportUnsyncedLyrics()
    {
        CommitEdit();
        if (_document.Lines.Count == 0)
        {
            _status.ShowMessage("There are no lines to export.");
            return;
        }
        var text = LyricText.ToText(_document.Lines.Select(l => l.Text));
        var suggested = _songPath is null ? null : Path.ChangeExtension(SongRecordPath, ".txt");
        string[] protectedPaths = _songPath is null ? [] : [SongRecordPath, _songPath];
        if (UnsyncedLyricsFile.Save(this, "Export as unsynced lyrics", text, suggested, protectedPaths))
            _status.ShowMessage($"Exported {_document.Lines.Count} lines as unsynced lyrics.");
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
    /// lines that start after the song ends. If replaceAsked is true, the caller already asked, and the lines are
    /// replaced without the replace or append question.
    /// </summary>
    private void ApplyImported(LyricDocument incoming, bool replaceAsked = false)
    {
        var append = false;
        if (_document.Lines.Count > 0 && !replaceAsked)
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
        // The Tags tab shows the lyrics tag. The Editor tab shows the table lines as unsynced text, or the tag text
        // while the table is empty, so that Replace can start from it.
        var tagText = SongTags.ReadLyrics(_songPath);
        var initial = _document.Lines.Count > 0
            ? LyricText.ToText(_document.Lines.Select(l => l.Text))
            : tagText ?? "";
        using var dlg = new UnsyncedLyricsDialog(initial, tagText, _document.Lines.Count,
            Path.ChangeExtension(SongRecordPath, ".txt"), SongRecordPath, _songPath);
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
            FillLines(LyricText.Lines(text));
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

    /// <summary>Replaces the lines with the given texts at 0:00.00. Tags are kept.</summary>
    private void FillLines(IReadOnlyList<string> lines)
    {
        CancelAlign();
        var tags = _document.Tags.ToList();
        _document.Clear();
        foreach (var (k, v) in tags) _document.Tags[k] = v;
        foreach (var line in lines) _document.Add(0, line);
        _pendingSelect = 0;
    }

    /// <summary>Edit > Reset line timing: sets every line time to 0:00.00 after a confirmation.</summary>
    private void ResetAllTimes()
    {
        CommitEdit();
        if (_document.Lines.All(l => l.TimeMs == 0)) return;
        var reset = new TaskDialogButton("Reset all");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "Reset all times?",
            Text = "Every line gets the time 0:00.00. The text of the lines stays.",
            Buttons = { reset, TaskDialogButton.Cancel },
        });
        if (choice != reset) return;
        CancelAlign();
        _document.ResetTimes();
    }

    /// <summary>Stops a running time guess and removes its progress from the status bar. A download goes on.</summary>
    private void CancelAlign()
    {
        if (_alignCts is not { } cts) return;
        _alignCts = null;
        cts.Cancel();
        _status.Clear();
    }

    /// <summary>
    /// Guesses line times in the background. Asks before the model download. The times apply only if the lines did
    /// not change while the guess ran.
    /// </summary>
    private void StartAlign() => _ = StartAlignSafeAsync();

    /// <summary>
    /// Runs <see cref="StartAlignAsync"/> and catches every exception, so the discarded task never faults.
    /// </summary>
    private async Task StartAlignSafeAsync()
    {
        try
        {
            await StartAlignAsync();
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _status.ShowMessage($"Alignment failed: {ex.Message}", "Align again", StartAlign);
        }
    }

    private async Task StartAlignAsync()
    {
        if (_songPath is null || _document.Lines.Count == 0) return;
        if (_downloadCts is not null)
        {
            _status.ShowMessage("The speech model is downloading. Generate the timings when the download is done.");
            return;
        }
        if (_document.Lines.Any(l => l.TimeMs != 0) && !ConfirmReplaceTimes()) return;
        // A running job stops only now, so that a declined question or a running download leaves it as it is.
        if (_alignCts is { } previous)
        {
            _alignCts = null;
            await previous.CancelAsync();
        }
        var cts = new CancellationTokenSource();
        _alignCts = cts;
        var snapshot = _document.Lines.ToArray();
        var song = _songPath;
        try
        {
            if (await PrepareModelAsync(cts, "Alignment needs the speech model.", StartAlign) is not { } store) return;

            _status.ShowProgress(LyricAligner.EXTRACT_STAGE, 0, cts.Cancel);
            var progress = new Progress<(string Stage, double Fraction)>(p =>
            {
                if (_alignCts == cts) _status.ShowProgress(p.Stage, p.Fraction, cts.Cancel);
            });
            var timings = await LyricAligner.AlignAsync(song, [.. snapshot.Select(l => l.Text)],
                new WhisperRecognizer(store.ModelPath, store.Heads), progress, cts.Token);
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

    /// <summary>
    /// Returns the model store, after a download if the model is missing. Returns null if the user declines the
    /// download; the status bar then offers it again. A bad settings file throws, and the caller shows the error.
    /// </summary>
    private async Task<ModelStore?> PrepareModelAsync(CancellationTokenSource cts, string need, Action retry)
    {
        var store = CreateModelStore();
        if (store.Exists) return store;
        if (!AskModelDownload(store.Url.Host))
        {
            _alignCts = null;
            _status.ShowMessage(need, "Download", retry);
            return null;
        }
        _status.ShowProgress("Downloading speech model", 0, cts.Cancel);
        await store.DownloadAsync(new Progress<double>(p =>
        {
            if (_alignCts == cts) _status.ShowProgress("Downloading speech model", p, cts.Cancel);
        }), cts.Token);
        return store;
    }

    /// <summary>
    /// Edit > Whisper > Generate lyrics: hears the song in the background and replaces the lines with the heard
    /// lines and their times. Asks first if the table has lines. It uses the same token as a time guess, so only one
    /// of them runs.
    /// </summary>
    private void StartGenerateLyrics() => _ = StartGenerateLyricsSafeAsync();

    private async Task StartGenerateLyricsSafeAsync()
    {
        try
        {
            await StartGenerateLyricsAsync();
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                _status.ShowMessage($"Lyric generation failed: {ex.Message}", "Try again", StartGenerateLyrics);
        }
    }

    private async Task StartGenerateLyricsAsync()
    {
        if (_songPath is null) return;
        if (_downloadCts is not null)
        {
            _status.ShowMessage("The speech model is downloading. Generate the lyrics when the download is done.");
            return;
        }
        CommitEdit();
        if (_document.Lines.Count > 0 && !ConfirmReplaceLines()) return;
        // A running job stops only now, so that a declined question or a running download leaves it as it is.
        if (_alignCts is { } previous)
        {
            _alignCts = null;
            await previous.CancelAsync();
        }
        var cts = new CancellationTokenSource();
        _alignCts = cts;
        var snapshot = _document.Lines.ToArray();
        var song = _songPath;
        try
        {
            if (await PrepareModelAsync(cts, "Lyric generation needs the speech model.", StartGenerateLyrics)
                is not { } store) return;
            _status.ShowProgress(LyricAligner.EXTRACT_STAGE, 0, cts.Cancel);
            var progress = new Progress<(string Stage, double Fraction)>(p =>
            {
                if (_alignCts == cts) _status.ShowProgress(p.Stage, p.Fraction, cts.Cancel);
            });
            var lines = await LyricAligner.TranscribeAsync(song, new WhisperRecognizer(store.ModelPath, store.Heads), progress,
                cts.Token);
            // Whisper can finish normally after a cancel request; a cancel still wins.
            cts.Token.ThrowIfCancellationRequested();
            if (_alignCts != cts || IsDisposed) return;
            _alignCts = null;
            ApplyGeneratedLines(snapshot, lines);
        }
        catch (OperationCanceledException)
        {
            if (_alignCts != cts || IsDisposed) return;
            _alignCts = null;
            _status.ShowMessage("Lyric generation canceled.", "Try again", StartGenerateLyrics);
        }
        catch (Exception ex)
        {
            if (_alignCts != cts || IsDisposed) return;
            _alignCts = null;
            _status.ShowMessage($"Lyric generation failed: {ex.Message}", "Try again", StartGenerateLyrics);
        }
    }

    /// <summary>
    /// Replaces the lines with the generated lines, if the lines did not change while Whisper ran. The user already
    /// agreed to the replacement before the run started.
    /// </summary>
    private void ApplyGeneratedLines(LyricLine[] snapshot, IReadOnlyList<LyricLine> lines)
    {
        if (_grid.IsCurrentCellInEditMode)
        {
            // Applying now would close the cell that the user types in. The user applies the lines when ready.
            _status.ShowMessage("Generated lyrics are ready.", "Apply lyrics", () => ApplyGeneratedLines(snapshot, lines));
            return;
        }
        // Compare by reference: an edit replaces the line record, even when the text is changed back.
        var unchanged = _document.Lines.Count == snapshot.Length
                        && _document.Lines.Select((l, i) => ReferenceEquals(l, snapshot[i])).All(same => same);
        if (!unchanged)
        {
            _status.ShowMessage("Lyrics changed while Whisper listened. Lines not replaced.", "Try again",
                StartGenerateLyrics);
            return;
        }
        if (lines.Count == 0)
        {
            _status.ShowMessage("Whisper heard no words in this song.");
            return;
        }
        var tags = _document.Tags.ToList();
        _document.Clear();
        foreach (var (k, v) in tags) _document.Tags[k] = v;
        foreach (var line in lines) _document.Add(line.TimeMs, line.Text);
        _pendingSelect = 0;
        _status.ShowMessage($"Generated {lines.Count} lines. Correct the text, then Edit > Whisper > Generate timings "
                            + "can refine the times.");
    }

    /// <summary>
    /// Edit > Reset lyrics from file: replaces the lines with the song's lyrics tag, after a confirmation if the table
    /// has lines. Timed tag text keeps its times; plain text gets 0:00.00.
    /// </summary>
    private void ResetLyricsFromFile()
    {
        if (_songPath is null) return;
        CommitEdit();
        var lyrics = SongTags.ReadLyrics(_songPath);
        if (lyrics is null || LyricText.Lines(lyrics).Count == 0)
        {
            _status.ShowMessage("The song file has no lyrics tag.");
            return;
        }
        if (LyricText.HasTimestamps(lyrics))
        {
            if (_document.Lines.Count > 0 && !ConfirmReplaceLines()) return;
            CancelAlign();
            ApplyImported(LrcFormat.Parse(lyrics), replaceAsked: true);
            return;
        }
        if (_document.Lines.Count > 0 && !ConfirmReplaceLines()) return;
        FillLines(LyricText.Lines(lyrics));
        _status.ShowMessage("Lines loaded from the lyrics tag. Edit > Whisper > Generate timings guesses their times.");
    }

    /// <summary>
    /// Edit > Clear lyrics: deletes every line after a confirmation. Tags stay. A running time guess or lyric
    /// generation stops, because its result would refer to the deleted lines.
    /// </summary>
    private void ClearLyrics()
    {
        CommitEdit();
        if (_document.Lines.Count == 0) return;
        var clear = new TaskDialogButton("Clear");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "Delete all lines?",
            Text = $"All {_document.Lines.Count} lines and their times are deleted.",
            Buttons = { clear, TaskDialogButton.Cancel },
        });
        if (choice != clear) return;
        FillLines([]);
    }

    // ---- Vocal preview ----

    /// <summary>
    /// Starts the vocal extraction for a song in the background, without status text. A running extraction for
    /// another song stops. When the extraction ends, an open splash closes by itself.
    /// </summary>
    private void StartVocalExtraction(string song)
    {
        _vocalsCts?.Cancel();
        var cts = new CancellationTokenSource();
        _vocalsCts = cts;
        _vocalsProgress = 0;
        _vocalsError = null;
        var progress = new Progress<double>(p =>
        {
            if (_vocalsCts != cts) return;
            _vocalsProgress = p;
            _vocalsSplash?.SetProgress(p);
        });
        _ = ExtractVocalsAsync(song, cts, progress);
    }

    private async Task ExtractVocalsAsync(string song, CancellationTokenSource cts, IProgress<double> progress)
    {
        try
        {
            var (samples, peaks) = await Task.Run(() =>
            {
                using var reader = AudioReader.Open(song);
                var vocals = VocalExtractor.Extract(reader.Samples, progress, cts.Token, reader.TotalFrames);
                return (vocals, VocalPeaks(vocals));
            }, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (_vocalsCts != cts || IsDisposed) return;
            _vocalSamples = samples;
            _vocalPeaks = peaks;
        }
        catch (OperationCanceledException)
        {
            // A new song or Dispose canceled it. Each of them already cleaned up.
            return;
        }
        catch (Exception ex)
        {
            if (_vocalsCts != cts || IsDisposed) return;
            _vocalsError = ex.Message;
        }
        _vocalsCts = null;
        _vocalsSplash?.Finish();
    }

    /// <summary>
    /// The Vocals toggle plays the extracted vocals in place of the song. If the extraction still runs, a modal splash
    /// shows its progress until it ends. If the extraction failed, it starts again. Off goes back to the song at the
    /// same position.
    /// </summary>
    private void OnVocalsToggled()
    {
        if (!_vocalsCheck.Checked)
        {
            if (_playback.PlaysVocals) _playback.UseVocals(null);
            ShowPeaks();
            return;
        }
        if (_vocalSamples is { } samples)
        {
            PlayVocals(samples);
            return;
        }
        if (_songPath is not { } song)
        {
            _vocalsCheck.Checked = false;
            return;
        }
        if (_vocalsCts is null) StartVocalExtraction(song);
        // The splash opens after the click on the toolbar ends.
        BeginInvoke(ShowVocalsSplash);
    }

    private void ShowVocalsSplash()
    {
        if (IsDisposed || !_vocalsCheck.Checked || _vocalsSplash is not null) return;
        if (_vocalsCts is not null)
        {
            using var splash = new ProgressSplash(APP_NAME, $"{LyricAligner.EXTRACT_STAGE}...");
            splash.SetProgress(_vocalsProgress);
            // The extraction can end before the window shows. Then it closes at once.
            // The handler uses the sender, not the local, so that no closure holds the disposed window.
            splash.Shown += (sender, _) =>
            {
                if (_vocalsCts is null && sender is ProgressSplash shown) shown.Finish();
            };
            _vocalsSplash = splash;
            try
            {
                splash.ShowDialog(this);
            }
            finally
            {
                _vocalsSplash = null;
            }
        }
        if (IsDisposed) return;
        if (_vocalSamples is { } samples && _vocalsCheck.Checked)
        {
            PlayVocals(samples);
            return;
        }
        _vocalsCheck.Checked = false;
        if (_vocalsCts is null && _vocalsError is { } error) _status.ShowMessage($"Vocal extraction failed: {error}");
    }

    private void PlayVocals(float[] samples)
    {
        if (_playback.UseVocals(PcmMemoryStream.FromMono(samples, VocalExtractor.OUTPUT_RATE)))
        {
            ShowPeaks();
            return;
        }
        _vocalsCheck.Checked = false;
        _status.ShowMessage("Cannot play the extracted vocals.");
    }

    /// <summary>Shows the vocal waveform while the vocals play, and the song waveform otherwise.</summary>
    private void ShowPeaks() => _waveform.Peaks = _playback.PlaysVocals ? _vocalPeaks ?? _songPeaks : _songPeaks;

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

    private static ModelStore CreateModelStore() =>
        new(ModelStore.DefaultDirectory, HTTP, AppSettings.Load(AppSettings.DefaultPath));

    // ---- Tools > Whisper ----

    /// <summary>Tools > Whisper > Download model: downloads the model, or again after a question.</summary>
    private void DownloadModel() => _ = DownloadModelSafeAsync();

    private async Task DownloadModelSafeAsync()
    {
        try
        {
            var store = CreateModelStore();
            if (store.Exists ? !ConfirmModelRedownload() : !AskModelDownload(store.Url.Host)) return;
            await RunModelDownloadAsync(store);
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _status.ShowMessage($"Model download failed: {ex.Message}", "Try again", DownloadModel);
        }
    }

    /// <summary>
    /// Downloads the model with progress and Cancel in the status bar. A running time guess or download stops first,
    /// so that only one of them uses the model file.
    /// </summary>
    private async Task RunModelDownloadAsync(ModelStore store)
    {
        if (_alignCts is { } align)
        {
            _alignCts = null;
            await align.CancelAsync();
        }
        if (_downloadCts is { } previous)
        {
            _downloadCts = null;
            await previous.CancelAsync();
        }
        var cts = new CancellationTokenSource();
        _downloadCts = cts;
        try
        {
            _status.ShowProgress("Downloading speech model", 0, cts.Cancel);
            await store.DownloadAsync(new Progress<double>(p =>
            {
                if (_downloadCts == cts) _status.ShowProgress("Downloading speech model", p, cts.Cancel);
            }), cts.Token);
            if (_downloadCts != cts || IsDisposed) return;
            _downloadCts = null;
            _status.ShowMessage("Speech model downloaded.");
        }
        catch (OperationCanceledException)
        {
            if (_downloadCts != cts || IsDisposed) return;
            _downloadCts = null;
            _status.ShowMessage("Model download canceled.", "Download", DownloadModel);
        }
        catch (Exception ex)
        {
            if (_downloadCts != cts || IsDisposed) return;
            _downloadCts = null;
            _status.ShowMessage($"Model download failed: {ex.Message}", "Try again", DownloadModel);
        }
    }

    /// <summary>Tools > Whisper > Check for updates: compares the installed model with the server copy.</summary>
    private void CheckModelUpdate() => _ = CheckModelUpdateSafeAsync();

    private async Task CheckModelUpdateSafeAsync()
    {
        try
        {
            var store = CreateModelStore();
            _status.ShowMessage("Checking for a newer speech model...");
            var result = await store.CheckForUpdateAsync(CancellationToken.None);
            if (IsDisposed) return;
            switch (result)
            {
                case ModelUpdate.NotInstalled:
                    _status.ShowMessage("The speech model is not installed.", "Download", DownloadModel);
                    break;
                case ModelUpdate.UpToDate:
                    _status.ShowMessage("The speech model is up to date.");
                    break;
                case ModelUpdate.Unknown:
                    _status.ShowMessage("The server gives no version information for the speech model.");
                    break;
                case ModelUpdate.UpdateAvailable:
                    if (AskModelUpdate(store.Url.Host)) await RunModelDownloadAsync(store);
                    else _status.ShowMessage("A newer speech model is available.", "Download", DownloadModel);
                    break;
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed) _status.ShowMessage($"Update check failed: {ex.Message}", "Try again", CheckModelUpdate);
        }
    }

    private bool ConfirmModelRedownload()
    {
        var download = new TaskDialogButton("Download again");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "Download the speech model again?",
            Text = $"The speech model is installed. A new download (about {ModelStore.APPROX_BYTES / 1_000_000} MB) "
                   + "replaces it.",
            Buttons = { download, TaskDialogButton.Cancel },
        });
        return choice == download;
    }

    private bool AskModelUpdate(string host)
    {
        var download = new TaskDialogButton("Download");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "A newer speech model is available.",
            Text = $"Download it (about {ModelStore.APPROX_BYTES / 1_000_000} MB) from {host}? It replaces the "
                   + "installed model.",
            Buttons = { download, TaskDialogButton.Cancel },
        });
        return choice == download;
    }

    private bool AskModelDownload(string host)
    {
        var download = new TaskDialogButton("Download");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "Download the speech model?",
            Text = $"Lyric alignment needs the Whisper speech model (about {ModelStore.APPROX_BYTES / 1_000_000} MB) "
                   + $"from {host}. It is stored on this computer and downloaded only once.",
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
        if (!unchanged)
        {
            _status.ShowMessage("Lyrics changed while aligning. Times not applied.", "Align again", StartAlign);
            return;
        }
        var added = _document.ApplyAlignment(snapshot, timings);
        _pendingSelect = 0;
        var matched = timings.Count(t => t.Matched);
        var copies = added > 0 ? $" Added {added} repeated lines." : "";
        _status.ShowMessage($"Times guessed for {matched} of {timings.Count} lines.{copies} Check each line.");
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
        // Windows shutdown and other closes that the user did not start in this window get no playback question.
        var warn = e.CloseReason == CloseReason.UserClosing;
        if (warn && !ConfirmStopPlayback($"Closing {APP_NAME} stops playback.") || !ConfirmDiscard()) e.Cancel = true;
        base.OnFormClosing(e);
    }

    /// <summary>
    /// Asks before an action that stops playback. Open song and Open project ask before the file picker.
    /// "Stop playback" pauses playback. Returns true if nothing plays, if the user turned the question off for this
    /// run of the app, or if the user goes on.
    /// </summary>
    private bool ConfirmStopPlayback(string action)
    {
        if (!_playback.IsPlaying || _skipStopWarning) return true;
        var stop = new TaskDialogButton("Stop playback");
        var page = new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = "Stop playback?",
            Text = action,
            Icon = TaskDialogIcon.Warning,
            Buttons = { stop, TaskDialogButton.Cancel },
            DefaultButton = stop,
            Verification = new TaskDialogVerificationCheckBox($"Do not warn again until {APP_NAME} closes"),
        };
        if (TaskDialog.ShowDialog(this, page) != stop) return false;
        if (page.Verification.Checked) _skipStopWarning = true;
        // Playback pauses at once, so that it does not go on behind a file picker or the save prompt. If the user
        // then cancels the picker or the prompt, the song stays paused at the same position.
        _playback.Pause();
        UpdatePlayButton();
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _peakCts?.Cancel();
            _beatCts?.Cancel();
            _alignCts?.Cancel();
            _downloadCts?.Cancel();
            _vocalsCts?.Cancel();
            _rowMenu.Dispose();
            _tick.Dispose();
            _playback.Dispose();
        }
        base.Dispose(disposing);
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, APP_NAME, MessageBoxButtons.OK, MessageBoxIcon.Error);
}
