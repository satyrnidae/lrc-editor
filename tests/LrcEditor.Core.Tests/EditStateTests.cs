// Tests for EditState: two states are equal if their lines, tags and tempo sections are equal.
namespace LrcEditor.Core.Tests;

public sealed class EditStateTests
{
    private static EditState State(TempoMap? grid, params string[] lines)
    {
        var doc = new LyricDocument();
        foreach (var line in lines) doc.Add(1000, line);
        return new EditState(doc.Snapshot(), grid);
    }

    [Fact]
    public void SameAs_ComparesSectionsByValue()
    {
        var map = new TempoMap(120, 0);
        Assert.True(State(map, "a").SameAs(State(new TempoMap(120, 0), "a")));
        Assert.False(State(map, "a").SameAs(State(map, "b")));
        Assert.False(State(map).SameAs(State(map.Split(5000))));
        Assert.False(State(map).SameAs(State(null)));
        Assert.False(State(null).SameAs(State(map)));
        Assert.True(State(null).SameAs(State(null)));
    }

    [Fact]
    public void SameAs_IgnoresTheBeatsPerBar()
    {
        var map = new TempoMap(120, 0);
        Assert.True(State(map).SameAs(State(map.WithBeatsPerBar(3))));
    }
}
