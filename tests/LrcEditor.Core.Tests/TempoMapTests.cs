// Tests for TempoMap: grid points at the section borders, and the edits of the section list.

namespace LrcEditor.Core.Tests;

public sealed class TempoMapTests
{
    // Beats at 0, 500 ... 9500, then a new tempo from 10200: beats at 10200, 10800, 11400 ...
    private static readonly TempoMap M = new([new TempoSection(0, 120, 0), new TempoSection(10200, 100, 10200)]);

    [Theory]
    [InlineData(120, 250)]
    [InlineData(140.3, 17.6)]
    public void OneSection_EqualsBeatGrid(double bpm, double offset)
    {
        var grid = new BeatGrid(bpm, offset);
        var map = new TempoMap(bpm, offset);
        Assert.Equal(grid.Beats(20000), map.Beats(20000));
        Assert.Equal(grid.Subdivisions(20000, 0.25), map.Subdivisions(20000, 0.25));
        for (var ms = -700; ms < 5000; ms += 37)
        {
            Assert.Equal(grid.Nearest(ms, 0.25), map.Nearest(ms, 0.25));
            Assert.Equal(grid.Next(ms, 0.25), map.Next(ms, 0.25));
            Assert.Equal(grid.Previous(ms, 0.25), map.Previous(ms, 0.25));
        }
    }

    [Theory]
    [InlineData(10199, 0)]
    [InlineData(10200, 1)]
    [InlineData(-5, 0)]
    public void IndexAt_StartBelongsToTheNewSection(long ms, int index) => Assert.Equal(index, M.IndexAt(ms));

    [Fact]
    public void Beats_ChangeAtTheBorder()
    {
        var beats = M.Beats(11500).Where(b => b.Ms > 9000).ToList();
        Assert.Equal([9500L, 10000, 10200, 10800, 11400], beats.Select(b => b.Ms));
        Assert.Equal([false, true, true, false, false], beats.Select(b => b.IsBar));
    }

    [Fact]
    public void Subdivisions_ChangeAtTheBorder() =>
        Assert.Equal([9750L, 10500, 11100], M.Subdivisions(11300, 0.5).Where(ms => ms > 9500));

    [Theory]
    [InlineData(10000, 10200)]
    [InlineData(10199, 10200)]
    [InlineData(10200, 10800)]
    public void Next_CrossesTheBorder(long ms, long expected) => Assert.Equal(expected, M.Next(ms, 1));

    [Theory]
    [InlineData(10800, 10200)]
    [InlineData(10200, 10000)]
    [InlineData(10100, 10000)]
    public void Previous_CrossesTheBorder(long ms, long expected) => Assert.Equal(expected, M.Previous(ms, 1));

    [Theory]
    [InlineData(10090, 10000)]
    [InlineData(10110, 10200)]
    [InlineData(10190, 10200)]
    [InlineData(10210, 10200)]
    public void Nearest_UsesThePointsOfBothSections(long ms, long expected) => Assert.Equal(expected, M.Nearest(ms, 1));

    [Fact]
    public void Steps_CrossASectionWithoutAGridPoint()
    {
        // The middle section is shorter than its bar, and beat 1 lies outside it.
        var map = new TempoMap([new TempoSection(0, 120, 0), new TempoSection(2100, 120, 1900),
            new TempoSection(3900, 120, 5000)]);
        Assert.Equal(5000, map.Next(2100, 4));
        Assert.Equal(2000, map.Previous(4000, 4));
        Assert.Equal(2000, map.Nearest(2200, 4));
    }

    [Fact]
    public void FractionalPoints_AreNeitherLostNorRepeated()
    {
        // Every step list must equal the drawn grid, also where a point rounds onto a border.
        var map = new TempoMap([new TempoSection(0, 140, 0), new TempoSection(3000, 133.33, 3000.4),
            new TempoSection(7000, 90.1, 6999.6)]);
        List<long> drawn = [.. map.Beats(12000).Select(b => b.Ms).Concat(map.Subdivisions(12000, 0.25)).Order()];
        List<long> forward = [0];
        while (map.Next(forward[^1], 0.25) is var next && next <= 12000) forward.Add(next);
        List<long> back = [forward[^1]];
        while (back[^1] > 0) back.Add(map.Previous(back[^1], 0.25));
        Assert.Equal(drawn, forward);
        Assert.Equal(drawn, Enumerable.Reverse(back));
        foreach (var ms in drawn) Assert.Equal(ms, map.Nearest(ms, 0.25));
    }

