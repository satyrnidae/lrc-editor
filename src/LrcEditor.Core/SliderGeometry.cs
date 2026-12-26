// Maps between slider values and x positions on a horizontal track, for the toolbar sliders.
namespace LrcEditor.Core;

public static class SliderGeometry
{
    /// <summary>
    /// The value nearest to x on a track that starts at left and is width pixels long. Positions outside the track
    /// give the end values. An empty range gives min.
    /// </summary>
    public static int ValueAt(int x, int left, int width, int min, int max)
    {
        if (max <= min || width <= 0) return min;
        var fraction = Math.Clamp((x - left) / (double)width, 0, 1);
        return min + (int)Math.Round(fraction * (max - min), MidpointRounding.AwayFromZero);
    }

    /// <summary>The x position of a value on the track. Values outside the range give the track ends.</summary>
    public static int XOf(int value, int left, int width, int min, int max)
    {
        if (max <= min) return left;
        var fraction = Math.Clamp((value - min) / (double)(max - min), 0, 1);
        return left + (int)Math.Round(fraction * width, MidpointRounding.AwayFromZero);
    }
}
