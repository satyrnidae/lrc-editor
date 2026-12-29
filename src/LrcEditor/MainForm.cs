// Main window: File, Edit and Tools menus (Edit > Whisper, Tools > Whisper), edit toolbar (add, delete, beat grid
// controls), lyric table, waveform pane, transport toolbar, alignment status bar.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LrcEditor.Core;

namespace LrcEditor;

public sealed class MainForm : Form
{
    private const string APP_NAME = AppInfo.NAME;
    private const string SONG_FILTER = "Audio files|*.mp3;*.flac;*.m4a;*.ogg;*.wav;*.opus;*.aac;*.wma;*.aif;*.aiff;*.ape;*.wv;*.tta|All files|*.*";
    private const string PROJECT_FILTER = "Lyric project|*.lyricproj";
    private const string WAV_FILTER = "WAV audio|*.wav";
    private const string LRC_FILTER = "LRC lyrics|*.lrc";
    private const string WORD_LRC_FILTER = "Enhanced LRC lyrics|*.elrc|" + LRC_FILTER;
    private const string LRC_IMPORT_FILTER = "LRC lyrics|*.lrc;*.elrc";
    private const double SIXTY_FOURTH_BEATS = 0.0625;
    private const double THIRTY_SECOND_BEATS = 0.125;
    private const double SIXTEENTH_BEATS = 0.25;
    private const double EIGHTH_BEATS = 0.5;
    private const double QUARTER_NOTE_BEATS = 1;
    private const long PEAKS_PER_SECOND = 200;
    // The change of the volume, in percent, for one key press.
    private const int VOLUME_STEP = 5;
    private const int DEFAULT_WIDTH = 1100;
    private const int DEFAULT_HEIGHT = 650;
    private const string TAG_TITLE = "Save lyrics to song tags";
    private static readonly KeyChord ESCAPE = KeyChord.Parse("Esc")!;
    private static readonly KeyChord SPACE = KeyChord.Parse("Space")!;
    private const int UNDO_STEPS = 200;
    // BPM changes with shorter pauses than this become one undo step.
    private const int TEMPO_EDIT_PAUSE_MS = 2000;

    // The waveform row starts at its smallest height. The grip next to it adds height, and the table keeps at least
    // MIN_TABLE_HEIGHT.
    private const int MIN_WAVEFORM_ROW_HEIGHT = 84;
    private const int GRIP_HEIGHT = 8;
    private const int MIN_TABLE_HEIGHT = 80;
    // Auto, the first entry of the Grid list.
    private const int DEFAULT_DIVISION_INDEX = 0;

    private readonly LyricDocument _document = new();

    // Undo steps of the lines, the tags and the beat grid. All document changes of one UI message become one step.
    private readonly UndoHistory<EditState> _history;
    private long _lastTempoEditMs;
    private int _tempoEditRun;
    private bool _undoQueued;

    // The decoder that the times fit. Null for an older project whose song cannot be compared.
    private SongDecoder? _timesDecoder;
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

    // Save writes a version 2 project with the song file, the vocals or the karaoke version in it while these are
    // checked.
    private readonly ToolStripMenuItem _embedSongMenuItem = new("Embed so&ng") { CheckOnClick = true };
    private readonly ToolStripMenuItem _embedVocalsMenuItem = new("Embed &vocals") { CheckOnClick = true };
    private readonly ToolStripMenuItem _embedKaraokeMenuItem = new("Embed &karaoke") { CheckOnClick = true };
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
    private PanelLayout _panels = null!;
    private ToolbarDocker _toolbarDocker = null!;

    // View > Toggle karaoke. It has no toolbar button.
    private ToolStripMenuItem _karaokeItem = null!;

    // The items of the File menu that depend on the song or the lines.
    private ToolStripMenuItem _exportWordsMenuItem = null!;
    private ToolStripMenuItem _exportUnsyncedMenuItem = null!;
    private ToolStripMenuItem _exportKaraokeMenuItem = null!;
    private ToolStripMenuItem _exportVocalsMenuItem = null!;
    private ToolStripMenuItem _tagSyncedMenuItem = null!;
    private ToolStripMenuItem _tagUnsyncedMenuItem = null!;

    // Sets the state of the Edit menu items. It runs when the menu opens and before a key runs one of the items.
    private Action _refreshEditMenu = () => { };

    // The previews of the open song, kept so that each one is made only once per song. The vocals start with the song.
    // The karaoke version is made only on request.
    private readonly PreviewJob<VocalTrack> _vocals = new($"{LyricAligner.EXTRACT_STAGE}...", ExtractVocals);
    private readonly PreviewJob<KaraokeTrack> _karaoke = new("Removing the vocals...", ExtractKaraoke);

    // The waveform of the song. During a preview, the waveform pane shows _previewPeaks in its place.
    private PeakData? _songPeaks;
    private PeakData? _previewPeaks;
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
    private readonly ContextMenuStrip _waveformMenu = new();
    // The line of the last right-click, until the row menu opens.
    private LyricLine? _rightClickedLine;
    private readonly ToolStripMenuItem _insertBeforeMenuItem = new("Insert line before");
    private readonly ToolStripMenuItem _insertAfterMenuItem = new("Insert line after");
    private readonly ToolStripMenuItem _snapMenuItem = new("Snap to grid");
    private readonly ToolStripMenuItem _movePlayheadMenuItem = new("Move playhead here");
    private readonly ToolStripMenuItem _setWordsMenuItem = new("Set word timings...");
    private readonly ToolStripMenuItem _clearWordsMenuItem = new("Clear word timings");
    private readonly ToolStripMenuItem _copyWordsMenuItem = new("Copy word timings");
    private readonly ToolStripMenuItem _pasteWordsMenuItem = new("Paste word timings");
    private readonly ToolStripMenuItem _playheadMenuItem = new("Snap to playhead");
    private readonly ToolStripMenuItem _duplicateMenuItem = new("Duplicate to playhead");
    private readonly ToolStripMenuItem _clearTimingMenuItem = new("Clear timing");

    // The time offsets of a group of lines from its first line, through the system clipboard.
    private readonly ToolStripMenuItem _copyOffsetsMenuItem = new("Copy offsets");
    private readonly ToolStripMenuItem _pasteOffsetsMenuItem = new("Paste offsets");
    private readonly ToolStripMenuItem _deleteMenuItem = new("Delete");

    // The commands behind the actions of KeyAction.All, by action id, and the menu items that show their keys.
    private readonly Dictionary<string, KeyCommand> _commands = [];
    private readonly List<(string Id, ToolStripMenuItem Item)> _keyLabels = [];
    // True while a command writes the tags of the song file.
    private bool _savesTags;
    private readonly ToolSlider _volumeSlider = new()
    {
        Minimum = 0, Maximum = 100, Value = 100, Height = 22, RoundThumb = true,
        ValueText = value => $"{value}%",
    };
    private readonly ToolSlider _metronomeSlider = new()
    {
        Minimum = 0, Maximum = 100, Value = MetronomeClicks.NORMAL_VOLUME, Height = 22, RoundThumb = true,
        ValueText = value => $"{value}%",
    };
    private readonly ToolSlider _speedSlider = new()
    {
        Minimum = 0, Maximum = PlaybackSpeed.Steps.Count - 1, Value = PlaybackSpeed.NORMAL_INDEX, Height = 22,
        ShowStops = true,
    };

    // True while the app sets the speed itself. The project is then not changed.
    private bool _updatingSpeed;
    private Keybinds _keybinds = Keybinds.Load(Keybinds.DefaultPath);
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
    private Font? _lockedFont;
    private CancellationTokenSource? _peakCts;
    private TempoMap? _beatGrid;

    /// <summary>The Set word timings window while it is open.</summary>
    private WordTimingDialog? _wordWindow;

    /// <summary>Index of the tempo section whose BPM the field shows.</summary>
    private int _shownSection;
    private bool _projectGridLoaded;
    private bool _updatingGridControls;
    private CancellationTokenSource? _beatCts;
    private readonly GridStepper _stepper = new();
    private readonly GridStepper _lineStepper = new();
    private CancellationTokenSource? _alignCts;
    private CancellationTokenSource? _lyricsCts;

    // A Tools > Whisper download has its own token, so that line edits and a new song, which stop a time guess, do
    // not stop the download.
    private CancellationTokenSource? _downloadCts;

    // One client for the model download, as HttpClient is meant to be reused.
    private static readonly HttpClient HTTP = new();

