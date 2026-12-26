// A time signature such as 4/4 or 6/8. Beats sets the bar length of the beat grid. The BPM counts notes of Unit.
using System.Globalization;

namespace LrcEditor.Core;

public sealed record TimeSignature
{
    public const int MAX_BEATS = 32;
    private static readonly int[] UNITS = [1, 2, 4, 8, 16, 32];

    public static readonly TimeSignature DEFAULT = new(4, 4);

    public TimeSignature(int beats, int unit)
    {
        if (beats is < 1 or > MAX_BEATS)
            throw new ArgumentOutOfRangeException(nameof(beats), beats, $"Beats must be 1 to {MAX_BEATS}.");
        if (!UNITS.Contains(unit))
            throw new ArgumentOutOfRangeException(nameof(unit), unit, "The note value must be 1, 2, 4, 8, 16 or 32.");
        Beats = beats;
        Unit = unit;
    }

    public int Beats { get; }

    public int Unit { get; }

    public static bool IsValid(int beats, int unit) => beats is >= 1 and <= MAX_BEATS && UNITS.Contains(unit);

    /// <summary>Reads "beats/unit", for example "6/8". Spaces around the numbers are allowed.</summary>
    public static bool TryParse(string? text, out TimeSignature signature)
    {
        signature = DEFAULT;
        var parts = (text ?? "").Split('/');
        if (parts.Length != 2) return false;
        if (!int.TryParse(parts[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var beats)) return false;
        if (!int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var unit)) return false;
        if (!IsValid(beats, unit)) return false;
        signature = new TimeSignature(beats, unit);
        return true;
    }

    public override string ToString() => $"{Beats}/{Unit}";
}