    [Fact]
    public void BeatsBetween_Buffers_GiveEachBeatOnce()
    {
        List<double> parts = [];
        for (var from = 0; from < 12000; from += 33)
            parts.AddRange(M.BeatsBetween(from, from + 33).Select(b => b.Ms));
        Assert.Equal(M.BeatsBetween(0, parts[^1] + 1).Select(b => b.Ms), parts);
    }

    [Fact]
    public void Split_KeepsBpmAndPutsBeatOneThere()
    {
        var map = M.Split(5100);
        Assert.Equal([new TempoSection(0, 120, 0), new TempoSection(5100, 120, 5100),
            new TempoSection(10200, 100, 10200)], map.Sections);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(10200)]
    public void Split_AtASectionStart_ChangesNothing(long ms) => Assert.Same(M, M.Split(ms));

    [Theory]
    [InlineData(2960)]
    [InlineData(3000)]
    [InlineData(3200)]
    public void RestartBar_DroppedBeats_CountsFromTheNearestBeat(long playhead)
    {
        // 4/4 at 120 BPM. The bar at 2000 has only 2 beats.
        var map = new TempoMap(120, 0).RestartBar(playhead);

        Assert.Equal([new TempoSection(0, 120, 0), new TempoSection(3000, 120, 3000, true)], map.Sections);
        Assert.Equal([0L, 2000, 3000, 5000], map.Beats(6000).Where(b => b.IsBar).Select(b => b.Ms));
        Assert.Equal(3000, map.Next(2000, 4));
        Assert.Equal(2000, map.Previous(3000, 4));
    }

    [Fact]
    public void RestartBar_BeatBeforeZeroThatEndsInHalf_BecomesBeatOne()
    {
        // A beat is 468.75 ms. The closest beat to 0 is at -233.5, which rounds to -234.
        var map = new TempoMap(128, 704).RestartBar(0);
        Assert.Equal([new TempoSection(0, 128, -233.5)], map.Sections);
    }

    [Fact]
    public void RestartBar_KeepsThePulse()
    {
        // The beats fall between whole ms. A rounded start would move all later beats.
        var map = new TempoMap(133.7, 17.3);
        var restarted = map.RestartBar(40000);

        Assert.Equal(2, restarted.Sections.Count);
        Assert.Equal(map.Beats(300000).Select(b => b.Ms), restarted.Beats(300000).Select(b => b.Ms));
    }

    [Fact]
    public void RestartBar_AddedBeats_GiveAFullBarAndAShortBar()
    {
        // The songwriter plays 6 beats from 2000 on. The grid shows them as 4 and 2 beats.
        var map = new TempoMap(120, 0).RestartBar(5000);
        Assert.Equal([0L, 2000, 4000, 5000, 7000], map.Beats(7000).Where(b => b.IsBar).Select(b => b.Ms));
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(2100)]
    [InlineData(10200)]
    public void RestartBar_OnABarStart_ChangesNothing(long ms) => Assert.Same(M, M.RestartBar(ms));

    [Fact]
    public void RestartBar_OnTheFirstBeatOfASection_MovesBeatOneOnly()
    {
        var map = new TempoMap([new TempoSection(0, 120, 1250), new TempoSection(10200, 100, 10800)]);
        Assert.Equal([new TempoSection(0, 120, 250), new TempoSection(10200, 100, 10800)],
            map.RestartBar(100).Sections);
        Assert.Equal([new TempoSection(0, 120, 1250), new TempoSection(10200, 100, 10200)],
            map.RestartBar(10250).Sections);
    }

    [Fact]
    public void WithBpm_ChangesTheBarRestartsToo_ButNoOtherSection()
    {
        var map = M.RestartBar(3000).RestartBar(6500);
        foreach (var index in new[] { 0, 1, 2 })
            Assert.Equal([121.0, 121, 121, 100], map.WithBpm(index, 121).Sections.Select(s => s.Bpm));
        Assert.Equal([120.0, 120, 120, 90], map.WithBpm(3, 90).Sections.Select(s => s.Bpm));
    }

    [Fact]
    public void WithBpm_AfterSplit_ChangesOnlyTheNewSection() =>
        Assert.Equal([120.0, 140, 100], M.Split(5000).WithBpm(1, 140).Sections.Select(s => s.Bpm));

    [Fact]
    public void Remove_SectionBeforeARestart_MakesItAPlainSection()
    {
        var map = M.RestartBar(12000).Remove(1);
        Assert.Equal([120.0, 100], map.Sections.Select(s => s.Bpm));
        Assert.False(map.Sections[1].RestartsBar);
    }

