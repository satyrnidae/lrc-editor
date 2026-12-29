// Tools > Options: a modal window with two tabs. The Options tab sets the Musixmatch API key, the default lyric source,
// the FFmpeg folder and the highlight color. The Keybinds tab sets the key of each action.
using LrcEditor.Core;

namespace LrcEditor;

public sealed class OptionsDialog : Form
{
    /// <summary>The longest time that Windows allows for a tooltip, about 32 s.</summary>
    private const int HELP_DURATION_MS = short.MaxValue;

    private const int HELP_ICON_SIZE = 16;

    private readonly TextBox _apiKey = new();
    private readonly CheckBox _showKey = new();
    private readonly ComboBox _source = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly TextBox _ffmpegFolder = new();
    private readonly Panel _colorSample = new()
    {
        Size = new Size(48, 23), BorderStyle = BorderStyle.FixedSingle, Anchor = AnchorStyles.Left,
    };
    private readonly Button _windowsColor = new() { Text = "Use Windows color", AutoSize = true };
    private Color? _highlightColor;
    private readonly ToolTip _help = new() { AutoPopDelay = HELP_DURATION_MS, InitialDelay = 200, ReshowDelay = 100 };

    /// <summary>
    /// The window opens with the current settings. A null key or folder leaves its box empty. A null color is
    /// the Windows highlight color.
    /// </summary>
    public OptionsDialog(string? musixmatchApiKey, LyricProvider lyricSource, string? ffmpegFolder,
        Color? highlightColor, Keybinds keybinds)
    {
        // Cancel must drop the changes, so the table edits a copy.
        Keybinds = keybinds.Clone();
        SuspendLayout();
        SetColor(highlightColor);
        Text = "Options";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        // The sizes are for 96 DPI, and the form scales them. The form has a set size, because AutoSize ignores the
        // width of docked controls.
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(720, 460);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(OptionsPage(musixmatchApiKey, lyricSource, ffmpegFolder));
        tabs.TabPages.Add(KeybindsPage());

        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(6),
        };
        buttons.Controls.AddRange([cancel, ok]);

