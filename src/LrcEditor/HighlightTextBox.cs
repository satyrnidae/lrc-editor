// A single-line text box with the selection in the highlight color of the app. Windows draws the selection of a text
// box in the Windows color and has no setting for one control. This box lets Windows draw into a bitmap, changes the
// two selection colors there, and puts the selection on the screen. It colors the words at the playhead the same way.
using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using LrcEditor.Core;

namespace LrcEditor;

public sealed class HighlightTextBox : TextBox
{
    private const int WM_SET_FOCUS = 0x0007;
    private const int WM_KILL_FOCUS = 0x0008;
    private const int WM_SET_TEXT = 0x000C;
    private const int WM_PAINT = 0x000F;
    private const int EM_SET_SEL = 0x00B1;
    private const int EM_REPLACE_SEL = 0x00C2;
    private const int EM_CAN_UNDO = 0x00C6;
    private const int EM_UNDO = 0x00C7;
    private const int WM_KEY_FIRST = 0x0100;
    private const int WM_KEY_LAST = 0x0109;
    private const int WM_TIMER = 0x0113;
    private const int WM_SYSTEM_TIMER = 0x0118;
    private const int WM_MOUSE_FIRST = 0x0200;
    private const int WM_MOUSE_LAST = 0x020E;
    private const int WM_CUT = 0x0300;
    private const int WM_PRINT_CLIENT = 0x0318;
    private const int PRF_CLIENT = 4;
    private const int WM_UNDO = 0x0304;

    private const TextFormatFlags TEXT_FLAGS =
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    /// <summary>The smallest difference of a color channel that tells the text from its background.</summary>
    private const int MIN_CHANNEL_RANGE = 32;

    /// <summary>The columns after the selection that can also have its color.</summary>
    private const int FILL_OVERHANG = 2;

    /// <summary>A normal text pixel can have the selection color by chance. A selection row has more of them.</summary>
    private const int MIN_ROW_SHARE = 4;

    // The drawing sends messages to this box, and those must not draw again.
    private bool _drawing;
    private WordSpan? _played;

    /// <summary>
    /// Replaces the undo of the box. CanRun says if there is a step. Null keeps the undo of
    /// Windows.
    /// </summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public (Func<bool> CanRun, Action Run)? OwnUndo { get; set; }

    protected override void OnTextChanged(EventArgs e)
    {
        // The box then has no step of its own that a Windows key can take back.
        if (OwnUndo is not null && IsHandleCreated) ClearUndo();
        base.OnTextChanged(e);
    }

    /// <summary>The place of the words at the playhead. They get a tint of the highlight color. Null is none.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public WordSpan? Played
    {
        get => _played;
        set
        {
            if (_played == value) return;
            _played = value;
            // Paints at once, so that the box does not show the text without the colors in between.
            Invalidate();
            Update();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (OwnUndo is var (canRun, run) && m.Msg is WM_UNDO or EM_UNDO or EM_CAN_UNDO)
        {
            var can = canRun();
            if (can && m.Msg != EM_CAN_UNDO) run();
            m.Result = can ? 1 : 0;
            return;
        }
        base.WndProc(ref m);
        if (_drawing || !Draws(m.Msg) || !IsHandleCreated) return;
        _drawing = true;
        try
        {
            DrawColors();
        }
        finally
        {
            _drawing = false;
        }
    }

    /// <summary>
    /// True for the messages after which Windows can have drawn the selection, also without WM_PAINT.
    /// </summary>
    private static bool Draws(int message) =>
        message is WM_PAINT or WM_SET_FOCUS or WM_KILL_FOCUS or WM_SET_TEXT or EM_SET_SEL or EM_REPLACE_SEL or EM_UNDO
            or WM_TIMER or WM_SYSTEM_TIMER or (>= WM_KEY_FIRST and <= WM_KEY_LAST)
            or (>= WM_MOUSE_FIRST and <= WM_MOUSE_LAST) or (>= WM_CUT and <= WM_UNDO);

    private void DrawColors()
    {
        // Windows draws its own selection color itself.
        var selected = SelectionLength > 0 && (Focused || !HideSelection);
        if ((_played is null && !(selected && AppColors.IsCustom)) || ClientSize.Width <= 0 || ClientSize.Height <= 0)
            return;
        using var bitmap = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            var dc = g.GetHdc();
            SendMessage(Handle, WM_PRINT_CLIENT, dc, PRF_CLIENT);
            g.ReleaseHdc(dc);
        }
        var box = Recolor(bitmap, selected);
        if (box.IsEmpty) return;

        // The caret must not be on the screen while the box draws over its place.
        var caret = Focused && HideCaret(Handle);
        using (var g = CreateGraphics()) g.DrawImage(bitmap, box, box, GraphicsUnit.Pixel);
        if (caret) ShowCaret(Handle);
    }

