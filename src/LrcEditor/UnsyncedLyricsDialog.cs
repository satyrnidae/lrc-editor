// Two tabs for plain lyrics. Tags shows the lyrics tag of the song file, read only. Editor holds the table lines as
// unsynced text: "Replace" turns the text into lines at 0:00.00, "Keep times" changes only the text of the existing
// lines when the line count matches, and "Save unsynced lyrics" writes the text to a .txt file. Both views are
// plain-text Scintilla controls with line numbers, so row numbers match table rows.
using LrcEditor.Core;
using ScintillaNET;

namespace LrcEditor;

public sealed class UnsyncedLyricsDialog : Form
{
    private readonly Scintilla _text = new();
    private readonly Scintilla _tags = new();
    private readonly TabControl _tabs = new();
    private readonly TabPage _editorPage = new("Editor");
    private readonly Button _replace = new();
    private readonly Button _keep = new();
    private readonly Button _save = new();
    private readonly int _currentLineCount;
    private readonly string? _suggestedPath;
    private readonly string[] _protectedPaths;

    /// <summary>
    /// initialText fills the Editor tab. tagText is the lyrics tag of the song file for the Tags tab, or null if the
    /// file has none. suggestedPath gives the folder and file name that the save dialog proposes, such as the song
    /// path with .txt. The save refuses each of protectedPaths, so that it never writes over the song file and its
    /// tags.
    /// </summary>
    public UnsyncedLyricsDialog(string initialText, string? tagText, int currentLineCount,
        string? suggestedPath = null, params string[] protectedPaths)
    {
        _currentLineCount = currentLineCount;
        _suggestedPath = suggestedPath;
        _protectedPaths = protectedPaths;
        Text = "Unsynced lyrics";
        Width = 560;
        Height = 520;
        MinimumSize = new Size(360, 300);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        var hint = Hint("One lyric line per row. Blank rows and labels such as [Chorus] are skipped. "
                        + "Text with LRC timestamps is imported as LRC.");
        StyleEditor(_text);
        _text.Text = initialText.ReplaceLineEndings("\r\n");
        _text.EmptyUndoBuffer();
        UpdateLineNumberWidth(_text);
        _text.TextChanged += (_, _) =>
        {
            UpdateButtons();
            UpdateLineNumberWidth(_text);
        };

        // The Tags tab shows the lyrics tag as the file holds it. It is read only, so the song file never changes.
        var hasTag = !string.IsNullOrWhiteSpace(tagText);
        var tagsHint = Hint(hasTag
            ? "The lyrics tag of the song file, read only."
            : "The song file has no lyrics tag.");
        StyleEditor(_tags);
        _tags.Text = hasTag ? tagText!.ReplaceLineEndings("\r\n") : "";
        _tags.ReadOnly = true;
        UpdateLineNumberWidth(_tags);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(6),
        };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        _keep.Text = "Keep times";
        _keep.AutoSize = true;
        _keep.DialogResult = DialogResult.No;
        _replace.Text = "Replace";
        _replace.AutoSize = true;
        _replace.DialogResult = DialogResult.Yes;
        buttons.Controls.AddRange(cancel, _keep, _replace);