    public MainForm(string? startupSong = null)
    {
        Text = APP_NAME;
        MinimumSize = new Size(600, 400);
        Size = new Size(_preferences.WindowWidth ?? DEFAULT_WIDTH, _preferences.WindowHeight ?? DEFAULT_HEIGHT);
        _history = new UndoHistory<EditState>(CurrentState(), UNDO_STEPS, (a, b) => a.SameAs(b));

        BuildLayout();

        _document.Changed += OnDocumentChanged;
        _playback.PlaybackEnded += UpdatePlayButton;
        _waveform.SeekRequested += ms => _playback.Seek(SnapIfOn(ms));
        _waveform.JogRequested += _playback.Jog;
        _waveform.JogEnded += _playback.EndJog;
        BuildWaveformMenu();
        ShowKeysInMenus();
        LoadSettings();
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
        AddCommand(file, "file.openSong", "Open &song...", OpenSongDialog);
        AddCommand(file, "file.openProject", "Open &project...", OpenProjectDialog);
        _recentMenuItem.DropDown.ShowItemToolTips = true;
        file.DropDownItems.Add(_recentMenuItem);
        file.DropDownOpening += (_, _) => BuildRecentMenu();
        BuildRecentMenu();
        _commands["file.openRecent"] = new KeyCommand(() => _recentMenuItem.Enabled, () =>
        {
            file.ShowDropDown();
            _recentMenuItem.Select();
            _recentMenuItem.ShowDropDown();
        });
        _closeSongMenuItem.Enabled = false;
        _closeSongMenuItem.Click += (_, _) => CloseSong();
        file.DropDownItems.Add(_closeSongMenuItem);
        Register("file.closeSong", _closeSongMenuItem);
        file.DropDownItems.Add(new ToolStripSeparator());
        AddCommand(file, "file.save", "&Save", () => Save(false));
        AddCommand(file, "file.saveAs", "Save &as...", () => Save(true));
        _embedSongMenuItem.Enabled = false;
        _embedSongMenuItem.Click += (_, _) => SetDirty();
        _embedVocalsMenuItem.Enabled = false;
        _embedVocalsMenuItem.Click += (_, _) => SetDirty();
        _embedKaraokeMenuItem.Enabled = false;
        _embedKaraokeMenuItem.Click += (_, _) => OnEmbedKaraoke();
        file.DropDownItems.Add(_embedSongMenuItem);
        file.DropDownItems.Add(_embedVocalsMenuItem);
        file.DropDownItems.Add(_embedKaraokeMenuItem);
        Register("file.embedSong", _embedSongMenuItem);
        Register("file.embedVocals", _embedVocalsMenuItem);
        Register("file.embedKaraoke", _embedKaraokeMenuItem);
        file.DropDownItems.Add(new ToolStripSeparator());
        AddCommand(file, "file.importLrc", "&Import .lrc...", ImportLrc);
        AddCommand(file, "file.exportLrc", "&Export .lrc...", () => ExportLrc(false));
        _exportWordsMenuItem = AddCommand(file, "file.exportLrcWords", "Export en&hanced .lrc...", () => ExportLrc(true),
            RefreshFileMenu);
        _exportUnsyncedMenuItem = AddCommand(file, "file.exportUnsynced", "Export &unsynced lyrics...", ExportUnsyncedLyrics,
            RefreshFileMenu);
        file.DropDownItems.Add(new ToolStripSeparator());
        _exportKaraokeMenuItem = AddCommand(file, "file.exportKaraoke", "Export karao&ke...",
            () => ExportAudio("karaoke", _karaoke, t => t.Audio), RefreshFileMenu);
        _exportVocalsMenuItem = AddCommand(file, "file.exportVocals", "Export voca&ls...",
            () => ExportAudio("vocals", _vocals, t => PcmMemoryStream.FromMono(t.Samples, VocalExtractor.OUTPUT_RATE)),
            RefreshFileMenu);
        file.DropDownItems.Add(new ToolStripSeparator());
        _tagSyncedMenuItem = AddCommand(file, "file.tagSynced", "Save s&ynced lyrics to song tags...",
            () => SaveLyricsToTags(LyricTagKind.Synced), RefreshFileMenu);
        _tagUnsyncedMenuItem = AddCommand(file, "file.tagUnsynced", "Save unsynced lyrics to song &tags...",
            () => SaveLyricsToTags(LyricTagKind.Unsynced), RefreshFileMenu);
        file.DropDownOpening += (_, _) => RefreshFileMenu();
        file.DropDownItems.Add(new ToolStripSeparator());
        AddCommand(file, "file.exit", "E&xit", Close);
        menu.Items.Add(file);
        var edit = new ToolStripMenuItem("&Edit");
        var undo = AddCommand(edit, "edit.undo", "&Undo", Undo, RefreshEditMenu);
        var redo = AddCommand(edit, "edit.redo", "&Redo", Redo, RefreshEditMenu);
        edit.DropDownItems.Add(new ToolStripSeparator());
        AddCommand(edit, "edit.addLine", "Add line at play&head", AddLine);
        var deleteLine = AddCommand(edit, "edit.deleteLine", "Delete li&ne", DeleteLines, RefreshEditMenu);
        var selectAll = AddCommand(edit, "edit.selectAll", "Select &all", SelectAllLines, RefreshEditMenu);
        var firstLine = AddCommand(edit, "edit.firstLine", "Go to &first line", () => GoToLine(last: false),
            RefreshEditMenu);
        var lastLine = AddCommand(edit, "edit.lastLine", "Go to las&t line", () => GoToLine(last: true),
            RefreshEditMenu);
        var deselect = AddCommand(edit, "edit.deselect", "&Deselect", ClearGridSelection, RefreshEditMenu);
        var duplicateSelection = AddCommand(edit, "edit.duplicate", "Duplicate s&election", DuplicateToPlayhead,
            RefreshEditMenu);
        var copySelection = AddCommand(edit, "edit.copy", "C&opy selection", CopyLines, RefreshEditMenu);
        var pasteAtPlayhead = AddCommand(edit, "edit.paste", "&Paste at playhead", PasteLinesAtPlayhead,
            RefreshEditMenu);
        edit.DropDownItems.Add(new ToolStripSeparator());
        _quantizeMenuItem.Click += (_, _) => Quantize();
        _quantizeMenuItem.Enabled = false;
        _lyricsMenuItem.Click += (_, _) => ShowLyricsDialog();
        _lyricsMenuItem.Enabled = false;
        edit.DropDownItems.Add(_quantizeMenuItem);
        Register("edit.quantize", _quantizeMenuItem);
        edit.DropDownItems.Add(BuildTempoMenu());
        edit.DropDownItems.Add(_lyricsMenuItem);
        Register("edit.unsyncedLyrics", _lyricsMenuItem);
        edit.DropDownItems.Add(new ToolStripSeparator());
        var resetLyrics = AddCommand(edit, "edit.resetLyrics", "Reset &lyrics from file", ResetLyricsFromFile,
            RefreshEditMenu);
        var clearLyrics = AddCommand(edit, "edit.clearLyrics", "&Clear lyrics", ClearLyrics, RefreshEditMenu);
        var whisperEdit = new ToolStripMenuItem("&Whisper");
        var generateLyrics = AddCommand(whisperEdit, "edit.generateLyrics", "Generate &lyrics", StartGenerateLyrics,
            RefreshEditMenu);
        var generateTimings = AddCommand(whisperEdit, "edit.generateTimings", "Generate &timings", StartAlign,
            RefreshEditMenu);
        edit.DropDownItems.Add(whisperEdit);
        var resetTiming = AddCommand(edit, "edit.resetTiming", "Reset line &timing", ResetAllTimes, RefreshEditMenu);
        _refreshEditMenu = () =>
        {
            RecordUndoNow();
            undo.Enabled = _history.CanUndo;
            redo.Enabled = _history.CanRedo;
            var selected = SelectedRows().Count;
            deleteLine.Enabled = selected > 0;
            selectAll.Enabled = _document.Lines.Count > 0;
            firstLine.Enabled = selectAll.Enabled;
            lastLine.Enabled = selectAll.Enabled;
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
        edit.DropDownOpening += (_, _) => RefreshEditMenu();
        menu.Items.Add(edit);
        menu.Items.Add(BuildPlaybackMenu());
        menu.Items.Add(BuildViewMenu());
        var tools = new ToolStripMenuItem("&Tools");
        var whisper = new ToolStripMenuItem("&Whisper");
        AddCommand(whisper, "tools.downloadModel", "&Download model", DownloadModel);
        AddCommand(whisper, "tools.checkUpdates", "Check for &updates", CheckModelUpdate);
        tools.DropDownItems.Add(whisper);
        AddCommand(tools, "tools.findLyrics", "Find lyr&ics online...", FindLyricsOnline);
        tools.DropDownItems.Add(new ToolStripSeparator());
        AddCommand(tools, "tools.options", "&Options...", ShowOptions);
        menu.Items.Add(tools);
        MainMenuStrip = menu;
        AltKeyRelease.HideUnderlinesAfterUse(this, menu);

        // Line, grid, tempo and metronome commands. Items that do not fit the window width go to the overflow menu.
        var toolbar = new DockToolStrip
        {
            Margin = Padding.Empty, ShowItemToolTips = false,
        };
        toolbar.Items.Add(MakeToolButton("Add line at playhead", AddLine));
        _deleteLineButton.Click += (_, _) => DeleteLines();
        toolbar.Items.Add(_deleteLineButton);
        toolbar.Items.Add(new ToolStripSeparator());
        _snapCheck.Text = "Toggle snapping";
        _snapCheck.CheckOnClick = true;
        _snapCheck.Checked = _preferences.Snap;
        _snapCheck.CheckedChanged += (_, _) => SavePreferences();
        toolbar.Items.Add(_snapCheck);
        toolbar.Items.Add(new ToolStripLabel("Grid"));
        _divisionCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _divisionCombo.AutoSize = false;
        _divisionCombo.Width = 80;
        // Auto, then note values for a quarter-note beat in the order of GridSettings.DIVISIONS. The waveform draws
        // lines at the chosen value, and Snap uses it. Auto follows the waveform zoom.
        _divisionCombo.Items.AddRange("Auto", "1/4", "1/8", "1/16", "1/32", "1/64", "1/128");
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
        _bpmInput.DecimalPlaces = 2;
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
        AddSignatureInput(toolbar, _beatsInput, TimeSignature.DEFAULT.Beats, TimeSignature.MAX_BEATS, 48);
        toolbar.Items.Add(new ToolStripLabel("/") { Margin = Padding.Empty });
        AddSignatureInput(toolbar, _unitInput, TimeSignature.DEFAULT.Unit, TimeSignature.MAX_UNIT, 40);
        _beatHereButton.Text = "Beat 1 here";
        _beatHereButton.Click += (_, _) => SetBeatOneHere();
        toolbar.Items.Add(_beatHereButton);
        toolbar.Items.Add(new ToolStripSeparator());
        _metronomeCheck.Text = "Metronome";
        _metronomeCheck.CheckOnClick = true;
        _metronomeCheck.CheckedChanged += (_, _) => _playback.MetronomeOn = _metronomeCheck.Checked;
        toolbar.Items.Add(_metronomeCheck);
        var clicks = _metronomeSlider;
        _commands["toolbar.metronomeUp"] = new KeyCommand(() => true, () => clicks.Value += VOLUME_STEP);
        _commands["toolbar.metronomeDown"] = new KeyCommand(() => true, () => clicks.Value -= VOLUME_STEP);
        clicks.ValueChanged += (_, _) => _playback.MetronomeGain = MetronomeClicks.Gain(clicks.Value);
        clicks.Value = _preferences.MetronomeVolume ?? MetronomeClicks.NORMAL_VOLUME;
        toolbar.Items.Add(new ToolStripControlHost(clicks) { AutoSize = false, Width = 80 });
        RegisterToolbar();

        ConfigureGrid();

        // Seek, play and volume controls. Items that do not fit go to the overflow menu.
        // AllowClickThrough: the first click on the transport runs, also while another window is active.
        var transport = new DockToolStrip
        {
            AllowClickThrough = true,
            Dock = DockStyle.Fill, Padding = new Padding(4, 2, 4, 2), ShowItemToolTips = false,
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
        var volume = _volumeSlider;
        _commands["toolbar.volumeUp"] = new KeyCommand(() => true, () => volume.Value += VOLUME_STEP);
        _commands["toolbar.volumeDown"] = new KeyCommand(() => true, () => volume.Value -= VOLUME_STEP);
        volume.ValueChanged += (_, _) => _playback.Volume = volume.Value / 100f;
        volume.Value = _preferences.Volume ?? volume.Maximum;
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

        _panels = new PanelLayout(_grid, _waveform, transport, GRIP_HEIGHT, MIN_WAVEFORM_ROW_HEIGHT, MIN_TABLE_HEIGHT);
        _panels.HeightGrip.HeightDragged += height => SaveWaveformHeight(height);
        _panels.OrderDropped += SetPanelOrder;
        _panels.Arrange(PanelOrder.OrDefault(_preferences.Panels));
        // The limits of the height depend on the window size, which is final at Load. A window that is too low for the
        // saved height does not change the saved value.
        Load += (_, _) =>
        {
            RestoreWindow();
            if (_preferences.WaveformHeight is { } height) _panels.HeightGrip.SetHeight(height);
        };

        // Docking takes the last added control first: the status bar, the menu, then the toolbar and the layout.
        Controls.Add(_panels);
        Controls.Add(menu);
        Controls.Add(_status);
        _toolbarDocker = new ToolbarDocker(this, toolbar, _panels);
        _toolbarDocker.Dropped += SetToolbarDock;
        _toolbarDocker.MoveTo(_preferences.ToolbarDock);
        UpdateGridControls();
    }

    /// <summary>Adds one number field of the time signature, from TimeSignature.MIN to max.</summary>
    private void AddSignatureInput(ToolStrip toolbar, StrictNumericUpDown input, int value, int max, int width)
    {
        input.Minimum = TimeSignature.MIN;
        input.Maximum = max;
        input.Value = value;
        input.Width = width;
        input.ValueChanged += (_, _) => OnSignatureChanged();
        toolbar.Items.Add(new ToolStripControlHost(input) { AutoSize = false, Width = width });
    }

    private void RefreshEditMenu() => _refreshEditMenu();

    private void RefreshFileMenu()
    {
        _exportWordsMenuItem.Enabled = _document.Lines.Any(l => l.Words is not null);
        _exportUnsyncedMenuItem.Enabled = _document.Lines.Count > 0;
        _exportKaraokeMenuItem.Enabled = _exportVocalsMenuItem.Enabled = _songPath is not null;
        _tagUnsyncedMenuItem.Enabled = _songPath is not null && _document.Lines.Count > 0;
        _tagSyncedMenuItem.Enabled = _songPath is not null && _document.Lines.Any(l => l.TimeMs != 0);
    }

    /// <summary>
    /// View: the layout and the two previews. Toggle vocals is the same as the toolbar button and follows its state.
    /// The mnemonic of the menu is not V, because Alt+V is the key of the toggle.
    /// </summary>
    private ToolStripMenuItem BuildViewMenu()
    {
        var view = new ToolStripMenuItem("Vie&w");
        AddCommand(view, "view.resetLayout", "Reset &Layout", () =>
        {
            ResetWindowSize();
            _panels.HeightGrip.ResetHeight();
            SaveWaveformHeight(null);
            SetPanelOrder(PanelOrder.DEFAULT);
            SetToolbarDock(ToolbarDock.Top);
        });
        var position = new ToolStripMenuItem("&Toolbar position");
        AddDock("view.toolbarTop", "&Top", ToolbarDock.Top);
        AddDock("view.toolbarBelowTable", "Below the ta&ble", ToolbarDock.BelowTable);
        AddDock("view.toolbarBelowTransport", "Below the t&ransport", ToolbarDock.BelowTransport);
        AddDock("view.toolbarLeft", "&Left", ToolbarDock.Left);
        AddDock("view.toolbarRight", "Ri&ght", ToolbarDock.Right);
        view.DropDownItems.Add(position);
        var table = new ToolStripMenuItem("Ta&ble position");
        AddPlace(table, LayoutPanel.Table, "view.tableTop", "&Top", 0);
        AddPlace(table, LayoutPanel.Table, "view.tableMiddle", "Between the &waveform and the transport", 1);
        AddPlace(table, LayoutPanel.Table, "view.tableBottom", "&Bottom", 2);
        view.DropDownItems.Add(table);
        var waveform = new ToolStripMenuItem("&Waveform position");
        AddSide("view.waveformAbove", "&Above the table", true);
        AddSide("view.waveformBelow", "&Below the table", false);
        view.DropDownItems.Add(waveform);
        var transport = new ToolStripMenuItem("T&ransport position");
        AddPlace(transport, LayoutPanel.Transport, "view.transportTop", "&Top", 0);
        AddPlace(transport, LayoutPanel.Transport, "view.transportMiddle", "Between the table and the &waveform",
            1);
        AddPlace(transport, LayoutPanel.Transport, "view.transportBottom", "&Bottom", 2);
        view.DropDownItems.Add(transport);
        var vocals = AddCommand(view, "view.vocals", "Toggle &vocals",
            () => _vocalsCheck.Checked = !_vocalsCheck.Checked);
        vocals.Enabled = false;
        // The key says why nothing happens while no song is open.
        _commands["view.vocals"] = new KeyCommand(() => true, () =>
        {
            if (vocals.Enabled) vocals.PerformClick();
            else _status.ShowMessage("No vocals to switch to.");
        });
        _vocalsCheck.EnabledChanged += (_, _) => vocals.Enabled = _vocalsCheck.Enabled;
        _vocalsCheck.CheckedChanged += (_, _) => vocals.Checked = _vocalsCheck.Checked;
        _karaokeItem = AddCommand(view, "view.karaoke", "Toggle &karaoke",
            () => _karaokeItem.Checked = !_karaokeItem.Checked);
        _karaokeItem.Enabled = false;
        _karaokeItem.CheckedChanged += (_, _) => OnKaraokeToggled();
        _karaoke.Ended += OnKaraokeEnded;
        _commands["view.karaoke"] = new KeyCommand(() => true, () =>
        {
            if (_karaokeItem.Enabled) _karaokeItem.PerformClick();
            else _status.ShowMessage("No karaoke to switch to.");
        });
        return view;

        void AddDock(string id, string text, ToolbarDock dock)
        {
            var item = AddCommand(position, id, text, () => SetToolbarDock(dock));
            position.DropDownOpening += (_, _) => item.Checked = _toolbarDocker.Dock == dock;
        }

        void AddSide(string id, string text, bool above)
        {
            var item = AddCommand(waveform, id, text,
                () => SetPanelOrder(PanelOrder.MoveToSide(_panels.Order, LayoutPanel.Waveform, above)));
            waveform.DropDownOpening += (_, _) =>
                item.Checked = PanelOrder.IsAboveTable(_panels.Order, LayoutPanel.Waveform) == above;
        }

        void AddPlace(ToolStripMenuItem parent, LayoutPanel panel, string id, string text, int place)
        {
            var item = AddCommand(parent, id, text,
                () => SetPanelOrder(PanelOrder.Move(_panels.Order, panel, place)));
            parent.DropDownOpening += (_, _) => item.Checked = PanelOrder.PlaceOf(_panels.Order, panel) == place;
        }
    }

    /// <summary>Puts the panels in an order and keeps it for the next start of the app.</summary>
    private void SetPanelOrder(IReadOnlyList<LayoutPanel> order)
    {
        if (order.SequenceEqual(_panels.Order)) return;
        _panels.Arrange(order);
        _preferences.Panels = order;
        SavePreferences();
    }

    /// <summary>Brings the window into the screen, and maximizes it if it was maximized at the last close.</summary>
    private void RestoreWindow()
    {
        FitWindow();
        if (_preferences.WindowMaximized) WindowState = FormWindowState.Maximized;
    }

    private void FitWindow() =>
        Bounds = WindowFit.Fit(Bounds, MinimumSize, Screen.FromControl(this).WorkingArea);

    /// <summary>
    /// Sets the default window size. A maximized window stays maximized and gets the size after a restore.
    /// </summary>
    private void ResetWindowSize()
    {
        Size = new Size(DEFAULT_WIDTH, DEFAULT_HEIGHT);
        if (WindowState == FormWindowState.Normal) FitWindow();
    }

    /// <summary>
    /// Keeps the two volumes and the window size for the next start of the app. A maximized or minimized window keeps
    /// the size that it has after a restore.
    /// </summary>
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        var size = WindowState == FormWindowState.Normal ? Size : RestoreBounds.Size;
        var maximized = WindowState == FormWindowState.Maximized;
        if ((_preferences.WindowWidth, _preferences.WindowHeight, _preferences.WindowMaximized, _preferences.Volume,
                _preferences.MetronomeVolume) ==
            (size.Width, size.Height, maximized, _volumeSlider.Value, _metronomeSlider.Value)) return;
        _preferences.Volume = _volumeSlider.Value;
        _preferences.MetronomeVolume = _metronomeSlider.Value;
        _preferences.WindowWidth = size.Width;
        _preferences.WindowHeight = size.Height;
        _preferences.WindowMaximized = maximized;
        SavePreferences();
    }

    /// <summary>Keeps the waveform height for the next start of the app. Null is the starting height.</summary>
    private void SaveWaveformHeight(int? height)
    {
        if (_preferences.WaveformHeight == height) return;
        _preferences.WaveformHeight = height;
        SavePreferences();
    }

    /// <summary>Docks the toolbar and keeps the place for the next start of the app.</summary>
    private void SetToolbarDock(ToolbarDock dock)
    {
        _toolbarDocker.MoveTo(dock);
        if (_preferences.ToolbarDock == dock) return;
        _preferences.ToolbarDock = dock;
        SavePreferences();
    }

    /// <summary>Playback: the transport actions as menu items.</summary>
    private ToolStripMenuItem BuildPlaybackMenu()
    {
        var playback = new ToolStripMenuItem("&Playback");
        var playItems = new List<ToolStripMenuItem>();
        var stepItems = new List<ToolStripMenuItem>();
        var lineItems = new List<ToolStripMenuItem>();

        void RefreshPlaybackMenu()
        {
            foreach (var item in playItems) item.Enabled = _playback.IsLoaded;
            foreach (var item in lineItems) item.Enabled = _playback.IsLoaded && _document.Lines.Count > 0;
            // A step needs a beat grid, as the step buttons do.
            foreach (var item in stepItems) item.Enabled = _playback.IsLoaded && _beatGrid is not null;
        }

        void Play(string id, string text, Action run) =>
            playItems.Add(AddCommand(playback, $"playback.{id}", text, run, RefreshPlaybackMenu));

        // The step size is read at the click, because the bar length can change.
        void Step(string id, string text, bool forward, Func<double> beats) =>
            stepItems.Add(AddCommand(playback, $"playback.{id}", text, () => StepGrid(forward, beats()),
                RefreshPlaybackMenu));

        Play("playPause", "&Play/Pause", TogglePlay);
        Play("stop", "&Stop", StopPlayback);
        playback.DropDownItems.Add(new ToolStripSeparator());
        Play("goToStart", "Go to s&tart", GoToStart);
        Play("goToEnd", "Go to &end", GoToEnd);
        lineItems.Add(AddCommand(playback, "playback.previousLine", "P&revious line", () => StepLine(false),
            RefreshPlaybackMenu));
        lineItems.Add(AddCommand(playback, "playback.nextLine", "&Next line", () => StepLine(true),
            RefreshPlaybackMenu));
        playback.DropDownItems.Add(new ToolStripSeparator());
        Step("back64", "< 1/64", false, () => SIXTY_FOURTH_BEATS);
        Step("back32", "< 1/32", false, () => THIRTY_SECOND_BEATS);
        Step("back16", "< 1/16", false, () => SIXTEENTH_BEATS);
        Step("back8", "< 1/8", false, () => EIGHTH_BEATS);
        Step("back4", "< 1/4", false, () => QUARTER_NOTE_BEATS);
        Step("backBar", "< Bar", false, () => _signature.Beats);
        playback.DropDownItems.Add(new ToolStripSeparator());
        Step("forwardBar", "Bar >", true, () => _signature.Beats);
        Step("forward4", "1/4 >", true, () => QUARTER_NOTE_BEATS);
        Step("forward8", "1/8 >", true, () => EIGHTH_BEATS);
        Step("forward16", "1/16 >", true, () => SIXTEENTH_BEATS);
        Step("forward32", "1/32 >", true, () => THIRTY_SECOND_BEATS);
        Step("forward64", "1/64 >", true, () => SIXTY_FOURTH_BEATS);
        playback.DropDownOpening += (_, _) => RefreshPlaybackMenu();
        return playback;
    }

    // ---- Commands and keys ----

    /// <summary>What a key runs. CanRun also brings the enabled state of the item up to date.</summary>
    private sealed record KeyCommand(Func<bool> CanRun, Action Run);

    /// <summary>Adds a menu item for an action of KeyAction.All, so that a key can run it.</summary>
    private ToolStripMenuItem AddCommand(ToolStripMenuItem menu, string id, string text, Action run,
        Action? refresh = null)
    {
        var item = new ToolStripMenuItem(text, null, (_, _) => run());
        menu.DropDownItems.Add(item);
        Register(id, item, refresh);
        return item;
    }

    /// <summary>
    /// Lets a key click an item. A key works only if the item is enabled. The refresh sets the enabled state of an
    /// item in a menu, which else changes only when the menu opens.
    /// </summary>
    private void Register(string id, ToolStripItem item, Action? refresh = null)
    {
        _commands[id] = new KeyCommand(() =>
        {
            refresh?.Invoke();
            return item is { Enabled: true, Available: true };
        }, item.PerformClick);
        if (item is ToolStripMenuItem menuItem) _keyLabels.Add((id, menuItem));
    }

    /// <summary>The toolbar items that no menu has. A key moves the focus to a field and selects its number.</summary>
    private void RegisterToolbar()
    {
        Register("toolbar.snapping", _snapCheck);
        Register("toolbar.tap", _tapButton);
        Register("toolbar.detect", _detectButton);
        Register("toolbar.beatOneHere", _beatHereButton);
        Register("toolbar.metronome", _metronomeCheck);
        string[] divisions = ["gridAuto", "grid4", "grid8", "grid16", "grid32", "grid64", "grid128"];
        for (var i = 0; i < divisions.Length; i++)
        {
            var index = i;
            _commands[$"toolbar.{divisions[i]}"] =
                new KeyCommand(() => true, () => _divisionCombo.SelectedIndex = index);
        }
        RegisterField("toolbar.bpm", _bpmInput);
        RegisterField("toolbar.beatsPerBar", _beatsInput);
        RegisterField("toolbar.beatUnit", _unitInput);
    }

    private void RegisterField(string id, NumericUpDown field) =>
        _commands[id] = new KeyCommand(() => field.Enabled, () =>
        {
            field.Focus();
            field.Select(0, field.Text.Length);
        });

    /// <summary>Writes the current keys next to the menu items.</summary>
    private void ShowKeysInMenus()
    {
        foreach (var (id, item) in _keyLabels) item.ShortcutKeyDisplayString = _keybinds[id]?.ToString();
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
    /// Adds the speed slider. It snaps to the PlaybackSpeed steps. The label has a fixed width, so that a new speed
    /// does not move the other items.
    /// </summary>
    private void AddSpeedSlider(ToolStrip transport)
    {
        transport.Items.Add(new ToolStripSeparator());
        transport.Items.Add(new ToolStripLabel("Speed") { ToolTipText = "Playback speed. The pitch stays the same." });
        var speed = _speedSlider;
        var label = new ToolStripLabel(PlaybackSpeed.Label(1)) { AutoSize = false, Width = 40 };
        _commands["toolbar.speedUp"] = new KeyCommand(() => true, () => speed.Value++);
        _commands["toolbar.speedDown"] = new KeyCommand(() => true, () => speed.Value--);
        speed.ValueChanged += (_, _) =>
        {
            var wanted = PlaybackSpeed.Steps[speed.Value];
            _playback.Speed = wanted;
            if (!PlaybackSpeed.Same(_playback.Speed, wanted))
            {
                // The output did not open at the new speed. The slider goes back to the speed that plays.
                ShowSpeed(_playback.Speed);
                _status.ShowMessage($"Cannot play at {PlaybackSpeed.Label(wanted)}.");
                return;
            }
            label.Text = PlaybackSpeed.Label(wanted);
            // The speed is a part of the project.
            if (!_updatingSpeed && _songPath is not null) SetDirty();
        };
        transport.Items.Add(new ToolStripControlHost(speed) { AutoSize = false, Width = 70 });
        transport.Items.Add(label);
    }

    /// <summary>Sets the speed and the slider without a change to the project.</summary>
    private void ShowSpeed(double speed)
    {
        var before = _updatingSpeed;
        _updatingSpeed = true;
        try
        {
            _speedSlider.Value = PlaybackSpeed.IndexOf(speed);
        }
        finally
        {
            _updatingSpeed = before;
        }
    }

    /// <summary>
    /// Sets the two spacer widths. The items before the left spacer sit at the left end, the items between the spacers
    /// sit in the middle of the strip, and the items after the right spacer sit at the right end. If the middle items
    /// would overlap the right items, the middle items move left. If the items do not fit at all, both spacers are 0
    /// and the overflow menu takes the rest.
    /// </summary>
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
            if (e.ColumnIndex == 1 && e.RowIndex < _document.Lines.Count && _document.Lines[e.RowIndex].Words is not null)
            {
                e.Cancel = true;
                _status.ShowMessage("This line has word timings. Press F2 to edit the words, or right-click the line to "
                                    + "clear the timings first.");
                return;
            }
            foreach (var cell in _grid.SelectedCells.Cast<DataGridViewCell>().Where(c => c.RowIndex != e.RowIndex)
                         .ToList())
                cell.Selected = false;
        };
        // F2 on the text of a line with word timings opens their window, because the table does not edit that text.
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyData != Keys.F2 || !_playback.IsLoaded || _rebuildQueued
                || _grid.CurrentCell is not { ColumnIndex: 1, RowIndex: var row } || row >= _document.Lines.Count
                || _document.Lines[row].Words is null) return;
            e.Handled = true;
            SetWordTimings(_document.Lines[row]);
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
            _rightClickedLine = _document.Lines[e.RowIndex];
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
        _insertBeforeMenuItem.Click += (_, _) => InsertLine(after: false);
        _insertAfterMenuItem.Click += (_, _) => InsertLine(after: true);
        _snapMenuItem.Click += (_, _) =>
        {
            CommitEdit();
            SnapRows(SelectedRows());
        };
        LyricLine? menuLine = null;
        _movePlayheadMenuItem.Click += (_, _) => MovePlayheadToLine(menuLine);
        _setWordsMenuItem.Click += (_, _) => SetWordTimings(menuLine);
        _clearWordsMenuItem.Click += (_, _) =>
        {
            CommitEdit();
            var rows = SelectedRows();
            if (rows.Count == 0) return;
            _pendingSelect = rows[0];
            _pendingSelection = [.. rows];
            _document.ClearWords(rows);
        };
        _copyWordsMenuItem.Click += (_, _) => CopyWords();
        _pasteWordsMenuItem.Click += (_, _) => PasteWords();
        _playheadMenuItem.Click += (_, _) => SnapToPlayhead();
        _duplicateMenuItem.Click += (_, _) => DuplicateToPlayhead();
        _clearTimingMenuItem.Click += (_, _) => ClearTiming();
        _copyOffsetsMenuItem.Click += (_, _) => CopyOffsets();
        _pasteOffsetsMenuItem.Click += (_, _) => PasteOffsets();
        _deleteMenuItem.Click += (_, _) => DeleteLines();
        _rowMenu.Items.Add(_insertBeforeMenuItem);
        _rowMenu.Items.Add(_insertAfterMenuItem);
        _rowMenu.Items.Add(new ToolStripSeparator());
        _rowMenu.Items.Add(_movePlayheadMenuItem);
        _rowMenu.Items.Add(new ToolStripSeparator());
        _rowMenu.Items.Add(_setWordsMenuItem);
        _rowMenu.Items.Add(_copyWordsMenuItem);
        _rowMenu.Items.Add(_pasteWordsMenuItem);
        _rowMenu.Items.Add(_clearWordsMenuItem);
        _rowMenu.Items.Add(new ToolStripSeparator());
        _rowMenu.Items.Add(_snapMenuItem);
        _rowMenu.Items.Add(_playheadMenuItem);
        _rowMenu.Items.Add(_duplicateMenuItem);
        _rowMenu.Items.Add(_clearTimingMenuItem);
        _rowMenu.Items.Add(new ToolStripSeparator());
        _rowMenu.Items.Add(_copyOffsetsMenuItem);
        _rowMenu.Items.Add(_pasteOffsetsMenuItem);
        _rowMenu.Items.Add(new ToolStripSeparator());
        _rowMenu.Items.Add(_deleteMenuItem);
        void RefreshRowMenu()
        {
            var selected = SelectedRows().Count;
            _insertBeforeMenuItem.Enabled = selected > 0;
            _insertAfterMenuItem.Enabled = selected > 0;
            _snapMenuItem.Enabled = _beatGrid is not null && selected > 0;
            _movePlayheadMenuItem.Enabled = selected > 0 && _playback.IsLoaded;
            _setWordsMenuItem.Enabled = selected > 0 && _playback.IsLoaded;
            _clearWordsMenuItem.Enabled = SelectedRows().Any(r => _document.Lines[r].Words is not null);
            _copyWordsMenuItem.Enabled = SelectedRows() is [var only] && _document.Lines[only].Words is not null;
            _pasteWordsMenuItem.Enabled = selected > 0 && WordClipboard.Parse(ClipboardText()) is { } words
                && SelectedRows().Any(r => words.For(_document.Lines[r].Text) is not null);
            _playheadMenuItem.Enabled = selected > 0 && _playback.IsLoaded;
            _duplicateMenuItem.Enabled = selected > 0 && _playback.IsLoaded;
            _clearTimingMenuItem.Enabled = selected > 0;
            _copyOffsetsMenuItem.Enabled = selected >= 2;
            _pasteOffsetsMenuItem.Enabled = selected >= 2 && ClipboardOffsets()?.Length == selected;
            _deleteMenuItem.Enabled = selected > 0;
        }