    /// <summary>
    /// Gives the selection and the played words their colors. Returns the changed place, or an empty rectangle.
    /// </summary>
    private Rectangle Recolor(Bitmap bitmap, bool selected)
    {
        var size = bitmap.Size;
        var played = _played is { } words
            ? Rectangle.FromLTRB(ColumnOf(words.Start), 0, Math.Max(ColumnOf(words.Start), ColumnOf(words.End)),
                size.Height)
            : Rectangle.Empty;

        var highlight = AppColors.Highlight;
        var both = HighlightColors.Locked(highlight);
        var windowsColors = (SystemColors.Highlight, SystemColors.HighlightText);
        var selectionColors = (highlight, AppColors.HighlightText);
        var boxColors = (BackColor, ForeColor);
        var playedColors = (HighlightColors.Pressed(BackColor, highlight), ForeColor);
        var bothColors = (both, HighlightColors.TextOn(both));

        var data = bitmap.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadWrite,
            PixelFormat.Format32bppRgb);
        try
        {
            var pixels = new int[size.Width * size.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            // Windows can fill one column more than the place of the next character.
            var selection = selected
                ? Find(pixels, size, ColumnOf(SelectionStart),
                    Math.Min(size.Width, ColumnOf(SelectionStart + SelectionLength) + FILL_OVERHANG))
                : Rectangle.Empty;
            var place = selection.IsEmpty ? played : played.IsEmpty ? selection : Rectangle.Union(selection, played);
            for (var y = place.Top; y < place.Bottom; y++)
            for (var x = place.Left; x < place.Right; x++)
            {
                ref var pixel = ref pixels[y * size.Width + x];
                var isPlayed = played.Contains(x, y);
                if (selection.Contains(x, y))
                    pixel = Recolor(pixel, windowsColors, isPlayed ? bothColors : selectionColors);
                else if (isPlayed) pixel = Recolor(pixel, boxColors, playedColors);
            }
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            return place;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>
    /// The column where a character starts, in the box. The end of the text is the end of its last character.
    /// </summary>
    private int ColumnOf(int index)
    {
        var length = TextLength;
        if (length == 0) return 0;
        var x = index < length
            ? GetPositionFromCharIndex(index).X
            : GetPositionFromCharIndex(length - 1).X
              + TextRenderer.MeasureText(Text[^1].ToString(), Font, Size.Empty, TEXT_FLAGS).Width;
        return Math.Clamp(x, 0, ClientSize.Width);
    }

    /// <summary>The rows and columns between left and right that Windows filled with its selection color.</summary>
    private static Rectangle Find(int[] pixels, Size size, int left, int right)
    {
        var fill = SystemColors.Highlight.ToArgb() & 0xFFFFFF;
        int top = -1, bottom = 0, last = 0;
        for (var y = 0; y < size.Height; y++)
        {
            var count = 0;
            var rowLast = 0;
            for (var x = left; x < right; x++)
            {
                if ((pixels[y * size.Width + x] & 0xFFFFFF) != fill) continue;
                count++;
                rowLast = x + 1;
            }
            // The selection can be narrow in a box that is wide, so the row counts up to its own last pixel.
            if (count == 0 || count * MIN_ROW_SHARE < rowLast - left) continue;
            if (top < 0) top = y;
            bottom = y + 1;
            last = Math.Max(last, rowLast);
        }
        return top < 0 ? Rectangle.Empty : Rectangle.FromLTRB(left, top, last, bottom);
    }

    /// <summary>
    /// Moves a pixel from one pair of background and text colors to another. The share of the text color stays, so that
    /// the smooth edges of the letters stay.
    /// </summary>
    private static int Recolor(int pixel, (Color Fill, Color Text) old, (Color Fill, Color Text) colors)
    {
        var color = Color.FromArgb(pixel);
        var (oldFill, oldText) = old;
        var (fill, text) = colors;
        var r = Share(color.R, oldFill.R, oldText.R);
        var g = Share(color.G, oldFill.G, oldText.G);
        var b = Share(color.B, oldFill.B, oldText.B);
        // A channel with the same value in both colors has no share of its own.
        var known = (r is null ? 0 : 1) + (g is null ? 0 : 1) + (b is null ? 0 : 1);
        var mean = known == 0 ? 0 : ((r ?? 0) + (g ?? 0) + (b ?? 0)) / known;
        return Color.FromArgb(Mix(fill.R, text.R, r), Mix(fill.G, text.G, g), Mix(fill.B, text.B, b)).ToArgb();

        static double? Share(int value, int from, int to) =>
            Math.Abs(to - from) < MIN_CHANNEL_RANGE ? null : Math.Clamp((value - from) / (double)(to - from), 0, 1);

        int Mix(int from, int to, double? share) => (int)Math.Round(from + (to - from) * (share ?? mean));
    }

    [DllImport("user32.dll")]
    private static extern bool HideCaret(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool ShowCaret(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
