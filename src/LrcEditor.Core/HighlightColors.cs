// Editor highlight colors made from the system highlight color, so that highlights follow the user's Windows colors.
using System.Drawing;

namespace LrcEditor.Core;

public static class HighlightColors
{
    /// <summary>The share of the highlight color in the current-line tint. The rest is the window color.</summary>
    private const double CURRENT_LINE_AMOUNT = 0.25;

    /// <summary>The share of white in the played waveform color, which is drawn on a dark background.</summary>
    private const double PLAYED_LIGHTEN = 0.3;

    /// <summary>Blends each channel from <paramref name="from"/> to <paramref name="to"/>. Amount 0 is from.</summary>
    public static Color Mix(Color from, Color to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));

        int Channel(int a, int b) => (int)Math.Round(a + (b - a) * amount, MidpointRounding.AwayFromZero);
    }

    /// <summary>The background of the lyric line at the playhead: a light tint of the highlight color.</summary>
    public static Color CurrentLine(Color window, Color highlight) => Mix(window, highlight, CURRENT_LINE_AMOUNT);

    /// <summary>The played part of the waveform: a brighter variant of the highlight color.</summary>
    public static Color Played(Color highlight) => Mix(highlight, Color.White, PLAYED_LIGHTEN);
}
