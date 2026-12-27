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
    public void Ctor_RejectsZeroCapacity() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new UndoHistory<int>(0, 0, (a, b) => a == b));
}
