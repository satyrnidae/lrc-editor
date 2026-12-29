// The speed steps of the transport slider, and the conversion from played output time to song time.
using System.Globalization;

namespace LrcEditor.Core;

public static class PlaybackSpeed
{
    /// <summary>The slider positions, slowest first.</summary>
    public static IReadOnlyList<double> Steps { get; } = [0.25, 0.5, 1.0, 2.0];

    /// <summary>The slider position of normal speed.</summary>
    public const int NORMAL_INDEX = 2;

    /// <summary>True if two speeds differ by less than a rounding error.</summary>
    public static bool Same(double a, double b) => Math.Abs(a - b) < 1e-9;

    /// <summary>The slider position of a speed. A speed that is not a step gives normal speed.</summary>
    public static int IndexOf(double speed)
    {
        for (var i = 0; i < Steps.Count; i++)
            if (Same(Steps[i], speed)) return i;
        return NORMAL_INDEX;
    }

    /// <summary>The text next to the slider, for example "0.5x".</summary>
    public static string Label(double speed) => speed.ToString("0.##", CultureInfo.InvariantCulture) + "x";

    /// <summary>
    /// Song time in ms for a count of played output bytes. One output second holds speed song seconds, so 0.5 gives
    /// half the time of normal speed. A rate of 0 gives 0.
    /// </summary>
    public static long SongMs(long outputBytes, int bytesPerSecond, double speed) =>
        bytesPerSecond <= 0 ? 0 : (long)(outputBytes * 1000.0 * speed / bytesPerSecond);
}