        // The save button sits at the lower left, apart from the buttons that close the window.
        _save.Text = "Save unsynced lyrics...";
        _save.AutoSize = true;
        _save.Anchor = AnchorStyles.Left;
        _save.Margin = new Padding(9, 9, 3, 9);
        _save.Click += (_, _) => SaveToFile();
        var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, RowCount = 1 };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.Dock = DockStyle.Fill;
        bottom.Controls.Add(_save, 0, 0);
        bottom.Controls.Add(buttons, 1, 0);

        var tagsPage = new TabPage("Tags");
        tagsPage.Controls.Add(Body(_tags));
        tagsPage.Controls.Add(tagsHint);
        _editorPage.Controls.Add(Body(_text));
        _editorPage.Controls.Add(hint);
        // The tab headers are hidden. A "Source:" label and two toggle buttons stand in for them, so that the label can
        // sit before the tabs.
        _tabs.Dock = DockStyle.Fill;
        _tabs.Appearance = TabAppearance.FlatButtons;
        _tabs.ItemSize = new Size(0, 1);
        _tabs.SizeMode = TabSizeMode.Fixed;
        _tabs.TabPages.Add(tagsPage);
        _tabs.TabPages.Add(_editorPage);
        _tabs.SelectedTab = _editorPage;
        _tabs.SelectedIndexChanged += (_, _) => UpdateButtons();
        var tagsTab = SourceButton("Tags", tagsPage, false);
        var editorTab = SourceButton("Editor", _editorPage, true);
        var source = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
        source.Controls.Add(new Label
        {
            Text = "Source:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 0, 6, 0),
        });
        source.Controls.Add(tagsTab);
        source.Controls.Add(editorTab);
        var frame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 6, 6, 0) };
        frame.Controls.Add(_tabs);
        frame.Controls.Add(source);
        Controls.Add(frame);
        Controls.Add(bottom);
        CancelButton = cancel;
        UpdateButtons();
    }

    public string LyricsText => _text.Text;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _text.GotoPosition(0);
        _text.Focus();
    }

    /// <summary>A toggle button that shows its page. The buttons of one panel act as one group.</summary>
    private RadioButton SourceButton(string text, TabPage page, bool selected)
    {
        var button = new RadioButton
        {
            Text = text,
            Appearance = Appearance.Button,
            AutoSize = true,
            Checked = selected,
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(0, 0, 2, 0),
            Padding = new Padding(6, 0, 6, 0),
        };
        button.CheckedChanged += (_, _) =>
        {
            if (button.Checked) _tabs.SelectedTab = page;
        };
        return button;
    }

    private static Label Hint(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Top,
        AutoSize = false,
        Height = 36,
        Padding = new Padding(6, 6, 6, 0),
    };

    private static Panel Body(Control content)
    {
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 6, 6) };
        body.Controls.Add(content);
        return body;
    }

    /// <summary>Plain text in Consolas with a line number margin and CRLF line ends.</summary>
    private static void StyleEditor(Scintilla editor)
    {
        editor.Dock = DockStyle.Fill;
        editor.BorderStyle = ScintillaNET.BorderStyle.FixedSingle;
        editor.WrapMode = WrapMode.None;
        editor.EolMode = Eol.CrLf;
        editor.PasteConvertEndings = true;
        editor.Styles[Style.Default].Font = "Consolas";
        editor.Styles[Style.Default].Size = 10;
        editor.StyleClearAll();
        editor.Margins[0].Type = MarginType.Number;
        for (var i = 1; i < editor.Margins.Count; i++) editor.Margins[i].Width = 0;
    }

    /// <summary>Sizes the line number margin for the digits of the line count, with at least three digits.</summary>
    private static void UpdateLineNumberWidth(Scintilla editor)
    {
        var digits = Math.Max(3,
            editor.Lines.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
        editor.Margins[0].Width = editor.TextWidth(Style.LineNumber, new string('9', digits + 1));
    }

    /// <summary>
    /// Writes the text as shown to a separate text file: CRLF line ends, UTF-8 without a byte order mark. The song
    /// file and its tags never change. The window stays open.
    /// </summary>
    private void SaveToFile() =>
        UnsyncedLyricsFile.Save(this, "Save unsynced lyrics", _text.Text, _suggestedPath, _protectedPaths);

    private void UpdateButtons()
    {
        var text = _text.Text;
        // The buttons act on the Editor tab, so they are off while the Tags tab shows.
        var editor = _tabs.SelectedTab == _editorPage;
        _save.Enabled = editor && text.Length > 0;
        var timestamps = LyricText.HasTimestamps(text);
        _replace.Enabled = editor && (timestamps || LyricText.Lines(text).Count > 0);
        // "Keep times" counts every row, blank and label rows included, because the box shows one row per line.
        var rows = LyricText.Rows(text).Count;
        _keep.Enabled = editor && !timestamps && rows > 0 && rows == _currentLineCount;
    }
}
