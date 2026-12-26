// Tests for BeatGrid: nearest, next and previous grid points, beat listing, input checks.

namespace LrcEditor.Core.Tests;

public sealed class BeatGridTests
{
    // 120 BPM with offset 250 gives a 500 ms beat.
    private static readonly BeatGrid G = new(120, 250);

    [Fact] public void BeatMs_IsSixtyThousandOverBpm() => Assert.Equal(500, G.BeatMs, 6);

    [Fact] public void Nearest_Beat() => Assert.Equal(750, G.Nearest(700, 1));

    [Fact] public void Nearest_HalfBeat() => Assert.Equal(1000, G.Nearest(980, 0.5));

    [Fact] public void Nearest_BeforeOffset_UsesNegativeK() => Assert.Equal(0, G.Nearest(10, 0.5));

    [Fact] public void Next_FromGridPoint_MovesOneStep() => Assert.Equal(875, G.Next(750, 0.25));

    [Fact] public void Previous_FromGridPoint_MovesOneStep() => Assert.Equal(625, G.Previous(750, 0.25));

    [Fact] public void Next_BetweenPoints_GoesToFollowingPoint() => Assert.Equal(875, G.Next(800, 0.25));

    [Fact] public void Previous_BetweenPoints_GoesToPrecedingPoint() => Assert.Equal(750, G.Previous(800, 0.25));

    [Fact]
    public void Next_FractionalStep_DoesNotStick()
    {
        // 140 BPM sixteenth = 107.142... ms. Ten steps must reach 1071 ms.
        var g = new BeatGrid(140, 0);
        long t = 0;
        for (var i = 0; i < 10; i++) t = g.Next(t, 0.25);
        Assert.Equal(1071, t);
    }

    [Fact]
    public void Previous_FractionalStep_DoesNotStick()
    {
        var g = new BeatGrid(140, 0);
        long t = 1071;
        for (var i = 0; i < 10; i++) t = g.Previous(t, 0.25);
        Assert.Equal(0, t);
    }

    [Fact]
    public void Beats_MarksBarsFromOffset()
    {
        var beats = G.Beats(2300).ToList();
        Assert.Equal([250L, 750, 1250, 1750, 2250], beats.Select(b => b.Ms));
        Assert.Equal([true, false, false, false, true], beats.Select(b => b.IsBar));
    }

    [Fact]
    public void Beats_OffsetAfterStart_BarIndexCountsBackward()
    {
        // Offset 1750: beats at 250 (k=-3), 750 (k=-2), 1250 (k=-1), 1750 (k=0, bar).
        var beats = new BeatGrid(120, 1750).Beats(1800).ToList();
        Assert.Equal([250L, 750, 1250, 1750], beats.Select(b => b.Ms));
        Assert.Equal([false, false, false, true], beats.Select(b => b.IsBar));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Ctor_RejectsBadBpm(double bpm) => Assert.Throws<ArgumentOutOfRangeException>(() => new BeatGrid(bpm, 0));
}
