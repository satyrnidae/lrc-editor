// Tests for UndoHistory: record, undo and redo order, the redo cut after a new state, the step limit and reset.
namespace LrcEditor.Core.Tests;

public sealed class UndoHistoryTests
{
    private static UndoHistory<int> Make(int capacity = 10) => new(0, capacity, (a, b) => a == b);

    [Fact]
    public void New_CannotUndoOrRedo()
    {
        var history = Make();
        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
        Assert.Equal(0, history.Current);
    }

    [Fact]
    public void Undo_GoesBackOneStateAtATime()
    {
        var history = Make();
        history.Record(1);
        history.Record(2);
        Assert.Equal(1, history.Undo());
        Assert.Equal(0, history.Undo());
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void Redo_GoesForwardAfterUndo()
    {
        var history = Make();
        history.Record(1);
        history.Record(2);
        history.Undo();
        history.Undo();
        Assert.Equal(1, history.Redo());
        Assert.Equal(2, history.Redo());
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void Record_AfterUndo_DropsRedo()
    {
        var history = Make();
        history.Record(1);
        history.Undo();
        history.Record(5);
        Assert.False(history.CanRedo);
        Assert.Equal(0, history.Undo());
    }

    [Fact]
    public void Record_SameState_AddsNoStep()
    {
        var history = Make();
        history.Record(0);
        Assert.False(history.CanUndo);
        history.Record(1);
        history.Record(1);
        history.Undo();
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void Record_PastCapacity_DropsOldestStep()
    {
        var history = Make(capacity: 2);
        history.Record(1);
        history.Record(2);
        history.Record(3);
        Assert.Equal(2, history.Undo());
        Assert.Equal(1, history.Undo());
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void UndoOrRedo_WithNothingToDo_KeepsCurrent()
    {
        var history = Make();
        history.Record(1);
        Assert.Equal(1, history.Redo());
        history.Undo();
        Assert.Equal(0, history.Undo());
        Assert.Equal(0, history.Current);
    }

    [Fact]
    public void Reset_ClearsBothStacks()
    {
        var history = Make();
        history.Record(1);
        history.Record(2);
        history.Undo();
        history.Reset(9);
        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
        Assert.Equal(9, history.Current);
    }

    [Fact]
    public void Record_SameGroupInARow_IsOneStep()
    {
        var history = Make();
        history.Record(1);
        history.Record(2, "bpm");
        history.Record(3, "bpm");
        history.Record(3);
        history.Record(4, "bpm");
        Assert.Equal(1, history.Undo());
        Assert.Equal(4, history.Redo());
    }

    [Fact]
    public void Record_OtherGroupOrUndoBetween_StartsANewStep()
    {
        var history = Make();
        history.Record(1, "a");
        history.Record(2, "b");
        history.Record(3);
        history.Record(4, "b");
        Assert.Equal(3, history.Undo());
        history.Record(5, "b");
        Assert.Equal(3, history.Undo());
        Assert.Equal(2, history.Undo());
        Assert.Equal(1, history.Undo());
    }

    [Fact]
    public void Record_GroupBackAtItsStart_LeavesNoStep()
    {
        var history = Make();
        history.Record(1);
        history.Record(2, "bpm");
        history.Record(1, "bpm");
        Assert.Equal(1, history.Current);
        history.Record(3, "bpm");
        Assert.Equal(1, history.Undo());
        Assert.Equal(0, history.Undo());
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void Transform_ChangesAllStatesAndKeepsTheirOrder()
    {
        var history = Make();
        foreach (var state in new[] { 1, 2, 3, 4 }) history.Record(state);
        history.Undo();
        history.Undo();
        history.Transform(s => s + 10);
        Assert.Equal(12, history.Current);
        Assert.Equal(13, history.Redo());
        Assert.Equal(14, history.Redo());
        Assert.False(history.CanRedo);
        foreach (var expected in new[] { 13, 12, 11, 10 }) Assert.Equal(expected, history.Undo());
    }

    [Fact]
    public void Ctor_RejectsZeroCapacity() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new UndoHistory<int>(0, 0, (a, b) => a == b));

    [Fact]
    public void WordTimingsStep_KeepsItsMarkThroughUndoAndRedo()
    {
        var document = new LyricDocument();
        var history = new UndoHistory<EditState>(new EditState(document.Snapshot(), null), 10, (a, b) => a.SameAs(b));
        document.Add(1000, "one two");
        history.Record(new EditState(document.Snapshot(), null) { WordTimingsOf = "one two" });
        // An equal state is no step, so the mark stays.
        history.Record(new EditState(document.Snapshot(), null));
        Assert.Equal("one two", history.Current.WordTimingsOf);
        Assert.Null(history.Undo().WordTimingsOf);
        Assert.Equal("one two", history.Redo().WordTimingsOf);
    }
}
