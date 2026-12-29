// A time signature such as 4/4 or 6/8. Beats sets the bar length of the beat grid. The BPM counts notes of Unit.
namespace LrcEditor.Core;

public sealed record TimeSignature
{
    /// <summary>The smallest beats and note value.</summary>
    public const int MIN = 1;

    public const int MAX_BEATS = 100;

    /// <summary>The largest note value.</summary>
    public const int MAX_UNIT = 24;

    public static readonly TimeSignature DEFAULT = new(4, 4);

    public TimeSignature(int beats, int unit)
    {
        if (beats is < MIN or > MAX_BEATS)
            throw new ArgumentOutOfRangeException(nameof(beats), beats, $"Beats must be {MIN} to {MAX_BEATS}.");
        if (unit is < MIN or > MAX_UNIT)
            throw new ArgumentOutOfRangeException(nameof(unit), unit, $"The note value must be {MIN} to {MAX_UNIT}.");
        Beats = beats;
        Unit = unit;
    }

    public int Beats { get; }

    public int Unit { get; }

    /// <summary>True if the beats and the note value are both in their range.</summary>
    public static bool IsValid(int beats, int unit) => beats is >= MIN and <= MAX_BEATS && unit is >= MIN and <= MAX_UNIT;

    public override string ToString() => $"{Beats}/{Unit}";
}