    [Fact]
    public void SplitRange_ReturnsToTheOldGridAtTheEnd()
    {
        var map = new TempoMap(120, 0);
        var ranged = map.SplitRange(3250, 7250, 60000);

        Assert.Equal([new TempoSection(0, 120, 0), new TempoSection(3250, 120, 3250), new TempoSection(7250, 120, 0)],
            ranged.Sections);
        Assert.Equal(map.Beats(60000).Where(b => b.Ms >= 7250), ranged.Beats(60000).Where(b => b.Ms >= 7250));
        Assert.Equal([120.0, 90, 120], ranged.WithBpm(1, 90).Sections.Select(s => s.Bpm));
    }

    [Fact]
    public void SplitRange_ThenRemove_GivesTheOldGrid()
    {
        Assert.Equal(M.Sections, M.SplitRange(3000, 7000, 60000).Remove(1).Sections);
        Assert.Equal(M.Sections, M.SplitRange(3000, 7000, 60000).WithBpm(1, 90).Remove(1).Sections);
    }

    [Fact]
    public void SplitRange_OverABorder_ReturnsToTheSectionAtTheEnd() =>
        Assert.Equal([new TempoSection(0, 120, 0), new TempoSection(9000, 120, 9000),
            new TempoSection(12000, 100, 10200)], M.SplitRange(9000, 12000, 60000).Sections);

    [Fact]
    public void SplitRange_EndsOnASectionStart_KeepsThatSection() =>
        Assert.Equal([new TempoSection(0, 120, 0), new TempoSection(9000, 120, 9000),
            new TempoSection(10200, 100, 10200)], M.SplitRange(9000, 10200, 60000).Sections);

    [Fact]
    public void SplitRange_EndsInABarRestart_ReturnIsAPlainSection()
    {
        var map = new TempoMap(120, 0).RestartBar(5000).SplitRange(3000, 7000, 60000);
        Assert.Equal(new TempoSection(7000, 120, 5000), map.Sections[2]);
    }

    [Fact]
    public void SplitRange_AtTheSongEdges()
    {
        Assert.Equal([new TempoSection(0, 120, 0), new TempoSection(4000, 120, 0),
            new TempoSection(10200, 100, 10200)], M.SplitRange(-5, 4000, 60000).Sections);
        Assert.Equal([new TempoSection(0, 120, 0), new TempoSection(4000, 120, 4000)],
            M.SplitRange(4000, 60000, 60000).Sections);
    }

    [Fact]
    public void SplitRange_Empty_ChangesNothing() => Assert.Same(M, M.SplitRange(3000, 3000, 60000));

    [Fact]
    public void RestartBar_ThenRemove_GivesTheOldGrid()
    {
        var map = new TempoMap(120, 0);
        Assert.Equal(map.Sections, map.RestartBar(3000).Remove(1).Sections);
    }

    [Fact]
    public void Remove_SecondSection_FirstGrows() =>
        Assert.Equal([new TempoSection(0, 120, 0)], M.Remove(1).Sections);

    [Fact]
    public void Remove_FirstSection_NextStartsAtZero() =>
        Assert.Equal([new TempoSection(0, 100, 10200)], M.Remove(0).Sections);

    [Fact]
    public void Remove_OnlySection_Stays()
    {
        var map = new TempoMap(120, 0);
        Assert.Same(map, map.Remove(0));
    }

    [Fact]
    public void Edits_ChangeOneSectionAndKeepTheBar()
    {
        var map = M.WithBeatsPerBar(3).WithBpm(1, 90).WithOffset(0, 40);
        Assert.Equal([new TempoSection(0, 120, 40), new TempoSection(10200, 90, 10200)], map.Sections);
        Assert.Equal(3, map.BeatsPerBar);
    }

    [Fact]
    public void ShortestBeatMs_UsesOnlyTheVisibleSections()
    {
        Assert.Equal(500, M.ShortestBeatMs(0, 20000), 6);
        Assert.Equal(600, M.ShortestBeatMs(11000, 20000), 6);
    }

    [Fact]
    public void Ctor_RejectsBadLists()
    {
        Assert.Throws<ArgumentException>(() => new TempoMap([]));
        Assert.Throws<ArgumentException>(() =>
            new TempoMap([new TempoSection(0, 120, 0), new TempoSection(50, 120, 0), new TempoSection(50, 120, 0)]));
    }
}
