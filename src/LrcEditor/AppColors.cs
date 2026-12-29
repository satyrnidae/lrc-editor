// The highlight color of the app: the color from Tools > Options, or the Windows highlight color.
using LrcEditor.Core;

namespace LrcEditor;

public static class AppColors
{
    private static Color? _custom;

    /// <summary>True if the color comes from Tools > Options.</summary>
    public static bool IsCustom => _custom is not null;

    public static Color Highlight => _custom ?? SystemColors.Highlight;

    /// <summary>The text color on a highlight background.</summary>
    public static Color HighlightText =>
        _custom is { } color ? HighlightColors.TextOn(color) : SystemColors.HighlightText;

    /// <summary>
    /// Sets the highlight color. Null means the Windows color. The menus and the toolbars change at once. The other
    /// controls read the color when they paint.
    /// </summary>
    public static void SetHighlight(Color? color)
    {
        if (color == _custom) return;
        _custom = color;
        if (color is { } highlight)
            ToolStripManager.Renderer = new ToolStripProfessionalRenderer(new HighlightColorTable(highlight));
        else
            ToolStripManager.RenderMode = ToolStripManagerRenderMode.Professional;
    }

    /// <summary>
    /// Gives the selected cells of a table the highlight color, and the header of a selected row a tint of it. The
    /// column headers do not follow the selection. Windows cannot draw these headers, because it uses its own accent
    /// color.
    /// </summary>
    public static void ApplyTo(DataGridView table)
    {
        table.DefaultCellStyle.SelectionBackColor = Highlight;
        table.DefaultCellStyle.SelectionForeColor = HighlightText;

        table.EnableHeadersVisualStyles = false;
        table.ColumnHeadersBorderStyle = table.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        var tint = HighlightColors.CurrentLine(SystemColors.Window, Highlight);
        SetHeader(table.ColumnHeadersDefaultCellStyle, SystemColors.Window);
        SetHeader(table.RowHeadersDefaultCellStyle, tint);

        static void SetHeader(DataGridViewCellStyle style, Color selected)
        {
            style.BackColor = SystemColors.Window;
            style.ForeColor = style.SelectionForeColor = SystemColors.WindowText;
            style.SelectionBackColor = selected;
        }
    }

    /// <summary>The standard menu and toolbar colors, with tints of the highlight color for the active items.</summary>
    private sealed class HighlightColorTable(Color highlight) : ProfessionalColorTable
    {
        private readonly Color _hot = HighlightColors.CurrentLine(SystemColors.Window, highlight);
        private readonly Color _pressed = HighlightColors.Pressed(SystemColors.Window, highlight);

        public override Color MenuItemSelected => _hot;
        public override Color MenuItemSelectedGradientBegin => _hot;
        public override Color MenuItemSelectedGradientEnd => _hot;
        public override Color MenuItemBorder => highlight;
        public override Color ButtonSelectedGradientBegin => _hot;
        public override Color ButtonSelectedGradientMiddle => _hot;
        public override Color ButtonSelectedGradientEnd => _hot;
        public override Color ButtonSelectedHighlight => _hot;
        public override Color ButtonSelectedBorder => highlight;
        public override Color ButtonSelectedHighlightBorder => highlight;
        public override Color ButtonPressedGradientBegin => _pressed;
        public override Color ButtonPressedGradientMiddle => _pressed;
        public override Color ButtonPressedGradientEnd => _pressed;
        public override Color ButtonPressedHighlight => _pressed;
        public override Color ButtonPressedBorder => highlight;
        public override Color ButtonPressedHighlightBorder => highlight;
        public override Color ButtonCheckedGradientBegin => _hot;
        public override Color ButtonCheckedGradientMiddle => _hot;
        public override Color ButtonCheckedGradientEnd => _hot;
        public override Color ButtonCheckedHighlight => _hot;
        public override Color ButtonCheckedHighlightBorder => highlight;
        public override Color CheckBackground => _hot;
        public override Color CheckSelectedBackground => _pressed;
        public override Color CheckPressedBackground => _pressed;
    }
}
