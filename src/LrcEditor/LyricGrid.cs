// Lyric table. DataGridView takes Shift+Space to select the current row, also while a cell is in edit mode, so the
// cell editor never gets the space. This grid sends Shift+Space to the cell editor while a cell is in edit mode.
namespace LrcEditor;

public sealed class LyricGrid : DataGridView
{
    private const int WM_KEY_DOWN = 0x0100;
    private const int WM_KEY_UP = 0x0101;
    private const int WM_CHAR = 0x0102;

    protected override bool ProcessKeyPreview(ref Message m)
    {
        if (EditingControl is not null && m.Msg is WM_KEY_DOWN or WM_KEY_UP or WM_CHAR &&
            (Keys)(int)m.WParam.ToInt64() == Keys.Space && (ModifierKeys & (Keys.Control | Keys.Alt)) == 0)
        {
            // False lets the editing control handle the key itself.
            return false;
        }
        return base.ProcessKeyPreview(ref m);
    }
}
