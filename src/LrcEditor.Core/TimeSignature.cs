// A time signature such as 4/4 or 6/8. Beats sets the bar length of the beat grid. The BPM counts notes of Unit.
namespace LrcEditor.Core;

public sealed record TimeSignature
{
    /// <summary>The smallest beats and note value.</summary>
    public const int MIN = 1;

    /// <summary>The largest beats and note value.</summary>
    public const int MAX = 24;

    public static readonly TimeSignature DEFAULT = new(4, 4);

    public TimeSignature(int beats, int unit)
    {
        if (!InRange(beats))
            throw new ArgumentOutOfRangeException(nameof(beats), beats, $"Beats must be {MIN} to {MAX}.");
        if (!InRange(unit))
            throw new ArgumentOutOfRangeException(nameof(unit), unit, $"The note value must be {MIN} to {MAX}.");
        Beats = beats;
        Unit = unit;
    }

    public int Beats { get; }

    public int Unit { get; }

    /// <summary>True if the beats and the note value are both from MIN to MAX.</summary>
    public static bool IsValid(int beats, int unit) => InRange(beats) && InRange(unit);

    private static bool InRange(int value) => value is >= MIN and <= MAX;

    public override string ToString() => $"{Beats}/{Unit}";
}
