// Free-form text box for plain lyrics. "Replace and align" turns the text into lines with guessed times; "Keep times"
// changes only the text of the existing lines when the line count matches.
using LrcEditor.Core;

namespace LrcEditor;

public sealed class UnsyncedLyricsDialog : Form
{
    private readonly TextBox _text = new();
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

        _text.Multiline = true;
        _text.AcceptsReturn = true;
        _text.AcceptsTab = false;
        _text.ScrollBars = ScrollBars.Both;
        _text.WordWrap = false;
        _text.Dock = DockStyle.Fill;
        _text.Text = initialText.ReplaceLineEndings(Environment.NewLine);
        _text.TextChanged += (_, _) => UpdateButtons();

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
        _replace.Text = "Replace and align";
        _replace.AutoSize = true;
        _replace.DialogResult = DialogResult.Yes;
        buttons.Controls.AddRange([cancel, _keep, _replace]);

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
        _text.Select(0, 0);
        _text.Focus();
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
