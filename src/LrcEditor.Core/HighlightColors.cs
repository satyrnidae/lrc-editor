// Editor highlight colors made from one highlight color: the color from the options, or the Windows color.
using System.Drawing;

namespace LrcEditor.Core;

public static class HighlightColors
{
    /// <summary>The share of the highlight color in the current-line tint. The rest is the window color.</summary>
    private const double CURRENT_LINE_AMOUNT = 0.25;

    /// <summary>The share of the highlight color in a pressed button. The rest is the window color.</summary>
    private const double PRESSED_AMOUNT = 0.45;

    /// <summary>The lowest contrast for white text. Below it, black has a contrast above 5.</summary>
    private const double MIN_WHITE_CONTRAST = 4;

    /// <summary>The share of white in the played waveform color, which is drawn on a dark background.</summary>
    private const double PLAYED_LIGHTEN = 0.3;

    /// <summary>The share of black in the color of a text that the table does not edit.</summary>
    private const double LOCKED_DARKEN = 0.5;

    /// <summary>Blends each channel from <paramref name="from"/> to <paramref name="to"/>. Amount 0 is from.</summary>
    public static Color Mix(Color from, Color to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));

        int Channel(int a, int b) => (int)Math.Round(a + (b - a) * amount, MidpointRounding.AwayFromZero);
    }

    /// <summary>The background of the lyric line at the playhead: a light tint of the highlight color.</summary>
    public static Color CurrentLine(Color window, Color highlight) => Mix(window, highlight, CURRENT_LINE_AMOUNT);

    /// <summary>The background of a pressed toolbar button: a stronger tint than the current line.</summary>
    public static Color Pressed(Color window, Color highlight) => Mix(window, highlight, PRESSED_AMOUNT);

    /// <summary>White if its contrast (WCAG) on the background is high enough, else black.</summary>
    public static Color TextOn(Color background)
    {
        var luminance = 0.2126 * Linear(background.R) + 0.7152 * Linear(background.G) + 0.0722 * Linear(background.B);
        return 1.05 / (luminance + 0.05) >= MIN_WHITE_CONTRAST ? Color.White : Color.Black;

        static double Linear(byte channel)
        {
            var c = channel / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
    }

    /// <summary>The color of a text that the table does not edit: a dark variant of the highlight color.</summary>
    public static Color Locked(Color highlight) => Mix(highlight, Color.Black, LOCKED_DARKEN);

    /// <summary>The played part of the waveform: a brighter variant of the highlight color.</summary>
    public static Color Played(Color highlight) => Mix(highlight, Color.White, PLAYED_LIGHTEN);
}
