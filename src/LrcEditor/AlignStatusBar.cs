// Status bar for lyric alignment: a message, an optional progress bar and one action link (Cancel, Download, ...).
namespace LrcEditor;

public sealed class AlignStatusBar : StatusStrip
{
    private readonly ToolStripStatusLabel _message = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripProgressBar _progress = new() { Width = 160, Maximum = 1000, Visible = false };
    private readonly ToolStripStatusLabel _link = new() { IsLink = true, Visible = false };
    private Action? _linkAction;

    public AlignStatusBar()
    {
        SizingGrip = false;
        Items.AddRange([_message, _progress, _link]);
        _link.Click += (_, _) => _linkAction?.Invoke();
    }

    public void ShowProgress(string stage, double fraction, Action cancel)
    {
        _message.Text = stage + "...";
        _progress.Value = (int)Math.Clamp(fraction * 1000, 0, 1000);
        _progress.Visible = true;
        SetLink("Cancel", cancel);
    }

    public void ShowMessage(string text, string? linkText = null, Action? link = null)
    {
        _message.Text = text;
        _progress.Visible = false;
        SetLink(linkText, link);
    }

    public void Clear() => ShowMessage("");

    private void SetLink(string? text, Action? action)
    {
        _linkAction = action;
        _link.Text = text ?? "";
        _link.Visible = text is not null && action is not null;
    }
}
