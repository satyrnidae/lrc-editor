// Lyric table. DataGridView takes Shift+Space to select the current row, also while a cell is in edit mode, so the
// cell editor never gets the space. This grid sends Shift+Space to the cell editor while a cell is in edit mode.
// It also highlights the words at the playhead in a line with word timings.
using System.ComponentModel;
using LrcEditor.Core;

namespace LrcEditor;

public sealed class LyricGrid : DataGridView
{
    private const int WM_KEY_DOWN = 0x0100;
    private const int WM_KEY_UP = 0x0101;
    private const int WM_CHAR = 0x0102;
    private const int TEXT_COLUMN = 1;

    // The place of the text in a text cell, as DataGridViewTextBoxCell draws it.
    private const int TEXT_TOP = 2;
    private const int TEXT_BOTTOM = 1;
    private const int GRID_LINE = 1;

    /// <summary>The part of the TextRenderer padding that is on the left side of a text.</summary>
    private const double LEFT_PADDING_SHARE = 0.4;

    private const TextFormatFlags TEXT_FLAGS = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    private (int Row, WordSpan Words)? _playedWords;

    /// <summary>The row and the place of the words at the playhead. Null highlights no words.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public (int Row, WordSpan Words)? PlayedWords
    {
        get => _playedWords;
        set
        {
            if (_playedWords == value) return;
            var old = _playedWords;
            _playedWords = value;
            Repaint(old);
            Repaint(value);
        }
    }

    private void Repaint((int Row, WordSpan Words)? words)
    {
        if (words is var (row, _) && row < RowCount) InvalidateCell(TEXT_COLUMN, row);
    }

    /// <summary>
    /// Draws the cell as usual, then draws the played words again in the selection colors. In a selected row, the two
    /// selection colors change places.
    /// </summary>
    protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
    {
        base.OnCellPainting(e);
        if (e.Handled || e.ColumnIndex != TEXT_COLUMN || _playedWords is not var (row, words) || row != e.RowIndex
            || e.Graphics is not { } g || e.CellStyle is not { Font: { } font } style
            || e.FormattedValue is not string text || words.End > text.Length
            || (IsCurrentCellInEditMode && CurrentCellAddress == new Point(e.ColumnIndex, e.RowIndex))) return;
        e.Paint(e.CellBounds, DataGridViewPaintParts.All);
        e.Handled = true;

        var cell = e.CellBounds;
        var bounds = new Rectangle(cell.X, cell.Y + TEXT_TOP, cell.Width - GRID_LINE,
            cell.Height - GRID_LINE - TEXT_TOP - TEXT_BOTTOM);
        var left = bounds.X + LeftPadding(font);
        var from = left + TextWidth(text[..words.Start], font);
        var to = left + TextWidth(text[..words.End], font);
        var box = Rectangle.Intersect(Rectangle.FromLTRB(from - 1, cell.Y, to + 1, cell.Bottom - GRID_LINE),
            new Rectangle(cell.X, cell.Y, bounds.Width, cell.Height));
        box.Intersect(e.ClipBounds);
        if (box.Width <= 0 || box.Height <= 0) return;

        var selected = e.State.HasFlag(DataGridViewElementStates.Selected);
        using var fill = new SolidBrush(selected ? style.SelectionForeColor : style.SelectionBackColor);
        g.FillRectangle(fill, box);
        var clip = g.Clip;
        g.SetClip(box);
        TextRenderer.DrawText(g, text, font, bounds, selected ? style.SelectionBackColor : style.SelectionForeColor,
            TEXT_FLAGS | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
            | TextFormatFlags.PreserveGraphicsClipping);
        g.Clip = clip;
    }

    private static int TextWidth(string text, Font font) => text.Length == 0 ? 0
        : TextRenderer.MeasureText(text, font, Size.Empty, TEXT_FLAGS | TextFormatFlags.NoPadding).Width;

    private static int LeftPadding(Font font) =>
        (int)Math.Round((TextRenderer.MeasureText("x", font, Size.Empty, TEXT_FLAGS).Width - TextWidth("x", font))
                        * LEFT_PADDING_SHARE);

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