        _rowMenu.Opening += (_, e) =>
        {
            // A menu that the keyboard opens has no clicked line.
            menuLine = _rightClickedLine;
            _rightClickedLine = null;
            RefreshRowMenu();
            if (_document.Lines.Count == 0) e.Cancel = true;
        };
        Register("lines.insertBefore", _insertBeforeMenuItem, RefreshRowMenu);
        Register("lines.insertAfter", _insertAfterMenuItem, RefreshRowMenu);
        Register("lines.movePlayhead", _movePlayheadMenuItem, () =>
        {
            menuLine = null;
            RefreshRowMenu();
        });
        Register("lines.setWords", _setWordsMenuItem, () =>
        {
            menuLine = null;
            RefreshRowMenu();
        });
        Register("lines.clearWords", _clearWordsMenuItem, RefreshRowMenu);
        Register("lines.copyWords", _copyWordsMenuItem, RefreshRowMenu);
        Register("lines.pasteWords", _pasteWordsMenuItem, RefreshRowMenu);
        Register("lines.snapToGrid", _snapMenuItem, RefreshRowMenu);
        Register("lines.snapToPlayhead", _playheadMenuItem, RefreshRowMenu);
        Register("lines.clearTiming", _clearTimingMenuItem, RefreshRowMenu);
        Register("lines.copyOffsets", _copyOffsetsMenuItem, RefreshRowMenu);
        Register("lines.pasteOffsets", _pasteOffsetsMenuItem, RefreshRowMenu);
        // These two are the same actions as in the Edit menu, so they only show the keys.
        _keyLabels.Add(("edit.duplicate", _duplicateMenuItem));
        _keyLabels.Add(("edit.deleteLine", _deleteMenuItem));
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
    /// Records the document and the beat grid as the current undo state. A state equal to the current one adds no step.
    /// </summary>
    private void RecordUndoNow()
    {
        _undoQueued = false;
        _history.Record(CurrentState());
    }