        var frame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 6, 6, 0) };
        frame.Controls.Add(tabs);
        Controls.Add(frame);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;
        ResumeLayout(true);
    }

    /// <summary>The keys as the Keybinds tab shows them.</summary>
    [System.ComponentModel.Browsable(false)]
    public Keybinds Keybinds { get; }

    /// <summary>The Musixmatch API key as typed, trimmed. Empty if the box is empty.</summary>
    public string MusixmatchApiKey => _apiKey.Text.Trim();

    /// <summary>The lyric source that the dropdown shows. Find lyrics online starts on this source.</summary>
    public LyricProvider LyricSource => (LyricProvider)_source.SelectedItem!;

    /// <summary>The FFmpeg folder as typed. A path to ffmpeg.exe gives its folder. Empty if the box is empty.</summary>
    public string FfmpegFolder
    {
        get
        {
            var path = _ffmpegFolder.Text.Trim().Trim('"');
            return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(path) ?? "" : path;
        }
    }

    /// <summary>The highlight color. Null means the Windows color.</summary>
    [System.ComponentModel.Browsable(false)]
    public Color? HighlightColor => _highlightColor;

    private void SetColor(Color? color)
    {
        _highlightColor = color;
        _colorSample.BackColor = color ?? SystemColors.Highlight;
        _windowsColor.Enabled = color is not null;
    }

    private void ChooseColor()
    {
        using var dlg = new ColorDialog();
        dlg.Color = _colorSample.BackColor;
        dlg.FullOpen = true;
        if (dlg.ShowDialog(this) == DialogResult.OK) SetColor(dlg.Color);
    }

    /// <summary>OK keeps the window open if the FFmpeg folder does not hold the two programs.</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.OK && FfmpegFolder.Length > 0 && FfmpegTools.Find([FfmpegFolder]) is null)
        {
            MessageBox.Show(this, "The FFmpeg folder must hold ffmpeg.exe and ffprobe.exe.", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _ffmpegFolder.Focus();
            e.Cancel = true;
        }
        base.OnFormClosing(e);
    }

    private void BrowseFfmpegFolder()
    {
        using var dlg = new FolderBrowserDialog();
        dlg.Description = "Folder with ffmpeg.exe and ffprobe.exe";
        dlg.UseDescriptionForTitle = true;
        dlg.InitialDirectory = FfmpegFolder;
        if (dlg.ShowDialog(this) == DialogResult.OK) _ffmpegFolder.Text = dlg.SelectedPath;
    }

    private TabPage OptionsPage(string? key, LyricProvider lyricSource, string? ffmpegFolder)
    {
        _apiKey.Dock = DockStyle.Fill;
        _apiKey.UseSystemPasswordChar = true;
        _apiKey.Text = key ?? "";
        _showKey.Text = "Show key";
        _showKey.AutoSize = true;
        _showKey.CheckedChanged += (_, _) => _apiKey.UseSystemPasswordChar = !_showKey.Checked;
        _source.FormattingEnabled = true;
        _source.Format += (_, e) => e.Value = e.ListItem is LyricProvider.Lrclib ? "LRCLIB" : "Musixmatch";
        _source.Items.AddRange([LyricProvider.Lrclib, LyricProvider.Musixmatch]);
        var keyLabel = RowLabel("Musixmatch API key:");
        // Only Musixmatch uses the key. The box keeps its text while it is disabled, so OK does not remove the key.
        _source.SelectedIndexChanged += (_, _) =>
            keyLabel.Enabled = _apiKey.Enabled = _showKey.Enabled = LyricSource == LyricProvider.Musixmatch;
        _source.SelectedItem = lyricSource;
        _ffmpegFolder.Dock = DockStyle.Fill;
        _ffmpegFolder.Text = ffmpegFolder ?? "";
        // An empty box shows where the search finds FFmpeg.
        _ffmpegFolder.PlaceholderText = string.IsNullOrEmpty(ffmpegFolder) && FfmpegTools.Find() is { } tools
            ? $"Found in {Path.GetDirectoryName(tools.Ffmpeg)}"
            : "Not set";
        var browse = new Button { Text = "Browse...", AutoSize = true };
        browse.Click += (_, _) => BrowseFfmpegFolder();

        var choose = new Button { Text = "Choose...", AutoSize = true };
        choose.Click += (_, _) => ChooseColor();
        _windowsColor.Click += (_, _) => SetColor(null);
        var colorRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        colorRow.Controls.AddRange([_colorSample, choose, _windowsColor]);

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 7,
            Padding = new Padding(9),
        };
        // The columns: the label, the (?) icon and the control.
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 6; i++) table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.Controls.Add(RowLabel("Lyric source:"), 0, 0);
        table.Controls.Add(HelpIcon("LRCLIB needs no key. Musixmatch needs an API key."), 1, 0);
        table.Controls.Add(_source, 2, 0);
        table.Controls.Add(keyLabel, 0, 1);
        table.Controls.Add(HelpIcon("Only Musixmatch uses the key.\nThe options are saved in settings.json in the " +
                                    "LrcEditor folder."), 1, 1);
        table.Controls.Add(_apiKey, 2, 1);
        table.Controls.Add(_showKey, 2, 2);
        table.Controls.Add(RowLabel("FFmpeg folder:"), 0, 3);
        table.Controls.Add(HelpIcon("FFmpeg decodes the songs, also those that Windows cannot decode, such as Opus.\n" +
                                    "Leave the box empty to search the PATH."), 1, 3);
        table.Controls.Add(_ffmpegFolder, 2, 3);
        table.Controls.Add(browse, 2, 4);
        table.Controls.Add(RowLabel("Highlight color:"), 0, 5);
        table.Controls.Add(colorRow, 2, 5);

        var page = new TabPage("Options") { UseVisualStyleBackColor = true };
        page.Controls.Add(table);
        return page;
    }

    private static Label RowLabel(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };

    /// <summary>A (?) icon. The text shows while the pointer is over the icon.</summary>
    private PictureBox HelpIcon(string text)
    {
        // The icon comes in the size of the screen, because a scaled small icon is not sharp.
        var icon = new PictureBox
        {
            Image = SystemIcons.GetStockIcon(StockIconId.Help, HELP_ICON_SIZE * DeviceDpi / 96).ToBitmap(),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(HELP_ICON_SIZE, HELP_ICON_SIZE),
            Anchor = AnchorStyles.Left,
            AccessibleName = "Help",
            AccessibleDescription = text,
        };
        icon.Disposed += (_, _) => icon.Image?.Dispose();
        _help.SetToolTip(icon, text);
        return icon;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _help.Dispose();
        base.Dispose(disposing);
    }

    private TabPage KeybindsPage()
    {
        var page = new TabPage("Keybinds") { UseVisualStyleBackColor = true };
        var table = new KeybindTable(Keybinds);
        var help = HelpIcon("Double-click a row, hold the new keys, then release them.\nA mouse click cancels.");
        var resetAll = new Button
        {
            Text = "Reset &all", AutoSize = true, Anchor = AnchorStyles.Right, Enabled = !Keybinds.AllDefault,
        };
        resetAll.Click += (_, _) => table.ResetAll();
        table.KeysChanged += (_, _) => resetAll.Enabled = !Keybinds.AllDefault;

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, RowCount = 1,
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(help, 0, 0);
        bottom.Controls.Add(resetAll, 1, 0);
        page.Controls.Add(table);
        page.Controls.Add(bottom);
        return page;
    }
}
