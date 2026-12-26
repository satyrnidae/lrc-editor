// Modal progress window for a background job that the user waits for. The owner closes it with Finish when the job
// ends. Cancel closes it with DialogResult.Cancel; the job itself goes on.
namespace LrcEditor;

public sealed class ProgressSplash : Form
{
    private const int STEPS = 1000;

    private readonly ProgressBar _bar = new() { Maximum = STEPS, Dock = DockStyle.Top, Height = 22 };

    public ProgressSplash(string title, string message)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = false;
        ClientSize = new Size(360, 110);
        Padding = new Padding(12);

        var label = new Label { Text = message, Dock = DockStyle.Top, Height = 28 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true,
        };
        buttons.Controls.Add(cancel);
        CancelButton = cancel;

        Controls.Add(buttons);
        Controls.Add(_bar);
        Controls.Add(label);
    }

    /// <summary>Sets the bar to a fraction from 0 to 1.</summary>
    public void SetProgress(double fraction) => _bar.Value = (int)Math.Round(Math.Clamp(fraction, 0, 1) * STEPS);

    /// <summary>Closes the window with DialogResult.OK.</summary>
    public void Finish()
    {
        if (IsDisposed || !Visible) return;
        DialogResult = DialogResult.OK;
    }
}
