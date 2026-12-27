// Tests for LyricDocument.Snapshot and Restore: a restore brings back the lines and the tags with one Changed event.
namespace LrcEditor.Core.Tests;

public sealed class DocumentSnapshotTests
{
    private static LyricDocument Sample()
    {
        var doc = new LyricDocument();
        doc.Tags["ti"] = "Title";
        doc.Add(1000, "one");
        doc.Add(2000, "two");
        return doc;
    }

    [Fact]
    public void Restore_BringsBackLinesAndTags()
    {
        var doc = Sample();
        var snapshot = doc.Snapshot();
        doc.RemoveAt(0);
        doc.Tags["ti"] = "Other";
        doc.Tags["ar"] = "Artist";
        doc.Restore(snapshot);
        Assert.Equal([new LyricLine(1000, "one"), new LyricLine(2000, "two")], doc.Lines);
        Assert.Equal("Title", doc.Tags["ti"]);
        Assert.False(doc.Tags.ContainsKey("ar"));
    }

    [Fact]
    public void Restore_FiresChangedOnce()
    {
        var doc = Sample();
        var snapshot = doc.Snapshot();
        doc.Add(3000, "three");
        var changes = 0;
        doc.Changed += () => changes++;
        doc.Restore(snapshot);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Snapshot_DoesNotFollowLaterEdits()
    {
        var doc = Sample();
        var snapshot = doc.Snapshot();
        doc.SetText(0, "changed");
        doc.Tags["ti"] = "Other";
        Assert.Equal("one", snapshot.Lines[0].Text);
        Assert.Equal("Title", snapshot.Tags["ti"]);
    }

    [Fact]
    public void SameAs_ComparesLinesAndTagsByValue()
    {
        var a = Sample().Snapshot();
        Assert.True(a.SameAs(Sample().Snapshot()));
        var other = Sample();
        other.Tags["ti"] = "Other";
        Assert.False(a.SameAs(other.Snapshot()));
        var moved = Sample();
        moved.SetTime(0, 1500);
        Assert.False(a.SameAs(moved.Snapshot()));
    }

    [Fact]
    public void SameAs_TagKeysIgnoreCase()
    {
        var a = Sample();
        var b = Sample();
        b.Tags.Remove("ti");
        b.Tags["TI"] = "Title";
        Assert.True(a.Snapshot().SameAs(b.Snapshot()));
    }
}
