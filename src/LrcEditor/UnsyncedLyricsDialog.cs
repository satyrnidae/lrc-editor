// Free-form text box for plain lyrics. "Replace" turns the text into lines at 0:00.00; "Keep times"
// changes only the text of the existing lines when the line count matches. The editor is a plain-text Scintilla
// control with line numbers, so row numbers match table rows.
using LrcEditor.Core;
using ScintillaNET;

namespace LrcEditor;

public sealed class UnsyncedLyricsDialog : Form
{
    private readonly Scintilla _text = new();
    private readonly Button _replace = new();
    private readonly Button _keep = new();
    private readonly int _currentLineCount;

    public UnsyncedLyricsDialog(string initialText, int currentLineCount)
    {
        _currentLineCount = currentLineCount;
        Text = "Unsynced Lyrics";
        Width = 560;
        Height = 520;
        MinimumSize = new Size(360, 300);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;

        var hint = new Label
        {
            Text = "One lyric line per row. Blank rows and labels such as [Chorus] are skipped. "
                   + "Text with LRC timestamps is imported as LRC.",
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 36,
            Padding = new Padding(6, 6, 6, 0),
        };

        _text.Dock = DockStyle.Fill;
        _text.BorderStyle = ScintillaNET.BorderStyle.FixedSingle;
        _text.WrapMode = WrapMode.None;
        _text.EolMode = Eol.CrLf;
        _text.PasteConvertEndings = true;
        _text.Styles[Style.Default].Font = "Consolas";
        _text.Styles[Style.Default].Size = 10;
        _text.StyleClearAll();
        _text.Margins[0].Type = MarginType.Number;
        for (var i = 1; i < _text.Margins.Count; i++) _text.Margins[i].Width = 0;
        _text.Text = initialText.ReplaceLineEndings("\r\n");
        _text.EmptyUndoBuffer();
        UpdateLineNumberWidth();
        _text.TextChanged += (_, _) =>
        {
            UpdateButtons();
            UpdateLineNumberWidth();
        };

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

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 6, 0) };
        body.Controls.Add(_text);
        Controls.Add(body);
        Controls.Add(buttons);
        Controls.Add(hint);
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

    /// <summary>Sizes the line number margin for the digits of the line count, with at least three digits.</summary>
    private void UpdateLineNumberWidth()
    {
        var digits = Math.Max(3, _text.Lines.Count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
        _text.Margins[0].Width = _text.TextWidth(Style.LineNumber, new string('9', digits + 1));
    }

    private void UpdateButtons()
    {
        var text = _text.Text;
        var timestamps = LyricText.HasTimestamps(text);
        _replace.Enabled = timestamps || LyricText.Lines(text).Count > 0;
        // "Keep times" counts every row, blank and label rows included, because the box shows one row per line.
        var rows = LyricText.Rows(text).Count;
        _keep.Enabled = !timestamps && rows > 0 && rows == _currentLineCount;
    }
}