    private EditState CurrentState() => new(_document.Snapshot(), _beatGrid);

    /// <summary>
    /// Starts the undo history again from the document and the grid as they are after the current UI message. Call it
    /// after the first document change of a load, so that the queued record of the load runs first.
    /// </summary>
    private void ResetUndo() => BeginInvoke(() => _history.Reset(CurrentState()));

    /// <summary>
    /// Edit > Undo: goes back one step of line, tag and grid changes. An open cell edit is kept as a step first. A step
    /// from the Set word timings window needs a confirmation.
    /// </summary>
    private void Undo()
    {
        CommitEdit();
        RecordUndoNow();
        if (!_history.CanUndo) return;
        if (_history.Current.WordTimingsOf is { } text &&
            MessageBox.Show(this, $"This takes back all changes from the Set word timings window for this line:\n\n{text}\n\n"
                                  + "To undo single changes, use Undo in that window while it is open.",
                "Undo word timings", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
            return;
        RestoreState(_history.Undo());
    }

    /// <summary>Edit > Redo: goes forward one undone step.</summary>
    private void Redo()
    {
        CommitEdit();
        RecordUndoNow();
        if (!_history.CanRedo) return;
        RestoreState(_history.Redo());
    }

    /// <summary>Applies an undo state. A part that is already the same stays untouched.</summary>
    private void RestoreState(EditState state)
    {
        if (!state.SameGridAs(_beatGrid))
        {
            SetBeatGrid(state.Grid);
            GridSettingChanged();
        }
        if (!state.Document.SameAs(_document.Snapshot())) _document.Restore(state.Document);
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
            StyleLockedTexts();
            _highlighted = -1;
            _grid.PlayedWords = null;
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

    /// <summary>
    /// Draws the text of each line with word times in italics and in a dark highlight color, because the table does not
    /// edit it. The background does not change, and a selected row keeps its selection colors. The time cell stays
    /// editable, so it keeps its style.
    /// </summary>
    private void StyleLockedTexts()
    {
        _lockedFont ??= new Font(_grid.Font, FontStyle.Italic);
        var text = HighlightColors.Locked(AppColors.Highlight);
        for (var i = 0; i < _document.Lines.Count; i++)
        {
            if (_document.Lines[i].Words is null) continue;
            var style = _grid.Rows[i].Cells[1].Style;
            style.ForeColor = text;
            style.Font = _lockedFont;
        }
    }

    private void OnCellEndEdit(object? sender, DataGridViewCellEventArgs e)
    {
        if (_rebuilding || e.RowIndex < 0 || e.RowIndex >= _document.Lines.Count) return;
        var cell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
        var value = cell.Value?.ToString() ?? "";
        var line = _document.Lines[e.RowIndex];
        if (e.ColumnIndex == 0)
        {
            // The cell shows hundredths. An unchanged cell keeps the exact time of the line.
            var shown = TimeFormat.Format(line.TimeMs);
            if (value == shown) return;
            if (!TimeFormat.TryParse(value, out var ms) || ms == line.TimeMs)
            {
                cell.Value = shown;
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
    /// Inserts an empty line before the first selected line or after the last selected line, 10 ms away, and starts the
    /// edit of its text. The time does not snap to the grid.
    /// </summary>
    private void InsertLine(bool after)
    {
        CommitEdit();
        var rows = SelectedRows();
        if (rows.Count == 0) return;
        _pendingSelect = after
            ? _document.InsertAfter(rows[^1], _playback.IsLoaded ? _playback.DurationMs : long.MaxValue)
            : _document.InsertBefore(rows[0]);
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
    /// Moves the playhead to the time of a line. If the line is null or no longer in the table, the first selected line
    /// counts. Playback goes on from there if it runs.
    /// </summary>
    private void MovePlayheadToLine(LyricLine? line)
    {
        var row = line is null ? -1 : IndexOfLine(line);
        if (row < 0) row = SelectedRows() is [var first, ..] ? first : -1;
        if (row >= 0) _playback.Seek(_document.Lines[row].TimeMs);
    }

    /// <summary>
    /// Opens the Set word timings window for a line. If the line is null or no longer in the table, the first selected
    /// line counts. OK makes one undo step.
    /// </summary>
    private void SetWordTimings(LyricLine? line)
    {
        CommitEdit();
        if (!_playback.IsLoaded) return;
        var row = line is null ? -1 : IndexOfLine(line);
        if (row < 0) row = SelectedRows() is [var first, ..] ? first : -1;
        if (row < 0) return;
        var old = _document.Lines[row];
        long? next = row + 1 < _document.Lines.Count ? _document.Lines[row + 1].TimeMs : null;
        var tools = new GridTools(_snapCheck, _divisionCombo, _bpmInput, _tapButton, _detectButton, _beatsInput,
            _unitInput, _beatHereButton, _metronomeCheck, _metronomeSlider);
        using var dlg = new WordTimingDialog(old, next, new WordTimingHost(_playback, () => _waveform.Peaks, _keybinds,
            () => _beatGrid, () => Division, () => _signature.Beats, _volumeSlider, _speedSlider, _vocalsCheck, tools));
        _wordWindow = dlg;
        var result = dlg.ShowDialog(this);
        _wordWindow = null;
        if (result != DialogResult.OK || dlg.Result == old) return;
        // A background job can change the lines while the window is open.
        row = IndexOfLine(old);
        if (row < 0)
        {
            _status.ShowMessage("The line changed while the window was open. The word timings were not saved.");
            return;
        }
        RecordUndoNow();
        _pendingSelect = _document.ReplaceLine(row, dlg.Result);
        _history.Record(CurrentState() with { WordTimingsOf = dlg.Result.Text });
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

    /// <summary>Puts the word times of the selected line on the system clipboard.</summary>
    private void CopyWords()
    {
        CommitEdit();
        if (SelectedRows() is not [var row] || _document.Lines[row].Words is not { } words) return;
        try
        {
            Clipboard.SetText(WordClipboard.Format(words));
        }
        catch (ExternalException ex)
        {
            ShowError($"Cannot write to the clipboard: {ex.Message}");
            return;
        }
        _status.ShowMessage($"Copied the word timings of a line with {words.Offsets.Count} words.");
    }

    /// <summary>
    /// Gives the word times on the clipboard to the selected lines with the same count of words. The line times stay.
    /// </summary>
    private void PasteWords()
    {
        CommitEdit();
        var rows = SelectedRows();
        if (rows.Count == 0 || WordClipboard.Parse(ClipboardText()) is not { } copied) return;
        _pendingSelect = rows[0];
        _pendingSelection = [.. rows];
        var count = _document.PasteWords(rows, copied);
        if (count == 0)
        {
            // No table rebuild comes that uses the selection.
            _pendingSelect = -1;
            _pendingSelection = null;
        }
        _status.ShowMessage(count == rows.Count ? $"Pasted the word timings on {count} {(count == 1 ? "line" : "lines")}."
            : $"Pasted the word timings on {count} of {rows.Count} lines. The other lines do not have "
              + $"{copied.Offsets.Count} words.");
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

    /// <summary>
    /// Selects only the first or the last line and scrolls to it. The table gets the focus, so that the up and down
    /// keys go on from there. An open cell edit is kept first.
    /// </summary>
    private void GoToLine(bool last)
    {
        CommitEdit();
        if (_document.Lines.Count == 0) return;
        var column = _grid.CurrentCell?.ColumnIndex ?? 1;
        _grid.ClearSelection();
        _grid.CurrentCell = _grid.Rows[last ? _document.Lines.Count - 1 : 0].Cells[column];
        _grid.CurrentCell.Selected = true;
        _grid.Focus();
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
        _playback.Step(ms);
        ShowPlayhead();
    }

    /// <summary>Moves the playhead to the previous or next line time. Lines with equal times are one step.</summary>
    private void StepLine(bool forward)
    {
        if (!_playback.IsLoaded) return;
        CommitEdit();
        var target = _lineStepper.Step(_playback.PositionMs, forward,
            start => _document.StepTime(start, forward, _playback.DurationMs));
        if (target is not { } ms) return;
        _playback.Step(ms);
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
        // The field keeps its section while the user types, also if playback moves on to the next one.
        var section = _shownSection;
        ChangeGrid(_beatGrid.WithBpm(section, (double)_bpmInput.Value), TempoEditGroup(section), section);
    }

    private void SetBeatOneHere()
    {
        if (_beatGrid is null) return;
        ChangeGrid(_beatGrid.WithOffset(SectionAtPlayhead, _playback.PositionMs));
    }

    /// <summary>
    /// A grid change by the user, as an undo step. Line changes that wait for their record become a step before it. The
    /// BPM field shows the given section, or the section at the playhead if it is null.
    /// </summary>
    private void ChangeGrid(TempoMap grid, object? undoGroup = null, int? shownSection = null)
    {
        RecordUndoNow();
        SetBeatGrid(grid, shownSection);
        _history.Record(CurrentState(), undoGroup);
        GridSettingChanged();
    }

    /// <summary>The undo group of a BPM change. A pause or another section starts a new group.</summary>
    private object TempoEditGroup(int section)
    {
        var now = Environment.TickCount64;
        if (now - _lastTempoEditMs > TEMPO_EDIT_PAUSE_MS) _tempoEditRun++;
        _lastTempoEditMs = now;
        return (section, _tempoEditRun);
    }

    /// <summary>Index of the tempo section that holds the playhead. Without a grid it is 0.</summary>
    private int SectionAtPlayhead => _beatGrid?.IndexAt(_playback.PositionMs) ?? 0;

    /// <summary>
    /// Replaces the tempo sections. A given time gets the playhead if the song does not play, so that the BPM field
    /// shows the section there.
    /// </summary>
    private void EditSections(Func<TempoMap, TempoMap> edit, long? showMs = null)
    {
        // An open cell edit or a typed BPM ends first. After that, Ctrl+Z reaches the section edit.
        CommitEdit();
        _grid.Focus();
        if (_beatGrid is not { } grid || !_playback.IsLoaded) return;
        var changed = edit(grid);
        if (changed == grid) return;
        if (showMs is { } ms && !_playback.IsPlaying) _playback.Seek(ms);
        ChangeGrid(changed);
    }

    /// <summary>Edit > Tempo: the commands for the tempo sections of the song.</summary>
    private ToolStripMenuItem BuildTempoMenu()
    {
        var tempo = new ToolStripMenuItem("Te&mpo");
        var update = AddSectionItems(tempo.DropDownItems, "tempo", "at playhead", () => _playback.PositionMs, ms => ms,
            () => true, false);
        tempo.DropDownOpening += (_, _) => update();
        return tempo;
    }

    /// <summary>
    /// The menu of the waveform. It has the commands of Edit > Tempo for the time under the pointer, and one command
    /// for a selected range.
    /// </summary>
    private void BuildWaveformMenu()
    {
        var clickMs = 0L;
        var range = new ToolStripMenuItem("&Make selection a section", null, (_, _) =>
        {
            if (_waveform.Selection is not { } selection) return;
            EditSections(grid => grid.SplitRange(selection.FromMs, selection.ToMs, _playback.DurationMs),
                selection.FromMs);
            _waveform.Selection = null;
        });
        var separator = new ToolStripSeparator();
        _waveformMenu.Items.Add(range);
        _waveformMenu.Items.Add(separator);
        // A key acts at the pointer, and only while the pointer is on the waveform.
        bool TakePointer()
        {
            if (_waveform.PointerMs is not { } ms) return false;
            clickMs = ms;
            return true;
        }

        void RefreshRange()
        {
            range.Visible = separator.Visible = _waveform.Selection is not null;
            range.Enabled = _beatGrid is not null && _playback.IsLoaded;
        }

        Register("waveform.makeSection", range, () =>
        {
            RefreshRange();
            range.Enabled &= _waveform.PointerMs is not null;
        });
        var update = AddSectionItems(_waveformMenu.Items, "waveform", "here", () => clickMs, SnapIfOn, TakePointer,
            true);
        _waveform.SnapTime = SnapIfOn;
        _waveform.MenuRequested += (location, ms) =>
        {
            clickMs = ms;
            RefreshRange();
            update();
            _waveformMenu.Show(_waveform, location);
        };
    }

    /// <summary>
    /// Adds the section commands for one time to a menu. The snap function applies only to the start of a new section.
    /// Returns the action that enables the items, to run before the menu opens. Before a key runs an item, prepareKey
    /// sets the time. If it returns false, the key does nothing.
    /// </summary>
    private Action AddSectionItems(ToolStripItemCollection items, string idPrefix, string place, Func<long> time,
        Func<long, long> snap, Func<bool> prepareKey, bool showStart)
    {
        var restart = new ToolStripMenuItem($"&Restart bar {place}", null,
            (_, _) => EditSections(grid => grid.RestartBar(time())));
        var start = new ToolStripMenuItem($"&Start section {place}", null, (_, _) =>
        {
            var ms = snap(time());
            EditSections(grid => grid.Split(ms), showStart ? ms : null);
        });
        var delete = new ToolStripMenuItem($"&Delete section {place}", null,
            (_, _) => EditSections(grid => grid.Remove(grid.IndexAt(time()))));
        var single = new ToolStripMenuItem($"&Use tempo {place} for the whole song", null,
            (_, _) => EditSections(grid => grid.Only(grid.IndexAt(time()))));
        items.Add(restart);
        items.Add(start);
        items.Add(delete);
        items.Add(single);
        RegisterItem("restartBar", restart);
        RegisterItem("startSection", start);
        RegisterItem("deleteSection", delete);
        RegisterItem("useTempo", single);
        return RefreshTempoItems;

        void RegisterItem(string id, ToolStripMenuItem item)
        {
            _commands[$"{idPrefix}.{id}"] = new KeyCommand(() =>
            {
                if (!prepareKey()) return false;
                RefreshTempoItems();
                return item.Enabled;
            }, item.PerformClick);
            _keyLabels.Add(($"{idPrefix}.{id}", item));
        }

        void RefreshTempoItems()
        {
            var grid = _playback.IsLoaded ? _beatGrid : null;
            // On a beat 1 the restart changes nothing.
            restart.Enabled = grid is not null && grid.RestartBar(time()) != grid;
            start.Enabled = grid is not null && grid.Split(snap(time())) != grid;
            delete.Enabled = grid?.Sections.Count > 1;
            single.Enabled = delete.Enabled;
        }
    }

    private static Color CurrentLineColor => HighlightColors.CurrentLine(SystemColors.Window, AppColors.Highlight);

    /// <summary>A change of the Windows colors repaints the highlights with the new highlight color.</summary>
    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        ApplyHighlight();
    }

    /// <summary>Gives all highlights the current highlight color.</summary>
    private void ApplyHighlight()
    {
        AppColors.ApplyTo(_grid);
        _volumeSlider.FillColor = AppColors.Highlight;
        _metronomeSlider.FillColor = AppColors.Highlight;
        if (_highlighted >= 0 && _highlighted < _grid.Rows.Count)
            _grid.Rows[_highlighted].DefaultCellStyle.BackColor = CurrentLineColor;
        // A queued rebuild colors the rows itself, and until then the rows can differ from the lines.
        if (!_rebuildQueued && _grid.Rows.Count == _document.Lines.Count) StyleLockedTexts();
        // The waveform and the sliders read the color when they paint.
        Invalidate(true);
    }

    /// <summary>
    /// Tap tempo: each click on Tap is one beat. From the second tap the BPM follows the taps. The beat 1 time stays.
    /// </summary>
    private void TapBpm()
    {
        if (!_playback.IsLoaded) return;
        if (_tapTempo.Tap(_tapClock.ElapsedMilliseconds) is not { } bpm) return;
        bpm = Math.Round(bpm, 1);
        var section = SectionAtPlayhead;
        ChangeGrid(_beatGrid?.WithBpm(section, bpm) ?? new TempoMap(bpm, 0), TempoEditGroup(section));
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
    private void SetBeatGrid(TempoMap? grid, int? shownSection = null)
    {
        if (grid is not null)
        {
            var (min, max) = ((double)_bpmInput.Minimum, (double)_bpmInput.Maximum);
            grid = new TempoMap(grid.Sections.Select(s => s with { Bpm = Math.Clamp(Math.Round(s.Bpm, 2), min, max) }),
                _signature.Beats);
        }
        _beatGrid = grid;
        _waveform.Grid = grid;
        _playback.MetronomeGrid = grid;
        UpdateGridControls(shownSection);
    }

    private void UpdateGridControls(int? shownSection = null)
    {
        _updatingGridControls = true;
        try
        {
            _shownSection = shownSection ?? SectionAtPlayhead;
            if (_beatGrid is not null) _bpmInput.Value = (decimal)_beatGrid.Sections[_shownSection].Bpm;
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
    /// Keeps Toggle snapping, the layout and the window size for the next run. A failed write keeps them for this run.
    /// The project does not change, so it does not become unsaved.
    /// </summary>
    private void SavePreferences()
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
        SetBeatGrid(settings.ToMap());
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
        var ffmpeg = _playback.Ffmpeg;
        _detectButton.Enabled = false;
        if (fromUser) ShowTempoMessage("Detecting tempo...");
        BackgroundWork.Run(() =>
        {
            using var reader = AudioReader.Open(path, () => ffmpeg);
            return BeatDetector.Detect(reader.Samples, reader.TotalFrames, cts.Token);
        }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || IsDisposed) return;
            _detectButton.Enabled = true;
            var grid = t is { IsCompletedSuccessfully: true, Result: { } g } ? g : null;
            if (fromUser)
            {
                ShowTempoMessage(grid is null ? "No steady tempo found."
                    : grid.Sections.Count > 1 ? $"Detected {grid.Sections.Count} tempo sections."
                    : $"Detected {grid.Sections[0].Bpm:0.0} BPM.");
                if (grid is null) return;
                ChangeGrid(grid);
                return;
            }
            // A grid that the user made during the detection stays.
            if (_projectGridLoaded || _beatGrid is not null || grid is null) return;
            RecordUndoNow();
            SetBeatGrid(grid);
            // The first grid of the song is not an edit. Undo of an earlier line change must keep it.
            _history.Transform(s => s.Grid is null ? s with { Grid = _beatGrid } : s);
            RecordUndoNow();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>The Set word timings window has a Detect button too, and it can cover the status line.</summary>
    private void ShowTempoMessage(string text)
    {
        _status.ShowMessage(text);
        _wordWindow?.ShowMessage(text);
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
        // A field with the focus keeps its section, so that typed text does not change under the user.
        if (_beatGrid is not null && SectionAtPlayhead != _shownSection && !_bpmInput.ContainsFocus
            && _wordWindow is not { EditsTempo: true })
            UpdateGridControls();

        if (_rebuildQueued) return;
        var current = _document.CurrentIndex(pos);
        if (current >= _grid.Rows.Count) return;
        _grid.PlayedWords = current >= 0 && WordTimes.PhraseAt(_document.Lines[current], pos) is { } words
            ? (current, words)
            : null;
        if (current == _highlighted) return;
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

    private static string FormatMs(long ms) => TimeFormat.FormatExact(ms);

    /// <summary>The release of Alt does not move the keys to the menu.</summary>
    protected override void WndProc(ref Message m)
    {
        if (!AltKeyRelease.IsMenuRequest(m)) base.WndProc(ref m);
    }

    /// <summary>Runs the action whose key is pressed. The keys come from Tools > Options > Keybinds.</summary>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // During a drag to a dock place, Esc cancels the drag, and no other key works.
        if (_panels.Drags.Append(_toolbarDocker.Drag).FirstOrDefault(d => d.IsDragging) is { } drag)
        {
            if (keyData == Keys.Escape) drag.Cancel();
            return true;
        }
        var repeated = KeyInput.IsRepeat(msg);
        var match = _keybinds.Match(KeyInput.Modifiers(keyData), (int)(keyData & Keys.KeyCode), KeyInput.IsDown);
        if (match is var (chord, actions))
        {
            // The first active area gets the key, also if its action cannot run now. Otherwise a key for the waveform
            // could, for example, delete lines.
            var allowed = actions.Where(a => KeyAllowed(a, chord)).ToList();
            if ((allowed.FirstOrDefault(a => IsActive(a.Area)) ?? allowed.FirstOrDefault()) is { } action)
                return RunAction(action, chord, repeated);
        }
        // The table has its own Ctrl+A and Ctrl+C. They must not work after the user takes these keys away.
        else if (keyData is (Keys.Control | Keys.A) or (Keys.Control | Keys.C) && HotkeysAllowed())
        {
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool IsActive(KeyArea area) => area switch
    {
        KeyArea.Waveform => _waveform.PointerMs is not null,
        KeyArea.Lines => HasGridSelection(),
        _ => true,
    };

    /// <summary>
    /// Returns true if the key is used. A key whose action cannot run now does nothing, but plain Esc then keeps its
    /// usual meaning.
    /// </summary>
    private bool RunAction(KeyAction action, KeyChord chord, bool repeated)
    {
        if (repeated && !action.Repeats) return true;
        var command = _commands[action.Id];
        if (!command.CanRun()) return !chord.Equals(ESCAPE);
        command.Run();
        return true;
    }

    /// <summary>
    /// True if a key may run its action now. While a cell edit or a field has the focus, only the actions that also
    /// work in text fields run, and only with keys that do not type or edit text.
    /// </summary>
    private bool KeyAllowed(KeyAction action, KeyChord chord)
    {
        if (HotkeysAllowed()) return true;
        if (_rowMenu.Visible || _waveformMenu.Visible) return false;
        if (action.InTextFields && !chord.IsTextInput) return true;
        if (_grid.IsCurrentCellInEditMode) return false;
        // The BPM field has no undo of its own after its value applies, so the keys then act on the song.
        if (action.Id is "edit.undo" or "edit.redo")
            return chord.Modifiers != KeyModifiers.None && _bpmInput.ContainsFocus &&
                   !_bpmInput.Controls.OfType<TextBoxBase>().Any(t => t.CanUndo);
        // Number and list fields have no use for the space key.
        return chord.Equals(SPACE) && ActiveControl is not TextBoxBase;
    }

    /// <summary>
    /// False while a context menu is open, a cell is in edit mode, or a text, number, list or slider field has focus.
    /// </summary>
    private bool HotkeysAllowed()
    {
        if (_grid.IsCurrentCellInEditMode || _rowMenu.Visible || _waveformMenu.Visible) return false;
        Control focused = this;
        while (focused is ContainerControl { ActiveControl: { } inner }) focused = inner;
        for (var c = focused; c is not null; c = c.Parent)
            if (c is TextBoxBase or UpDownBase or ComboBox or TrackBar or ToolSlider) return false;
        return true;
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
        var ffmpeg = _playback.Ffmpeg;
        _songPeaks = null;
        _waveform.Peaks = null;
        _waveform.Progress = 0;
        var progress = new Progress<double>(p => { if (!cts.IsCancellationRequested) _waveform.Progress = p; });
        // The same read records an exact copy of the song for playback, because decoder seeks are not exact.
        BackgroundWork.Run(() =>
        {
            using var reader = AudioReader.Open(path, () => ffmpeg);
            var rate = reader.Samples.WaveFormat.SampleRate;
            var buckets = (int)Math.Clamp(reader.TotalFrames * PEAKS_PER_SECOND / rate + 1, 1, int.MaxValue);
            var recorder = new PcmRecorder(reader.Samples);
            var peaks = PeakCalculator.Compute(recorder, reader.TotalFrames, buckets, progress, cts.Token);
            return (Peaks: peaks, Copy: recorder.ToStream());
        }, cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || IsDisposed)
            {
                // A canceled read has no copy.
                if (t.IsCompletedSuccessfully) t.Result.Copy?.Dispose();
                return;
            }
            _waveform.Progress = null;
            if (!t.IsCompletedSuccessfully)
            {
                _status.ShowMessage($"Cannot read the whole song: {t.Exception?.GetBaseException().Message}");
                return;
            }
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
    /// go away. The empty table is filled from the song's lyrics tags. Synced lyrics keep their times. Unsynced lyrics
    /// get 0:00.00, and Edit > Whisper > Generate timings guesses the times. If the song does not open, the current
    /// project stays.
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
            if (_document.Lines.Count > 0)
                _status.ShowMessage($"{_document.Lines.Count} synced lines loaded from the song tags.");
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
        ResetPreviews(true);
        if (_downloadCts is null) _status.Clear();
        _songPath = path;
        _storedSongPath = null;
        _timesDecoder = _playback.Decoder;
        _vocals.Start(path, _playback.Ffmpeg);
        _lyricsMenuItem.Enabled = true;
        _closeSongMenuItem.Enabled = true;
        SetEmbedChecks(null, true);
        _tapButton.Enabled = true;
        _waveform.DurationMs = _playback.DurationMs;
        UpdatePlayButton();
        StartPeaks();
        _projectGridLoaded = false;
        ResetGridSettings();
        ShowSpeed(1);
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
        _songPeaks = null;
        ResetPreviews(false);
        _playback.Unload();
        _songPath = null;
        _storedSongPath = null;
        _noSongWarned = false;
        SetEmbedChecks(null, false);
        _projectPath = null;
        _document.Clear();
        ResetUndo();
        _waveform.Peaks = null;
        _waveform.Progress = null;
        _waveform.DurationMs = 0;
        _waveform.PositionMs = 0;
        _projectGridLoaded = false;
        ResetGridSettings();
        ShowSpeed(1);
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
        ShowSpeed(loaded.Speed);
        var lateMs = DecoderDelay(songPath, loaded.Decoder);
        // Without a measured delay, the times still fit the decoder that the file names.
        _timesDecoder = lateMs is null ? loaded.Decoder : _playback.Decoder;
        if (loaded.Media?.Vocals is { } vocals)
            UseStoredVocals(vocals with { Samples = VocalExtractor.Shift(vocals.Samples, -(lateMs ?? 0)) });
        if (loaded.Media?.Karaoke is { } karaoke)
        {
            var moved = karaoke.Shift(-(lateMs ?? 0));
            _karaoke.Use(new KaraokeTrack(moved, KaraokePeaks(moved)));
        }
        SetEmbedChecks(loaded.Media, true);
        _projectPath = projectPath;
        RememberProject(projectPath);
        _dirty = relocated;
        UpdateTitle();
        if (fromCopy) _status.ShowMessage("The song file was not found. The song plays from the copy in the project.");
        if (lateMs is { } late and not 0 && (loaded.Grid is not null || _document.Lines.Any(l => l.TimeMs > 0)))
            OfferTimeCorrection(late);
    }

    /// <summary>
    /// The ms that the times of a project are late, because the project used the Windows decoder and the song now plays
    /// through FFmpeg. 0 if the decoders are the same. Null if the app cannot compare them.
    /// </summary>
    private long? DecoderDelay(string songPath, SongDecoder? timesDecoder)
    {
        if (timesDecoder == _playback.Decoder) return 0;
        if (_playback.Ffmpeg is not { } tools) return null;
        var cursor = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        try
        {
            return DecoderOffset.Measure(songPath, tools);
        }
        finally
        {
            Cursor.Current = cursor;
        }
    }

    /// <summary>
    /// Asks if the lines and the beat grid must move. The move is one undo step. Both answers mark the project as
    /// changed, because a save stores the decoder and the question then does not come back.
    /// </summary>
    private void OfferTimeCorrection(long lateMs)
    {
        var direction = lateMs > 0 ? "earlier" : "later";
        var move = new TaskDialogButton("Move times");
        var keep = new TaskDialogButton("Keep times");
        var choice = TaskDialog.ShowDialog(this, new TaskDialogPage
        {
            Caption = APP_NAME,
            Heading = $"Move all times {Math.Abs(lateMs)} ms {direction}?",
            Text = "This project was made with the Windows decoder. FFmpeg now decodes the song, and it plays "
                   + $"{Math.Abs(lateMs)} ms {direction}. The move changes the lines, the word timings and the beat "
                   + "grid. Undo returns the old times.",
            Buttons = { move, keep },
            DefaultButton = move,
        });
        SetDirty();
        if (choice != move) return;
        RecordUndoNow();
        _document.Shift(-lateMs);
        if (_projectGridLoaded && _beatGrid is not null) SetBeatGrid(_beatGrid.Shift(-lateMs));
        RecordUndoNow();
        _status.ShowMessage($"All times moved {Math.Abs(lateMs)} ms {direction}.");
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
        string? missing;
        bool songNotPcm;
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
        if (_embedVocalsMenuItem.Checked && _vocals is { Result: null, Error: { } vocalsError })
        {
            _embedVocalsMenuItem.Checked = false;
            ShowError($"The project does not get the vocals, because the extraction failed: {vocalsError}");
        }
        var cursor = Cursor.Current;
        try
        {
            // The conversion and the compression of an embedded song take some seconds.
            if (_embedSongMenuItem.Checked || _embedKaraokeMenuItem.Checked) Cursor.Current = Cursors.WaitCursor;
            var grid = _beatGrid is null ? null
                : GridSettings.From(_beatGrid, Division, _signature);
            ProjectFile.Save(path, SongRecordPath, _document, grid, BuildMedia(out missing, out songNotPcm),
                PlaybackSpeed.Steps[_speedSlider.Value], _timesDecoder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"Cannot save project: {ex.Message}");
            return false;
        }
        finally
        {
            Cursor.Current = cursor;
        }
        _projectPath = path;
        RememberProject(path);
        _dirty = false;
        if (songNotPcm)
            _status.ShowMessage("The song is too long for a PCM copy or cannot be converted. The project holds the "
                                + "original file.");
        if (missing is not null)
        {
            // The file does not have this audio yet, so the project stays unsaved until a save after the extraction.
            _dirty = true;
            _status.ShowMessage($"The app still makes the {missing} audio, so the project does not have it. Save again "
                                + "later.");
        }
        UpdateTitle();
        return true;
    }

    /// <summary>The song path that a save records: the original file, also when the song plays from a copy.</summary>
    private string SongRecordPath => _storedSongPath ?? _songPath!;

    /// <summary>
    /// The folder and the name that a save dialog proposes: the song name with the given ending. If the song plays from
    /// the copy in the project, the folder is that of the project. The stored song path can name a foreign server, and
    /// Windows would send sign-in data to it.
    /// </summary>
    private string SuggestedPath(string ending) =>
        Path.Combine(Path.GetDirectoryName(_storedSongPath is null ? _songPath : _projectPath) ?? "",
            Path.GetFileNameWithoutExtension(SongRecordPath) + ending);

    /// <summary>
    /// The song files that no export may replace. The stored path stays as it is, because GetFullPath can access a path
    /// that contains a short name.
    /// </summary>
    private string[] ProtectedPaths => [Path.GetFullPath(_songPath!), SongRecordPath];

    /// <summary>
    /// The audio for the checked Embed items. missing names the vocals or karaoke audio that is checked but not ready.
    /// songNotPcm is true if FFmpeg decodes the song but the song goes into the project in its own format. A song file
    /// that cannot be read throws IOException, and the save fails.
    /// </summary>
    private ProjectMedia? BuildMedia(out string? missing, out bool songNotPcm)
    {
        missing = null;
        songNotPcm = false;
        EmbeddedSong? song = null;
        if (_embedSongMenuItem.Checked && _songPath is not null)
        {
            // The copy must have the times of the playback.
            song = SongEmbedder.Read(_songPath, Path.GetFileName(SongRecordPath), _playback.Ffmpeg);
            songNotPcm = _playback.Ffmpeg is not null && !SongEmbedder.HasWavName(song.FileName);
        }
        EmbeddedVocals? vocals = null;
        if (_embedVocalsMenuItem.Checked)
        {
            if (_vocals.Result is { } track) vocals = new EmbeddedVocals(VocalExtractor.OUTPUT_RATE, track.Samples);
            else missing = "vocals";
        }
        var karaoke = _embedKaraokeMenuItem.Checked ? _karaoke.Result?.Audio : null;
        if (_embedKaraokeMenuItem.Checked && karaoke is null)
            missing = missing is null ? "karaoke" : "vocals and karaoke";
        var media = new ProjectMedia(song, vocals, karaoke);
        return media.IsEmpty ? null : media;
    }

    /// <summary>Checks the Embed items of the audio that the project holds.</summary>
    private void SetEmbedChecks(ProjectMedia? media, bool enabled)
    {
        _embedSongMenuItem.Checked = media?.Song is not null;
        _embedVocalsMenuItem.Checked = media?.Vocals is not null;
        _embedKaraokeMenuItem.Checked = media?.Karaoke is not null;
        _embedSongMenuItem.Enabled = _embedVocalsMenuItem.Enabled = _embedKaraokeMenuItem.Enabled = enabled;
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
        _vocals.Use(new VocalTrack(vocals.Samples, VocalPeaks(vocals.Samples)));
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

    /// <summary>Karaoke peaks at the same bucket rate.</summary>
    private static PeakData KaraokePeaks(PcmMemoryStream audio)
    {
        var frames = audio.Length / audio.WaveFormat.BlockAlign;
        var buckets = (int)Math.Clamp(frames * PEAKS_PER_SECOND / audio.WaveFormat.SampleRate + 1, 1, int.MaxValue);
        var samples = NAudio.Wave.WaveExtensionMethods.ToSampleProvider(audio.Share());
        return PeakCalculator.Compute(samples, frames, buckets, null, CancellationToken.None);
    }

    /// <summary>
    /// File > Export unsynced lyrics: writes the line texts without times to a .txt file, as the Editor tab of the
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
        var suggested = _songPath is null ? null : SuggestedPath(".txt");
        string[] protectedPaths = _songPath is null ? [] : ProtectedPaths;
        if (UnsyncedLyricsFile.Save(this, "Export unsynced lyrics", text, suggested, protectedPaths))
            _status.ShowMessage($"Exported {_document.Lines.Count} lines as unsynced lyrics.");
    }

    /// <summary>
    /// File > Save synced or unsynced lyrics to song tags: the only commands that change the song file. A question
    /// comes first. The write runs in the background, and the song plays on.
    /// </summary>
    private void SaveLyricsToTags(LyricTagKind kind) => _ = SaveLyricsToTagsSafeAsync(kind);

    /// <summary>
    /// Runs <see cref="SaveLyricsToTagsAsync"/> and catches every exception, so the discarded task never faults.
    /// </summary>
    private async Task SaveLyricsToTagsSafeAsync(LyricTagKind kind)
    {
        try
        {
            await SaveLyricsToTagsAsync(kind);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _status.Clear();
            WarnTags($"The lyrics are not saved.\n\n{ex.Message}");
        }
    }

    private async Task SaveLyricsToTagsAsync(LyricTagKind kind)
    {
        CommitEdit();
        if (_songPath is not { } song || _document.Lines.Count == 0 || _savesTags) return;
        var name = Path.GetFileName(song);
        if (_storedSongPath is not null)
        {
            WarnTags("The song file is missing, and the song plays from the copy in the project. The tags of the copy " +
                     "cannot change.");
            return;
        }
        if (!LyricTagWriter.Supports(song))
        {
            WarnTags($"{name} has no ID3 tags or Vorbis comments. The file types for this command are .mp3, .wav, " +
                     ".aiff, .flac, .ogg and .opus.");
            return;
        }
        var lines = kind == LyricTagKind.Synced ? LyricTagWriter.SyncedLines(_document) : [.. _document.Lines];
        var label = kind == LyricTagKind.Synced ? "synced" : "unsynced";
        _savesTags = true;
        try
        {
            var replaces = LyricTagWriter.HasLyrics(song, kind);
            var question = $"Save {lines.Count} {label} lines to the tags of \"{name}\"?\n\n" +
                           "This changes the song file. " +
                           "The audio and the other tags stay the same.";
            if (replaces) question += $"\n\nThe file already has {label} lyrics. They are replaced.";
            if (MessageBox.Show(this, question, TAG_TITLE, MessageBoxButtons.YesNo,
                    replaces ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return;
            _status.ShowMessage("Saving the lyrics to the song tags...");
            await BackgroundWork.Run(() =>
            {
                LyricTagWriter.Write(song, kind, lines);
                return true;
            }, CancellationToken.None);
            if (!IsDisposed) _status.ShowMessage($"Saved {lines.Count} {label} lines to the tags of {name}.");
        }
        catch (IOException ex)
        {
            if (IsDisposed) return;
            _status.Clear();
            WarnTags($"The lyrics are not saved, and the song file has no change.\n\n{ex.Message}");
        }
        finally
        {
            _savesTags = false;
        }
    }

    private void WarnTags(string text) =>
        MessageBox.Show(this, text, TAG_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>
    /// File > Export .lrc: writes the lines with their times, and the word times if words is true. The name with word
    /// times ends in .elrc by default. An .elrc file has milliseconds and more metadata tags.
    /// </summary>
    private void ExportLrc(bool words)
    {
        if (_grid.IsCurrentCellInEditMode) _grid.EndEdit();
        using var dlg = new SaveFileDialog();
        dlg.Filter = words ? WORD_LRC_FILTER : LRC_FILTER;
        dlg.Title = words ? "Export enhanced .lrc" : "Export .lrc";
        if (_songPath is not null)
        {
            var suggested = SuggestedPath(words ? ".elrc" : ".lrc");
            dlg.InitialDirectory = Path.GetDirectoryName(suggested);
            dlg.FileName = Path.GetFileName(suggested);
        }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var exact = Path.GetExtension(dlg.FileName).Equals(".elrc", StringComparison.OrdinalIgnoreCase);
            var songTags = exact ? SongTags.ForEnhancedLrc(_songPath, _document, _beatGrid)
                : SongTags.ForLrc(_songPath);
            LrcFormat.WriteFile(dlg.FileName, _document, songTags, words, exact);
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
        dlg.Filter = LRC_IMPORT_FILTER;
        dlg.Title = "Import .lrc";
        if (_songPath is not null) dlg.InitialDirectory = Path.GetDirectoryName(SuggestedPath(".lrc"));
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
        foreach (var l in lines) _document.Add(l);
        SetDirty();
    }

    private void ReplaceDocument(LyricDocument source)
    {
        _document.Clear();
        foreach (var (k, v) in source.Tags) _document.Tags[k] = v;
        foreach (var l in source.Lines) _document.Add(l);
    }

    // ---- Unsynced lyrics ----

    /// <summary>
    /// Opens the Unsynced lyrics window. The Editor tab shows foundText when it is given, for example lyrics from
    /// Find lyrics online.
    /// </summary>
    private void ShowLyricsDialog(string? foundText = null)
    {
        if (!_playback.IsLoaded || _songPath is null) return;
        CommitEdit();
        // The Tags tab shows the lyrics tag. The Editor tab shows the table lines as unsynced text, or the tag text
        // while the table is empty, so that Replace can start from it.
        var tagText = SongTags.ReadLyrics(_songPath);
        var initial = foundText ?? (_document.Lines.Count > 0
            ? LyricText.ToText(_document.Lines.Select(l => l.Text))
            : tagText ?? "");
        using var dlg = new UnsyncedLyricsDialog(initial, tagText, _document.Lines.Count,
            SuggestedPath(".txt"), ProtectedPaths);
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

    // ---- Find lyrics online ----

    /// <summary>
    /// Tools > Find lyrics online: looks up the artist and title of the song in the background. The found text opens in
    /// the Unsynced lyrics window, where the user chooses what to keep. The song file never changes.
    /// </summary>
    private void FindLyricsOnline() => _ = FindLyricsOnlineSafeAsync();

    private async Task FindLyricsOnlineSafeAsync()
    {
        var path = _songPath;
        if (path is null)
        {
            WarnLyricLookup("Open a song first.");
            return;
        }
        CommitEdit();
        var tags = SongTags.Read(path);
        if (!tags.TryGetValue("ar", out var artist) || !tags.TryGetValue("ti", out var title))
        {
            WarnLyricLookup("The song file needs an artist and a title tag for a lyric lookup.");
            return;
        }
        var query = new LyricsQuery(artist, title, SongLengthSeconds(tags));
        var cts = new CancellationTokenSource();
        var previous = _lyricsCts;
        _lyricsCts = cts;
        _status.ShowProgress("Searching MusicBrainz", 0, cts.Cancel);
        if (previous is not null) await previous.CancelAsync();
        try
        {
            // Inside the try block, so that a bad settings file shows its error.
            var settings = AppSettings.Load(AppSettings.DefaultPath);
            var lookup = new LyricsLookup(HTTP, settings.MusixmatchApiKey);
            IReadOnlyList<MusicBrainzRecording> recordings = [];
            string? searchError = null;
            try
            {
                recordings = await lookup.SearchAsync(query, cts.Token);
            }
            catch (LyricsLookupException ex)
            {
                // The song tags are enough for the lyric source. The picker shows the error.
                searchError = ex.Message;
            }
            // A newer lookup, a closed window or another song makes this result stale.
            if (_lyricsCts != cts || IsDisposed || _songPath != path) return;
            // The picker is modal. Its choice sets the artist, title and length, and the lyric provider.
            _status.Clear();
            using var picker = new LyricSourceDialog(query, recordings, lookup.HasMusixmatchKey,
                settings.LyricSource, searchError);
            if (await picker.ShowDialogAsync(this) != DialogResult.OK || picker.Chosen is not { } chosen)
            {
                _status.ShowMessage("Lyric lookup canceled.");
                return;
            }
            var provider = picker.Provider;
            var providerName = provider == LyricProvider.Musixmatch ? "Musixmatch" : "LRCLIB";
            _status.ShowProgress($"Fetching lyrics from {providerName}", 0, cts.Cancel);
            var result = await lookup.FetchAsync(provider, chosen, cts.Token);
            if (_lyricsCts != cts || IsDisposed || _songPath != path) return;
            if (result is null)
            {
                _status.Clear();
                WarnLyricLookup($"No lyrics found for {chosen.Artist} - {chosen.Title} on {providerName}.");
                return;
            }
            _status.ShowMessage($"Found lyrics on {providerName}. Check them before you keep them.");
            ShowLyricsDialog(result.Text);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // The Cancel link or a newer lookup canceled it. A newer lookup shows its own status.
            if (_lyricsCts == cts && !IsDisposed && _songPath == path) _status.ShowMessage("Lyric lookup canceled.");
        }
        catch (Exception ex)
        {
            if (_lyricsCts != cts || IsDisposed || _songPath != path) return;
            _status.Clear();
            WarnLyricLookup($"Lyric lookup failed: {ex.Message}");
        }
        finally
        {
            if (_lyricsCts == cts) _lyricsCts = null;
        }
    }

    /// <summary>Shows a warning window for each lookup that ends without lyrics, except for a cancel.</summary>
    private void WarnLyricLookup(string text) =>
        MessageBox.Show(this, text, "Find lyrics online", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>
    /// Tools > Options: a modal window that sets the lyric source, the Musixmatch API key, the FFmpeg
    /// folder and the highlight color in settings.json, and the keys in keybinds.json.
    /// </summary>
    private void ShowOptions()
    {
        string? key;
        LyricProvider source;
        string? ffmpegFolder;
        Color? highlight;
        try
        {
            var settings = AppSettings.Load(AppSettings.DefaultPath);
            key = settings.MusixmatchApiKey;
            source = settings.LyricSource;
            ffmpegFolder = settings.FfmpegFolder;
            highlight = settings.HighlightColor;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, $"Cannot read the settings: {ex.Message}", "Options", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }
        using var dlg = new OptionsDialog(key, source, ffmpegFolder, highlight, _keybinds);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            AppSettings.SaveMusixmatchApiKey(AppSettings.DefaultPath, dlg.MusixmatchApiKey);
            AppSettings.SaveLyricSource(AppSettings.DefaultPath, dlg.LyricSource);
            AppSettings.SaveFfmpegFolder(AppSettings.DefaultPath, dlg.FfmpegFolder);
            AppSettings.SaveHighlightColor(AppSettings.DefaultPath, dlg.HighlightColor);
            LoadSettings();
            _keybinds = dlg.Keybinds;
            ShowKeysInMenus();
            _keybinds.Save(Keybinds.DefaultPath);
            _status.ShowMessage("Options saved.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, $"Cannot save the settings: {ex.Message}", "Options", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    /// <summary>Applies the FFmpeg folder and the highlight color. Bad settings give the defaults.</summary>
    private void LoadSettings()
    {
        var settings = AppSettings.Default;
        try
        {
            settings = AppSettings.Load(AppSettings.DefaultPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Tools > Options shows this error when it opens.
        }
        FfmpegTools.CustomFolder = settings.FfmpegFolder;
        AppColors.SetHighlight(settings.HighlightColor);
        ApplyHighlight();
    }

    /// <summary>Returns the song length in seconds from the "length" tag (mm:ss), or null if it is missing.</summary>
    private static int? SongLengthSeconds(IReadOnlyDictionary<string, string> tags)
    {
        if (!tags.TryGetValue("length", out var length)) return null;
        var parts = length.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var minutes) || !int.TryParse(parts[1], out var seconds))
            return null;
        return minutes * 60 + seconds;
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
        var ffmpeg = _playback.Ffmpeg;
        try
        {
            if (await PrepareModelAsync(cts, "Alignment needs the speech model.", StartAlign) is not { } store) return;

            _status.ShowProgress(LyricAligner.EXTRACT_STAGE, 0, cts.Cancel);
            var progress = new Progress<(string Stage, double Fraction)>(p =>
            {
                if (_alignCts == cts) _status.ShowProgress(p.Stage, p.Fraction, cts.Cancel);
            });
            var timings = await LyricAligner.AlignAsync(song, [.. snapshot.Select(l => l.Text)],
                new WhisperRecognizer(store.ModelPath, store.Heads), progress, cts.Token, () => ffmpeg);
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
        var ffmpeg = _playback.Ffmpeg;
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
                cts.Token, () => ffmpeg);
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

    // ---- Previews: vocals and karaoke ----

    private sealed record VocalTrack(float[] Samples, PeakData Peaks);

    private sealed record KaraokeTrack(PcmMemoryStream Audio, PeakData Peaks);

    private static VocalTrack ExtractVocals(string song, FfmpegTools? ffmpeg, IProgress<double> progress,
        CancellationToken ct)
    {
        using var reader = AudioReader.Open(song, () => ffmpeg);
        var vocals = VocalExtractor.Extract(reader.Samples, progress, ct, reader.TotalFrames);
        return new VocalTrack(vocals, VocalPeaks(vocals));
    }

    private static KaraokeTrack ExtractKaraoke(string song, FfmpegTools? ffmpeg, IProgress<double> progress,
        CancellationToken ct)
    {
        using var reader = AudioReader.Open(song, () => ffmpeg);
        var audio = KaraokeExtractor.Extract(reader.Samples, progress, ct, reader.TotalFrames);
        return new KaraokeTrack(audio, KaraokePeaks(audio));
    }

    /// <summary>Drops the previews of the old song. enabled is true if a new song is open.</summary>
    private void ResetPreviews(bool enabled)
    {
        _vocals.Reset();
        _karaoke.Reset();
        _vocalsCheck.Checked = _karaokeItem.Checked = false;
        _vocalsCheck.Enabled = _karaokeItem.Enabled = enabled;
    }

    /// <summary>
    /// The Vocals toggle plays the extracted vocals in place of the song. If the extraction still runs, a modal window
    /// shows its progress until it ends. If the extraction failed, it starts again. Off goes back to the song at the
    /// same position. Only one preview is on at a time.
    /// </summary>
    private void OnVocalsToggled()
    {
        if (!_vocalsCheck.Checked)
        {
            if (!_karaokeItem.Checked) StopPreview();
            return;
        }
        _karaokeItem.Checked = false;
        StartPreview(_vocals, () => _vocalsCheck.Checked, () => _vocalsCheck.Checked = false,
            t => PlayPreview(PcmMemoryStream.FromMono(t.Samples, VocalExtractor.OUTPUT_RATE), t.Peaks));
    }

    /// <summary>
    /// View > Toggle karaoke plays the song without the vocals. The first use for a song makes the audio, with the same
    /// progress window as for the vocals.
    /// </summary>
    private void OnKaraokeToggled()
    {
        if (!_karaokeItem.Checked)
        {
            if (!_vocalsCheck.Checked) StopPreview();
            return;
        }
        _vocalsCheck.Checked = false;
        StartPreview(_karaoke, () => _karaokeItem.Checked, () => _karaokeItem.Checked = false,
            t => PlayPreview(t.Audio.Share(), t.Peaks));
    }

    private void StopPreview()
    {
        if (_playback.PlaysPreview) _playback.UsePreview(null);
        ShowPeaks();
    }

    /// <summary>Plays a preview, or makes its audio first. If that fails or the user cancels, uncheck runs.</summary>
    private void StartPreview<T>(PreviewJob<T> job, Func<bool> isChecked, Action uncheck,
        Func<T, bool> play) where T : class
    {
        if (job.Result is { } ready)
        {
            Play(ready);
            return;
        }
        // The window opens after the click on the toolbar or the menu ends.
        BeginInvoke(() =>
        {
            if (IsDisposed || !isChecked() || job.IsWaiting) return;
            var result = WaitFor(job);
            if (IsDisposed || !isChecked()) return;
            if (result is null) uncheck();
            else Play(result);
        });

        void Play(T track)
        {
            if (play(track)) return;
            uncheck();
            _status.ShowMessage("Cannot play the preview.");
        }
    }

    /// <summary>
    /// The audio of a preview. If it does not exist yet, the job starts, and a modal window shows its progress. Null if
    /// the user cancels or if the job fails. A failure shows an error window.
    /// </summary>
    private T? WaitFor<T>(PreviewJob<T> job) where T : class
    {
        if (job.Result is null && _songPath is { } song)
        {
            if (!job.IsRunning) job.Start(song, _playback.Ffmpeg);
            job.Wait(this, APP_NAME);
            if (!IsDisposed && job is { IsRunning: false, Error: { } error }) ShowError(error);
        }
        return job.Result;
    }

    /// <summary>
    /// File > Export karaoke and Export vocals: writes the audio to a WAV file. It never writes the song file.
    /// </summary>
    private void ExportAudio<T>(string kind, PreviewJob<T> job, Func<T, PcmMemoryStream> audio) where T : class
    {
        if (_songPath is null || WaitFor(job) is not { } track) return;
        using var dlg = new SaveFileDialog();
        dlg.Filter = WAV_FILTER;
        dlg.Title = $"Export {kind}";
        var suggested = SuggestedPath($" ({kind}).wav");
        dlg.InitialDirectory = Path.GetDirectoryName(suggested);
        dlg.FileName = Path.GetFileName(suggested);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (ProtectedPaths.Contains(Path.GetFullPath(dlg.FileName), StringComparer.OrdinalIgnoreCase))
        {
            ShowError("That is the song file. Choose another name.");
            return;
        }
        var cursor = Cursor.Current;
        Cursor.Current = Cursors.WaitCursor;
        try
        {
            WavFile.Save(dlg.FileName, audio(track));
            _status.ShowMessage($"Exported the {kind} to {Path.GetFileName(dlg.FileName)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"Cannot export: {ex.Message}");
        }
        finally
        {
            Cursor.Current = cursor;
        }
    }

    private bool PlayPreview(PcmMemoryStream audio, PeakData peaks)
    {
        if (!_playback.UsePreview(audio)) return false;
        _previewPeaks = peaks;
        ShowPeaks();
        return true;
    }

    /// <summary>File > Embed karaoke needs the audio at the next save, so a check starts the extraction.</summary>
    private void OnEmbedKaraoke()
    {
        SetDirty();
        if (!_embedKaraokeMenuItem.Checked) return;
        if (_karaoke.Result is not null) RefuseLongKaraoke();
        else if (!_karaoke.IsRunning && _songPath is { } song) _karaoke.Start(song, _playback.Ffmpeg);
    }

    private void OnKaraokeEnded()
    {
        if (IsDisposed || !_embedKaraokeMenuItem.Checked) return;
        if (_karaoke.Error is { } error)
        {
            _embedKaraokeMenuItem.Checked = false;
            // The wait window of the toggle or of the export shows the error itself.
            if (!_karaoke.IsWaiting) ShowError(error);
        }
        else if (!RefuseLongKaraoke())
        {
            _status.ShowMessage("The karaoke audio is ready. The next save embeds it.");
        }
    }

    /// <summary>A project does not take more audio than an embedded song can have.</summary>
    private bool RefuseLongKaraoke()
    {
        if (_karaoke.Result?.Audio.Length is not > SongEmbedder.MAX_PCM_BYTES) return false;
        _embedKaraokeMenuItem.Checked = false;
        ShowError("The song is too long to embed its karaoke audio. The limit is 512 MB, about 50 minutes.");
        return true;
    }

    /// <summary>Shows the waveform of the preview while it plays, and the song waveform otherwise.</summary>
    private void ShowPeaks() =>
        _waveform.Peaks = _playback.PlaysPreview ? _previewPeaks ?? _songPeaks : _songPeaks;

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
        if (warn && _savesTags)
        {
            _status.ShowMessage("The app is still saving lyrics to the song tags. Close it again in a moment.");
            e.Cancel = true;
        }
        else if (warn && !ConfirmStopPlayback($"Closing {APP_NAME} stops playback.") || !ConfirmDiscard()) e.Cancel = true;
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
            _vocals.Reset();
            _karaoke.Reset();
            _lockedFont?.Dispose();
            _rowMenu.Dispose();
            _waveformMenu.Dispose();
            _tick.Dispose();
            _playback.Dispose();
        }
        base.Dispose(disposing);
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, APP_NAME, MessageBoxButtons.OK, MessageBoxIcon.Error);
}
